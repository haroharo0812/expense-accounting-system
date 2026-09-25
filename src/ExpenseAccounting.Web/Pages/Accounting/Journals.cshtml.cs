using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 仕訳一覧・入力 (WinForms 版 JournalListView)。
/// 仕訳の登録・修正・転記・取消を行う。転記済みの仕訳は取消 (赤伝) でのみ訂正できる。
///
/// WinForms 版は上に仕訳、下に選んだ仕訳の明細を出した。Web 版も同じ並びで、
/// 行を選ぶと明細を読み込んで下に出す (ハンドラ Lines が部分ビューを返す)。
/// </summary>
[Feature(Codes.Features.AccJournal)]
public sealed class JournalsModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    /// <summary>0=すべて / 1=未転記 / 2=転記済 / 3=取消済</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }

    /// <summary>0=すべて / 1=通常仕訳 / 2=経費精算 / 3=支払 / 4=決算整理 / 5=損益振替 / 6=次期繰越</summary>
    [BindProperty(SupportsGet = true)] public int Type { get; set; }

    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>最初から選んでおく仕訳 (明細を出す)。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    public static readonly string[] Statuses = { "すべて", "未転記", "転記済", "取消済" };
    public static readonly string[] Types = { "すべて", "通常仕訳", "経費精算", "支払", "決算整理", "損益振替", "次期繰越" };

    public GridModel Grid { get; } = new() { MaxHeight = 420 };
    public List<Journal> Rows { get; private set; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);
        To ??= DateTime.Today;

        var status = Status switch
        {
            1 => Codes.JnlDraft,
            2 => Codes.JnlPosted,
            3 => Codes.JnlReversed,
            _ => null,
        };

        var type = Type switch
        {
            1 => Codes.JnlNormal,
            2 => Codes.JnlExpense,
            3 => Codes.JnlPayment,
            4 => Codes.JnlAdjust,
            5 => Codes.JnlTransfer,
            6 => Codes.JnlCarry,
            _ => null,
        };

        Rows = S.Journal.Search(From.Value.Date, To.Value.Date, status, type, Keyword?.Trim() ?? "");

        Grid.Col("JournalNo", "仕訳番号", 140).Date("JournalDate", "計上日").Col("Period", "会計期間", 90)
            .Col("Type", "種別", 90).Col("Description", "摘要", 340).Money("TotalDebit", "借方合計")
            .Money("TotalCredit", "貸方合計").Col("Status", "状態", 80).Col("CreatedBy", "作成者", 100);

        foreach (var j in Rows)
        {
            var period = j.PeriodNo == 13 ? $"{j.FiscalYear}年度決算" : $"{j.FiscalYear}/第{j.PeriodNo}";
            var row = Grid.Add(j.JournalId, j.JournalNo, j.JournalDate, period, j.TypeName,
                j.Description, j.TotalDebit, j.TotalCredit, j.StatusName, j.CreatedByName ?? "");
            row.Label = $"{j.JournalNo} {j.Description}";
            row.Href = $"/Accounting/JournalEdit?id={j.JournalId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
            row.Css("Status", j.Status switch
            {
                Codes.JnlPosted => "text-accent",
                Codes.JnlReversed => "text-danger",
                _ => "text-warning",
            });
        }

        if (Sel is int s && Rows.Any(r => r.JournalId == s)) Grid.SelectedKey = s.ToString();
    }

    public int DraftCount => Rows.Count(r => r.Status == Codes.JnlDraft);

    public string Summary =>
        $"{Rows.Count} 件   未転記 {DraftCount} 件   借方計 {Rows.Sum(r => r.TotalDebit):N0} 円";

    public string Subtitle =>
        $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{Statuses[Math.Clamp(Status, 0, 3)]}　{Types[Math.Clamp(Type, 0, 6)]}";

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.JournalList, "仕訳一覧", Subtitle);
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する仕訳がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "仕訳一覧");
    }

    /// <summary>選んだ仕訳の明細 (下の表)。</summary>
    public IActionResult OnGetLines(int id)
    {
        var grid = new GridModel("lines") { Selectable = false, EmptyText = "仕訳を選ぶと明細が出ます。" };
        grid.Col("LineNo", "No", 40, rightAlign: true).Col("DrCr", "貸借", 50).Col("Account", "勘定科目", 190)
            .Col("Dept", "部門", 110).Col("Partner", "取引先", 150).Money("Debit", "借方金額").Money("Credit", "貸方金額")
            .Col("Tax", "税区分", 110).Money("TaxAmount", "うち消費税", 100).Col("Description", "摘要", 260);

        try
        {
            var full = S.Journal.Get(id);
            if (full is not null)
            {
                foreach (var l in full.Lines)
                {
                    grid.Add(null, l.LineNo, l.DrCrName, $"{l.AccountCode} {l.AccountName}",
                        l.DeptName ?? l.DeptCode, l.PartnerName ?? "",
                        l.DebitAmount, l.CreditAmount, l.TaxCode ?? "", l.TaxAmount, l.Description ?? "");
                }
            }
        }
        catch (Exception ex)
        {
            grid.EmptyText = Describe(ex);
        }

        return Partial("_Grid", grid);
    }

    /// <summary>転記 (選んだ仕訳のうち未転記のもの)。</summary>
    public IActionResult OnPostPost(List<int>? ids)
    {
        ids ??= new();
        if (ids.Count == 0)
        {
            FlashWarn = "転記する仕訳を選択してください。";
            return ReturnToSelf();
        }

        Load();
        var targets = Rows.Where(r => ids.Contains(r.JournalId) && r.Status == Codes.JnlDraft).ToList();
        if (targets.Count == 0)
        {
            FlashWarn = "選択された仕訳に未転記のものがありません。";
            return ReturnToSelf();
        }

        (List<int> Posted, List<string> Errors) result = (new(), new());
        if (!TryRun(() => result = S.Journal.PostMany(Me, targets.Select(t => t.JournalId)))) return ReturnToSelf();

        if (result.Errors.Count == 0) FlashInfo = $"{result.Posted.Count} 件を転記しました。";
        else FlashWarn = $"{result.Posted.Count} 件を転記しました。\n\n次は転記できませんでした。\n" + string.Join("\n", result.Errors);
        return ReturnToSelf();
    }

    /// <summary>未転記を一括転記 (検索結果に含まれる未転記の仕訳すべて)。</summary>
    public IActionResult OnPostPostAll()
    {
        Load();
        var drafts = Rows.Where(r => r.Status == Codes.JnlDraft).ToList();
        if (drafts.Count == 0)
        {
            FlashInfo = "未転記の仕訳はありません。";
            return ReturnToSelf();
        }

        (List<int> Posted, List<string> Errors) result = (new(), new());
        if (!TryRun(() => result = S.Journal.PostMany(Me, drafts.Select(d => d.JournalId)))) return ReturnToSelf();

        if (result.Errors.Count == 0) FlashInfo = $"{result.Posted.Count} 件を転記しました。";
        else FlashWarn = $"{result.Posted.Count} 件を転記しました。\n\n次は転記できませんでした。\n" + string.Join("\n", result.Errors);
        return ReturnToSelf();
    }

    /// <summary>取消 (赤伝)。貸借を反転した取消仕訳を作成して転記する (理由必須)。</summary>
    public IActionResult OnPostReverse(int id, string? comment)
    {
        var sel = S.Journal.Get(id);
        if (sel is null)
        {
            FlashWarn = "対象の仕訳を選択してください。";
            return ReturnToSelf();
        }
        if (sel.Status != Codes.JnlPosted)
        {
            FlashWarn = "転記済みの仕訳のみ取消できます。未転記の場合は修正または削除してください。";
            return ReturnToSelf();
        }
        if (string.IsNullOrWhiteSpace(comment))
        {
            FlashWarn = "理由を入力してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Journal.Reverse(Me, id, DateTime.Today, comment.Trim())))
            FlashInfo = "取消仕訳を作成しました。";
        return ReturnToSelf();
    }

    /// <summary>削除。</summary>
    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Journal.Delete(Me, id));
        return ReturnToSelf();
    }
}
