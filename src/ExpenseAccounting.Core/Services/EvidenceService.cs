using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 証憑 (領収書・請求書などの添付ファイル) の登録とフォルダのロック。
///
/// ・登録時に SHA-256 を記録し、後から差し替え・破損を検知できるようにする
/// ・「フォルダをロック」は、対象フォルダに書き込み・削除の拒否 ACL を設定して
///   利用者による改ざん・誤削除を防ぐ (解除は経理・管理者のみ)
/// </summary>
public sealed class EvidenceService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly AppSettings _settings;

    public EvidenceService(Database db, AuditService audit, AppSettings settings)
    {
        _db = db;
        _audit = audit;
        _settings = settings;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT e.EvidenceId, e.SourceType, e.SourceId, e.[LineNo], e.FileName, e.FilePath, e.FolderPath,
       e.FileSize, e.Sha256, e.StorageMode, e.IsFolderLocked, e.LockedAt, e.Remarks,
       e.RegisteredAt, e.RegisteredByUserId, u.UserName AS RegisteredByName
FROM dbo.t_evidence e
LEFT JOIN dbo.m_user u ON u.UserId = e.RegisteredByUserId";

    private static Evidence Map(SqlDataReader r) => new()
    {
        EvidenceId = Database.GetInt(r, "EvidenceId"),
        SourceType = Database.GetString(r, "SourceType"),
        SourceId = Database.GetInt(r, "SourceId"),
        LineNo = Database.GetIntOrNull(r, "LineNo"),
        FileName = Database.GetString(r, "FileName"),
        FilePath = Database.GetString(r, "FilePath"),
        FolderPath = Database.GetString(r, "FolderPath"),
        FileSize = Database.GetLong(r, "FileSize"),
        Sha256 = Database.GetString(r, "Sha256"),
        StorageMode = Database.GetString(r, "StorageMode"),
        IsFolderLocked = Database.GetBool(r, "IsFolderLocked"),
        LockedAt = Database.GetDateOrNull(r, "LockedAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        RegisteredAt = Database.GetDate(r, "RegisteredAt"),
        RegisteredByUserId = Database.GetInt(r, "RegisteredByUserId"),
        RegisteredByName = Database.GetStringOrNull(r, "RegisteredByName"),
    };

    public List<Evidence> List(string sourceType, int sourceId)
    {
        return _db.Query(Select + @"
WHERE e.SourceType = @T AND e.SourceId = @Id
ORDER BY e.[LineNo], e.EvidenceId;", Map, ("@T", sourceType), ("@Id", sourceId));
    }

    public Evidence? Get(int evidenceId)
        => _db.QueryFirst(Select + " WHERE e.EvidenceId = @Id;", Map, ("@Id", evidenceId));

    public int CountFor(string sourceType, int sourceId)
        => Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
            ("@T", sourceType), ("@Id", sourceId)));

    /*================================================================
     * 登録
     *==============================================================*/

    /// <summary>
    /// ファイルを証憑として登録する。
    /// </summary>
    /// <param name="storageMode">
    /// COPY : 証憑保管フォルダへ取り込む (既定)。LINK : 選択されたファイルのパスをそのまま登録する。
    /// </param>
    public Evidence Register(User actor, string sourceType, int sourceId, int? lineNo,
        string sourceFilePath, string storageMode = EvidenceStorage.Copy, string? remarks = null)
    {
        if (!File.Exists(sourceFilePath))
            throw new BusinessException($"ファイルが見つかりません。\n{sourceFilePath}");

        var info = new FileInfo(sourceFilePath);
        if (info.Length == 0)
            throw new BusinessException("サイズが 0 バイトのファイルは登録できません。");
        if (info.Length > 50L * 1024 * 1024)
            throw new BusinessException($"ファイルサイズが大きすぎます ({info.Length / 1024 / 1024} MB)。50MB 以内にしてください。");

        string finalPath;
        if (storageMode == EvidenceStorage.Copy)
        {
            var folder = GetStorageFolder(sourceType, sourceId);
            Directory.CreateDirectory(folder);

            var name = $"{DateTime.Now:yyyyMMddHHmmssfff}_{SanitizeFileName(info.Name)}";
            finalPath = Path.Combine(folder, name);
            File.Copy(sourceFilePath, finalPath, overwrite: false);

            // 取り込んだ証憑は読み取り専用にする
            TrySetReadOnly(finalPath, true);
        }
        else
        {
            finalPath = info.FullName;
        }

        var hash = ComputeSha256(finalPath);
        var folderPath = Path.GetDirectoryName(finalPath) ?? "";

        var id = _db.Scalar(@"
INSERT INTO dbo.t_evidence
 (SourceType, SourceId, [LineNo], FileName, FilePath, FolderPath, FileSize, Sha256,
  StorageMode, IsFolderLocked, Remarks, RegisteredByUserId)
OUTPUT INSERTED.EvidenceId
VALUES (@T, @Sid, @Line, @Name, @Path, @Folder, @Size, @Hash, @Mode, 0, @Remarks, @User);",
            ("@T", sourceType), ("@Sid", sourceId), ("@Line", lineNo),
            ("@Name", info.Name), ("@Path", finalPath), ("@Folder", folderPath),
            ("@Size", info.Length), ("@Hash", hash), ("@Mode", storageMode),
            ("@Remarks", remarks), ("@User", actor.UserId));

        _audit.Log(actor, "EVIDENCE_REGISTERED", sourceType, sourceId.ToString(),
            $"{info.Name} ({storageMode}) {finalPath}");

        return Get(Convert.ToInt32(id))!;
    }

    /// <summary>証憑の登録を解除する。取り込んだファイルの実体は削除しない。</summary>
    public void Remove(User actor, int evidenceId)
    {
        var e = Get(evidenceId) ?? throw new BusinessException("対象の証憑が見つかりません。");

        if (e.IsFolderLocked)
            throw new BusinessException("フォルダがロックされています。先にロックを解除してください。");

        _db.Execute("DELETE FROM dbo.t_evidence WHERE EvidenceId = @Id;", ("@Id", evidenceId));
        _audit.Log(actor, "EVIDENCE_REMOVED", e.SourceType, e.SourceId.ToString(), $"{e.FileName} {e.FilePath}");
    }

    /// <summary>登録内容と実ファイルを突き合わせる。</summary>
    public EvidenceCheck Verify(Evidence e)
    {
        if (!File.Exists(e.FilePath))
            return new EvidenceCheck(e, false, false, "ファイルが見つかりません。移動または削除された可能性があります。");

        try
        {
            var hash = ComputeSha256(e.FilePath);
            return hash.Equals(e.Sha256, StringComparison.OrdinalIgnoreCase)
                ? new EvidenceCheck(e, true, true, "登録時と同一のファイルです。")
                : new EvidenceCheck(e, true, false, "登録時からファイルの内容が変わっています。");
        }
        catch (Exception ex)
        {
            return new EvidenceCheck(e, true, false, "検証できませんでした : " + ex.Message);
        }
    }

    public List<EvidenceCheck> VerifyAll(string sourceType, int sourceId)
        => List(sourceType, sourceId).Select(Verify).ToList();

    /*================================================================
     * フォルダのロック
     *==============================================================*/

    /// <summary>ロックしてはいけないフォルダかどうかを判定する。理由があれば返す。</summary>
    public static string? ValidateLockTarget(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return "フォルダが指定されていません。";
        if (!Directory.Exists(folderPath)) return $"フォルダが存在しません。\n{folderPath}";

        var full = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar);

        // ドライブ直下は対象外
        var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return "ドライブ直下のフォルダはロックできません。";

        var forbidden = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };

        foreach (var f in forbidden)
        {
            if (string.IsNullOrEmpty(f)) continue;
            var target = Path.GetFullPath(f).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(full, target, StringComparison.OrdinalIgnoreCase))
                return $"システムまたは個人の標準フォルダはロックできません。\n{full}\n\n証憑専用のフォルダを用意してください。";
        }

        return null;
    }

    /// <summary>
    /// 証憑の格納フォルダに書き込み・削除の拒否 ACL を設定する。
    /// 既定では Users グループに対して「削除」「書き込み」「属性の書き込み」を拒否する。
    /// </summary>
    /// <remarks>
    /// ロックは証憑を登録した本人でも実行できる (自分の証憑を保全するため)。
    /// 解除は経理・管理者に限る。
    /// </remarks>
    [SupportedOSPlatform("windows")]
    public void LockFolder(User actor, int evidenceId)
    {
        var e = Get(evidenceId) ?? throw new BusinessException("対象の証憑が見つかりません。");
        if (e.IsFolderLocked) throw new BusinessException("このフォルダは既にロックされています。");

        var error = ValidateLockTarget(e.FolderPath);
        if (error is not null) throw new BusinessException(error);

        ApplyDenyRule(e.FolderPath, add: true);

        _db.Execute(@"
UPDATE dbo.t_evidence SET IsFolderLocked = 1, LockedAt = SYSDATETIME()
WHERE FolderPath = @F;", ("@F", e.FolderPath));

        _audit.Log(actor, "EVIDENCE_FOLDER_LOCKED", e.SourceType, e.SourceId.ToString(), e.FolderPath);
    }

    /// <summary>フォルダのロックを解除する。理由を監査ログに残す。</summary>
    [SupportedOSPlatform("windows")]
    public void UnlockFolder(User actor, int evidenceId, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("ロック解除の理由を入力してください。");

        var e = Get(evidenceId) ?? throw new BusinessException("対象の証憑が見つかりません。");
        if (!e.IsFolderLocked) throw new BusinessException("このフォルダはロックされていません。");

        ApplyDenyRule(e.FolderPath, add: false);

        _db.Execute(@"
UPDATE dbo.t_evidence SET IsFolderLocked = 0, LockedAt = NULL
WHERE FolderPath = @F;", ("@F", e.FolderPath));

        _audit.Log(actor, "EVIDENCE_FOLDER_UNLOCKED", e.SourceType, e.SourceId.ToString(),
            $"{e.FolderPath} / 理由: {reason}");
    }

    /// <summary>実際の ACL からロック状態を確認する。</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsFolderLockedOnDisk(string folderPath)
    {
        try
        {
            if (!Directory.Exists(folderPath)) return false;

            var sid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var security = new DirectoryInfo(folderPath).GetAccessControl(AccessControlSections.Access);

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, false, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Deny
                    && rule.IdentityReference.Value == sid.Value
                    && (rule.FileSystemRights & FileSystemRights.Delete) != 0)
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyDenyRule(string folderPath, bool add)
    {
        const FileSystemRights DeniedRights =
            FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.WriteData
            | FileSystemRights.AppendData
            | FileSystemRights.WriteAttributes
            | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership;

        try
        {
            var dir = new DirectoryInfo(folderPath);
            var security = dir.GetAccessControl(AccessControlSections.Access);
            var sid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

            var rule = new FileSystemAccessRule(
                sid,
                DeniedRights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Deny);

            if (add) security.AddAccessRule(rule);
            else security.RemoveAccessRule(rule);

            dir.SetAccessControl(security);
        }
        catch (UnauthorizedAccessException)
        {
            throw new BusinessException(
                "フォルダのアクセス権を変更する権限がありません。\n" +
                "アプリケーションを管理者として実行するか、フォルダの所有者に依頼してください。\n\n" + folderPath);
        }
        catch (Exception ex)
        {
            throw new BusinessException($"フォルダのロック状態を変更できませんでした。\n{folderPath}\n\n{ex.Message}");
        }
    }

    /*================================================================
     * 補助
     *==============================================================*/

    /// <summary>証憑保管フォルダ (申請単位でサブフォルダを作る)。</summary>
    public string GetStorageFolder(string sourceType, int sourceId)
    {
        var kind = sourceType == EvidenceSource.GeneralRequest ? "general" : "expense";
        return Path.Combine(_settings.ReceiptFolder, kind, sourceId.ToString("D8"));
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TrySetReadOnly(string path, bool readOnly)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            File.SetAttributes(path, readOnly
                ? attrs | FileAttributes.ReadOnly
                : attrs & ~FileAttributes.ReadOnly);
        }
        catch
        {
            /* 属性の変更に失敗しても登録自体は継続する */
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length > 120 ? name[^120..] : name;
    }

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("証憑フォルダのロックを操作する権限がありません。経理担当者に依頼してください。");
    }
}
