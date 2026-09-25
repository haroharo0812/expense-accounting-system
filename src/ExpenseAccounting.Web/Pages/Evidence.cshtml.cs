using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace ExpenseAccounting.Web.Pages;

/// <summary>
/// 証憑の操作 (WinForms 版 EvidencePanel の各ボタン)。画面は持たず、処理して戻り先へ返す。
/// 権限の判定 (ロック解除は経理・管理者のみ、など) は EvidenceService が行う。
/// </summary>
public sealed class EvidenceModel : KikanPageModel
{
    public IActionResult OnGet() => Redirect("/Dashboard");

    /// <summary>ファイルを開く (ブラウザへ送る)。</summary>
    public IActionResult OnGetDownload(int id)
    {
        var e = S.Evidence.Get(id);
        if (e is null) return NotFound();
        if (!System.IO.File.Exists(e.FilePath))
        {
            FlashError = $"ファイルが見つかりません。\n{e.FilePath}";
            return Redirect(Request.Headers.Referer.ToString() is { Length: > 0 } r && Url.IsLocalUrl(new Uri(r).PathAndQuery) ? new Uri(r).PathAndQuery : "/Dashboard");
        }

        if (!new FileExtensionContentTypeProvider().TryGetContentType(e.FileName, out var type))
            type = "application/octet-stream";

        /* PDF・画像はブラウザの中で開き、それ以外は保存させる */
        var inline = type.StartsWith("image/") || type == "application/pdf";
        var stream = System.IO.File.OpenRead(e.FilePath);
        return inline ? File(stream, type) : File(stream, type, e.FileName);
    }

    public IActionResult OnPostUpload(string sourceType, int sourceId, List<IFormFile> files, string? mode,
        string? linkPath, string? remarks, bool lockAfter, string? returnUrl)
    {
        var done = 0;
        var failures = new List<string>();
        remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();

        void AfterRegister(Evidence ev)
        {
            done++;
            if (lockAfter) S.Evidence.LockFolder(Me, ev.EvidenceId);
        }

        if (mode == EvidenceStorage.Link)
        {
            if (string.IsNullOrWhiteSpace(linkPath))
                failures.Add("登録するファイルのパスを入力してください。");
            else
            {
                try { AfterRegister(S.Evidence.Register(Me, sourceType, sourceId, null, linkPath.Trim().Trim('"'), EvidenceStorage.Link, remarks)); }
                catch (Exception ex) { failures.Add($"{linkPath} : {Describe(ex)}"); }
            }
        }
        else
        {
            if (files.Count == 0) failures.Add("ファイルを選んでください。");
            foreach (var f in files.Where(f => f.Length > 0))
            {
                try { AfterRegister(EvidenceUpload.Register(S, Me, sourceType, sourceId, f, remarks)); }
                catch (Exception ex) { failures.Add($"{f.FileName} : {Describe(ex)}"); }
            }
        }

        if (done > 0) FlashInfo = $"証憑を {done} 件登録しました。";
        if (failures.Count > 0) FlashError = "登録できなかったものがあります。\n\n" + string.Join("\n", failures);
        return ReturnTo(returnUrl, "/Dashboard");
    }

    public IActionResult OnPostRemove(int evidenceId, string? returnUrl)
    {
        if (TryRun(() => S.Evidence.Remove(Me, evidenceId))) FlashInfo = "証憑の登録を解除しました。";
        return ReturnTo(returnUrl, "/Dashboard");
    }

    public IActionResult OnPostLock(int evidenceId, string? returnUrl)
    {
        var e = S.Evidence.Get(evidenceId);
        if (e is not null && EvidenceService.ValidateLockTarget(e.FolderPath) is { } error)
        {
            FlashError = error;
            return ReturnTo(returnUrl, "/Dashboard");
        }
        if (TryRun(() => S.Evidence.LockFolder(Me, evidenceId))) FlashInfo = "フォルダをロックしました。";
        return ReturnTo(returnUrl, "/Dashboard");
    }

    public IActionResult OnPostUnlock(int evidenceId, string? comment, string? returnUrl)
    {
        if (TryRun(() => S.Evidence.UnlockFolder(Me, evidenceId, comment ?? ""))) FlashInfo = "ロックを解除しました。";
        return ReturnTo(returnUrl, "/Dashboard");
    }

    /// <summary>整合性チェック : 登録時の SHA-256 と今のファイルを比べる。</summary>
    public IActionResult OnPostVerify(string sourceType, int sourceId, string? returnUrl)
    {
        try
        {
            var results = S.Evidence.VerifyAll(sourceType, sourceId);
            if (results.Count == 0) FlashInfo = "登録されている証憑がありません。";
            else
            {
                var bad = results.Where(r => !r.IsHealthy).ToList();
                if (bad.Count == 0)
                    FlashInfo = $"{results.Count} 件すべて、登録時と同一のファイルであることを確認しました。";
                else
                    FlashWarn = $"{results.Count} 件中 {bad.Count} 件に問題があります。\n\n"
                                + string.Join("\n", bad.Select(r => $"・{r.Evidence.FileName} : {r.Message}"));
            }
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
        }
        return ReturnTo(returnUrl, "/Dashboard");
    }
}
