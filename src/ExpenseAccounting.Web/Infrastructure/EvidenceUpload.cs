namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// ブラウザから送られた証憑ファイルを EvidenceService に渡す。
///
/// EvidenceService.Register はファイルのパスを受け取る作り (WinForms 版はローカルのファイルを選ぶ) なので、
/// いったん一時フォルダに元の名前で置いてから「保管フォルダへ取込 (COPY)」で登録し、一時ファイルは消す。
/// 登録後のファイル名・SHA-256・保管場所は WinForms 版で添付したものと同じ規則になる。
/// </summary>
public static class EvidenceUpload
{
    public static Evidence Register(KikanSession s, User actor, string sourceType, int sourceId, IFormFile file, string? remarks)
    {
        var dir = Path.Combine(Path.GetTempPath(), "kikan-upload", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(name)) name = "file";
        var path = Path.Combine(dir, name);

        try
        {
            using (var fs = File.Create(path)) file.CopyTo(fs);
            return s.Evidence.Register(actor, sourceType, sourceId, null, path, EvidenceStorage.Copy, remarks);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 一時ファイルの掃除の失敗は無視 */ }
        }
    }
}
