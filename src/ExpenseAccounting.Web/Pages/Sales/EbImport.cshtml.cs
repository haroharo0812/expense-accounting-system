using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// EB 入金取込 (WinForms 版 EbImportView)。
///
/// 銀行の入出金明細を読み込み、振込依頼人名から取引先を突き止めて入金にする。
///
///   取込   : ファイルを選ぶ → 入金の行だけを取り込み、名義で自動判定する
///   不明   : 相手の分からない行に、似ている取引先を候補として出す
///   名義   : 一度確定した名義を覚えておく一覧 (次回から自動で一致する)
///
/// WinForms 版のタブは ?Tab=import / unknown / accounts で切り替える。
/// 取込の履歴で行を選ぶと、その取込の明細を出す (<see cref="ImportId"/>)。
/// 「取引先を選ぶ」のダイアログ (EbCandidateForm) は /Sales/EbCandidate、
/// 名義の登録・編集 (EbAccountEditForm) は /Sales/EbAccountEdit に置き換えた。
/// </summary>
[Feature(Codes.Features.ArEbImport)]
public sealed class EbImportModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    [BindProperty(SupportsGet = true)] public string? Format { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public int? ImportId { get; set; }

    public List<EbFormat> Formats { get; private set; } = new();
    public List<EbImport> Imports { get; private set; } = new();
    public EbImport? CurrentImport { get; private set; }
    public List<EbLine> LineRows { get; private set; } = new();

    public GridModel ImportGrid { get; } = new("imports");
    public GridModel LineGrid { get; } = new("lines");
    public GridModel AccountGrid { get; } = new("accounts");

    public string Summary { get; private set; } = "";
    public string LineSummary { get; private set; } = "";
    public int CanMakeCount { get; private set; }

    public string ActiveTab => Tab is "unknown" or "accounts" ? Tab : "import";

    public EbFormat? SelectedFormat => Formats.FirstOrDefault(f => f.FormatCode == Format) ?? Formats.FirstOrDefault();

    /// <summary>画面の JS に渡す明細の情報 (確認文言と、入金伝票の有無の判定に使う)。</summary>
    public Dictionary<string, object> LineInfo { get; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        From ??= DateTime.Today.AddMonths(-3);
        To ??= DateTime.Today;

        Formats = S.EbImport.ListFormats();
        if (SelectedFormat is { } f) Format = f.FormatCode;

        LoadImports();

        switch (ActiveTab)
        {
            case "unknown":
                LineRows = S.EbImport.ListUnknown();
                FillLineGrid(LineGrid, LineRows);
                break;
            case "accounts":
                LoadAccounts();
                break;
            default:
                LoadLines();
                break;
        }
    }

    private void LoadImports()
    {
        Imports = S.EbImport.ListImports(From!.Value.Date, To!.Value.Date);

        ImportGrid.Col("ImportNo", "取込番号", 130).Col("ImportedAt", "取込日時", 130).Col("FormatName", "形式", 180)
            .Col("FileName", "ファイル", 200).Col("SelfAccount", "入金先の口座", 220)
            .Col("Count", "件数", 60, rightAlign: true).Money("Amount", "金額", 130)
            .Col("Breakdown", "内訳", 240).Col("Status", "状態", 80);
        ImportGrid.MaxHeight = 230;

        foreach (var i in Imports)
        {
            ImportGrid.Add(i.ImportId,
                i.ImportNo,
                i.ImportedAt.ToString("yyyy/MM/dd HH:mm"),
                i.FormatName,
                i.FileName,
                i.SelfAccountText,
                i.TotalCount,
                i.TotalAmount,
                $"自動 {i.AutoCount} / 確定 {i.ConfirmedCount} / 不明 {i.UnknownCount}"
                + $" / 対象外 {i.IgnoredCount} / 入金済 {i.DoneCount}",
                i.StatusName);
        }

        Summary = Imports.Count == 0
            ? "この期間の取込はありません。"
            : $"{Imports.Count} 回 ／ {Imports.Sum(i => i.TotalCount):N0} 件 ／ "
              + $"{Imports.Sum(i => i.TotalAmount):N0} 円";

        CurrentImport = Imports.FirstOrDefault(i => i.ImportId == ImportId) ?? Imports.FirstOrDefault();
        ImportGrid.SelectedKey = CurrentImport?.ImportId.ToString();
    }

    private void LoadLines()
    {
        if (CurrentImport is null)
        {
            FillLineGrid(LineGrid, LineRows);
            LineSummary = "";
            return;
        }

        LineRows = S.EbImport.ListLines(CurrentImport.ImportId);
        FillLineGrid(LineGrid, LineRows);

        CanMakeCount = LineRows.Count(l => l.CanCreateReceipt);
        LineSummary = CanMakeCount > 0
            ? $"入金伝票を作れる行が {CanMakeCount} 件あります。"
            : "入金伝票を作れる行はありません。";
    }

    private void FillLineGrid(GridModel grid, List<EbLine> rows)
    {
        grid.Col("LineNo", "行", 46, rightAlign: true).Col("ValueDate", "勘定日", 92).Money("Amount", "入金額", 120)
            .Col("PayerName", "振込依頼人名", 220).Col("RemitBank", "仕向銀行", 150).Col("Status", "判定", 80)
            .Col("Partner", "取引先", 200).Col("Reason", "根拠", 280).Col("ReceiptNo", "入金伝票", 130);

        foreach (var l in rows)
        {
            var row = grid.Add(l.LineId,
                l.LineNo,
                l.ValueDate?.ToString("yyyy/MM/dd"),
                l.Amount,
                l.PayerName,
                l.RemitBankName,
                l.MatchStatusName,
                l.PartnerCode is null ? "" : $"{l.PartnerCode} {l.PartnerName}",
                l.MatchReason,
                l.ReceiptNo);

            row.Label = $"{l.PayerName} / {l.Amount:N0} 円";
            row.Href = $"/Sales/EbCandidate?lineId={l.LineId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";

            /* 不明は目に付くように。対象外と入金済は落ち着いた色にする */
            row.RowClass = l.MatchStatus switch
            {
                EbCodes.MatchUnknown => "text-danger",
                EbCodes.MatchIgnored => "muted",
                EbCodes.MatchDone => "muted",
                _ => null,
            };

            LineInfo[l.LineId.ToString()] = new
            {
                payer = l.PayerName ?? "",
                amount = l.Amount.ToString("N0"),
                receiptId = l.ReceiptId,
                receiptNo = l.ReceiptNo ?? "",
            };
        }
    }

    private void LoadAccounts()
    {
        var rows = S.EbImport.ListAccounts();

        AccountGrid.Col("PartnerCode", "取引先", 90).Col("PartnerName", "取引先名", 220)
            .Col("PayerName", "振込依頼人名", 220).Col("Normalized", "突合に使う形", 200)
            .Col("Account", "口座", 180).Col("Source", "出どころ", 100)
            .Col("MatchCount", "一致回数", 80, rightAlign: true).Col("LastMatchedAt", "最後に一致", 110);

        foreach (var a in rows)
        {
            var row = AccountGrid.Add(a.AccountId,
                a.PartnerCode, a.PartnerName, a.PayerName, a.NormalizedName,
                a.AccountText, a.SourceName, a.MatchCount,
                a.LastMatchedAt?.ToString("yyyy/MM/dd"));
            row.Label = $"{a.PartnerName} の名義「{a.PayerName}」を削除します。\nよろしいですか?";
            row.Href = $"/Sales/EbAccountEdit?id={a.AccountId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
        }
    }

    /*================================================================
     * 取込
     *==============================================================*/

    /// <summary>ファイルを受け取って取り込む (WinForms 版 ImportFile)。</summary>
    public IActionResult OnPostImport(IFormFile? upload)
    {
        Formats = S.EbImport.ListFormats();
        var format = Formats.FirstOrDefault(f => f.FormatCode == Format);
        if (format is null)
        {
            FlashWarn = "取込形式を選んでください。";
            return ReturnToSelf();
        }

        if (upload is null || upload.Length == 0)
        {
            FlashWarn = "取り込むファイルを選んでください。";
            return ReturnToSelf();
        }

        /* サービスはファイルのパスを受け取るので、元の名前のまま一時フォルダに置いて渡す */
        var dir = Path.Combine(Path.GetTempPath(), "kikan-upload", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(upload.FileName);
        if (string.IsNullOrWhiteSpace(name)) name = "eb.txt";
        var path = Path.Combine(dir, name);

        try
        {
            using (var fs = System.IO.File.Create(path)) upload.CopyTo(fs);

            var result = S.EbImport.Import(Me, path, format.FormatCode);

            var message = new StringBuilder();
            message.AppendLine($"{result.ImportNo} として取り込みました。");
            message.AppendLine();
            message.AppendLine($"読んだ明細 : {result.TotalCount} 件");
            message.AppendLine($"入金として取り込んだ : {result.DepositCount} 件 / {result.TotalAmount:N0} 円");
            message.AppendLine($"  自動で取引先が決まった : {result.AutoCount} 件");
            message.AppendLine($"  相手が分からない       : {result.UnknownCount} 件");
            if (result.SkippedCount > 0) message.AppendLine($"取り込まなかった行 : {result.SkippedCount} 件");

            if (result.Warnings.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("注記");
                foreach (var w in result.Warnings.Take(10)) message.AppendLine("  " + w);
                if (result.Warnings.Count > 10)
                    message.AppendLine($"  ほか {result.Warnings.Count - 10} 件");
            }

            FlashInfo = message.ToString();
            return ReturnToSelf(new { Tab = "import", ImportId = result.ImportId });
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 一時ファイルの掃除の失敗は無視 */ }
        }
    }

    /// <summary>
    /// 未入金の請求書から、取り込みの見本になるファイルを作る (データベースは変えないので GET)。
    /// 銀行のファイルが手元に無くても、動きを確かめられるようにするためのもの。
    /// </summary>
    public IActionResult OnGetSample()
    {
        Formats = S.EbImport.ListFormats();
        var format = SelectedFormat;
        if (format is null)
        {
            FlashWarn = "取込形式を選んでください。";
            return ReturnToSelf();
        }

        try
        {
            var lines = S.EbImport.BuildSample(format);
            var encoding = EbFileReader.ResolveEncoding(format.FileEncoding);

            /* File.WriteAllLines と同じ形 (行ごとに改行、BOM は文字コードの既定どおり) */
            var text = string.Concat(lines.Select(l => l + Environment.NewLine));
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray();
            var fileName = $"EB見本_{format.FormatCode}_{DateTime.Now:yyyyMMdd}" + (format.IsFixedLength ? ".txt" : ".csv");

            return File(bytes, format.IsFixedLength ? "text/plain" : "text/csv", fileName);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf();
        }
    }

    /*================================================================
     * 明細の操作
     *==============================================================*/

    public IActionResult OnPostIgnore(int lineId)
    {
        TryRun(() => S.EbImport.Ignore(Me, lineId));
        return ReturnToSelf();
    }

    public IActionResult OnPostReset(int lineId)
    {
        TryRun(() => S.EbImport.Reset(Me, lineId));
        return ReturnToSelf();
    }

    public IActionResult OnPostCreateReceipt(int lineId)
    {
        if (TryRun(() => S.EbImport.CreateReceipt(Me, lineId)))
        {
            FlashInfo = "入金伝票を作りました (未確定)。\n"
                      + "仕訳を立てるかどうかは、入金の画面で確定するときに決めます。";
        }
        return ReturnToSelf();
    }

    public IActionResult OnPostCreateReceipts(int importId)
    {
        if (importId <= 0)
        {
            FlashWarn = "取込を選んでください。";
            return ReturnToSelf();
        }

        var count = S.EbImport.ListLines(importId).Count(l => l.CanCreateReceipt);
        if (count == 0)
        {
            FlashWarn = "入金伝票を作れる行がありません。";
            return ReturnToSelf();
        }

        try
        {
            var (created, errors) = S.EbImport.CreateReceipts(Me, importId);

            var message = $"{created} 件の入金伝票を作りました。";
            if (errors.Count > 0)
            {
                message += $"\n\n作れなかったもの ({errors.Count} 件)\n"
                         + string.Join("\n", errors.Take(10));
            }
            FlashInfo = message;
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
        }
        return ReturnToSelf();
    }

    /// <summary>
    /// 作った入金伝票を取り消して、行を「確定」に戻す。
    /// 入金の画面から消そうとすると、この行との結び付きで止まるため、ここから消す。
    /// </summary>
    public IActionResult OnPostCancelReceipt(int lineId)
    {
        TryRun(() => S.EbImport.CancelReceipt(Me, lineId));
        return ReturnToSelf();
    }

    /*================================================================
     * 名義
     *==============================================================*/

    public IActionResult OnPostDeleteAccount(int id)
    {
        TryRun(() => S.EbImport.DeleteAccount(Me, id));
        return ReturnToSelf();
    }
}
