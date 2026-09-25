using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 経営事項審査 (WinForms 版 KeishinView + KeishinCreateForm)。
/// 完成工事高と技術職員を集計し、評点を試算する。工事経歴書などの提出用の資料も、ここから出す。
///
/// 評点の換算表は設定で持っているため、告示が改正されても表の数値を入れ替えるだけで済む。
/// 換算表に「仮置き」の行が残っている間は、画面に警告を出す (評点は仮の値)。
///
/// ・左の一覧で選んだ申請は URL (id) で持ち、内訳のタブも URL (tab) で切り替える。
/// ・「新規作成」の小さなダイアログは、この画面の中の小窓 (dialog) にした。
/// ・「帳票を出力」は、WinForms 版がフォルダへ書き出していた 4 つの CSV を 1 つの ZIP にしてダウンロードで返す。
/// ・技術職員の登録・編集 (EngineerEditForm) は別ページ /Construction/EngineerEdit。
/// </summary>
[Feature(Codes.Features.ConstKeishin)]
public sealed class KeishinModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /* 新規作成 (KeishinCreateForm) */
    [BindProperty] public int NewYear { get; set; }
    [BindProperty] public DateTime NewBaseDate { get; set; }
    [BindProperty] public string? NewTitle { get; set; }

    public static readonly (string Key, string Name)[] Tabs =
    {
        ("works", "完成工事高"), ("engineers", "技術職員 (集計)"), ("roster", "技術職員名簿"),
        ("projects", "工事経歴"), ("rules", "評点の換算表"),
    };

    public GridModel ListGrid { get; } = new("list");
    public GridModel Works { get; } = new("works") { Selectable = false };
    public GridModel EngineersGrid { get; } = new("engineers") { Selectable = false };
    public GridModel Roster { get; } = new("roster");
    public GridModel ProjectsGrid { get; } = new("projects") { Selectable = false };
    public GridModel Rules { get; } = new("rules") { Selectable = false };

    public List<Keishin> Rows { get; private set; } = new();
    public Keishin? Current { get; private set; }

    public string ScoresText { get; private set; } = "";
    public bool ScoresPending { get; private set; }
    public string WarningText { get; private set; } = "";
    public string SummaryText { get; private set; } = "";

    public void OnGet()
    {
        Load();

        var year = S.CurrentFiscalYear;
        NewYear = year;
        NewBaseDate = new DateTime(year + 1, 3, 31);
        NewTitle = $"{year}年度 経営事項審査";
    }

    private void Load()
    {
        if (Tabs.All(t => t.Key != Tab)) Tab = Tabs[0].Key;

        Rows = S.Keishin.ListKeishin();

        ListGrid.Col("No", "申請番号", 130).Col("Base", "審査基準日", 110).Col("Year", "対象年度", 90)
            .Col("Title", "件名", 200).Col("P", "総合評定値 P", 110, rightAlign: true).Col("Status", "状態", 80);

        foreach (var k in Rows)
        {
            var row = ListGrid.Add(k.KeishinId, k.KeishinNo, k.BaseDate.ToString("yyyy/MM/dd"),
                $"{k.FiscalYear}年度", k.Title,
                k.ScoreP == 0 ? "" : k.ScoreP.ToString("N0"), k.StatusName);
            row.Label = k.KeishinNo;
            if (k.ScoreP > 0) row.Css("P", "bold");
        }

        var id = Id is { } x && Rows.Any(r => r.KeishinId == x) ? x : Rows.FirstOrDefault()?.KeishinId;
        Id = id;
        ListGrid.SelectedKey = id?.ToString();

        ShowDetail(id);
        LoadRoster();
        LoadRules();

        var provisional = S.Keishin.CountProvisionalRules();
        WarningText = provisional > 0
            ? $"評点の換算表に、告示の数値へ入れ替えていない行が {provisional} 件あります。" +
              "この画面で出る評点は仮の値です。申請の前に「評点の換算表」タブで最新の告示の数値へ置き換えてください。"
            : "";

        SummaryText = $"経審の申請 {Rows.Count} 件 ／ 技術職員 {Roster.Rows.Count} 名";
    }

    private void ShowDetail(int? id)
    {
        Works.Col("Type", "工事種別", 180).Col("Year", "年度", 70, rightAlign: true)
            .Money("Public", "元請 (公共)", 130).Money("Private", "元請 (民間)", 130).Money("Sub", "下請", 130)
            .Money("Total", "合計", 140).Col("Count", "件数", 60, rightAlign: true).Col("Manual", "入力", 60);

        EngineersGrid.Col("Type", "工事種別", 180).Col("Grade", "区分", 140).Col("Count", "人数", 70, rightAlign: true)
            .Col("Unit", "1人あたり", 90, rightAlign: true).Col("Total", "点数", 90, rightAlign: true);

        ProjectsGrid.Col("Code", "工事番号", 110).Col("Name", "工事名", 240).Col("Partner", "発注者", 160)
            .Col("Type", "工事種別", 130).Col("Order", "元下", 60).Col("Public", "区分", 60).Col("Jv", "JV", 50)
            .Col("Site", "現場", 180).Col("Start", "着工", 90).Col("End", "完成", 90).Money("Amount", "請負金額", 130)
            .Col("Engineer", "配置技術者", 130).Col("Role", "区分", 100);

        Current = id is { } x ? S.Keishin.Get(x) : null;
        if (Current is not { } k) return;

        foreach (var w in k.Works)
        {
            Works.Add(null, w.ConstTypeName ?? w.ConstTypeCode, w.FiscalYear.ToString(),
                w.PrimePublicAmount, w.PrimePrivateAmount, w.SubAmount, w.TotalAmount,
                w.ProjectCount, w.IsManual ? "手入力" : "自動");
        }

        foreach (var e in k.Engineers)
        {
            EngineersGrid.Add(null, e.ConstTypeName ?? e.ConstTypeCode, e.GradeName,
                e.PersonCount, e.UnitPoint.ToString("0.#"), e.TotalPoint.ToString("0.#"));
        }

        foreach (var p in S.Keishin.GetProjectHistory(k.FiscalYear))
        {
            ProjectsGrid.Add(null, p.ProjectCode, p.ProjectName, p.PartnerName ?? "",
                p.ConstTypeName ?? "", p.OrderTypeName, p.PublicText, p.JvText,
                p.SiteAddress ?? "", p.StartDate?.ToString("yyyy/MM/dd") ?? "",
                p.ActualEndDate?.ToString("yyyy/MM/dd") ?? "", p.ContractAmount,
                p.ChiefEngineerName ?? "", p.EngineerRoleName);
        }

        RenderScores(k);
    }

    private void RenderScores(Keishin k)
    {
        if (k.ScoreP == 0)
        {
            ScoresText = "まだ試算していません。完成工事高と技術職員を集計してから「評点を試算」を押してください。";
            ScoresPending = true;
            return;
        }

        ScoresText =
            $"X1 完成工事高 {k.ScoreX1:N0}　(平均完成工事高 {k.TotalSales:N0} 円 / {k.AverageYears}年平均)" +
            $"　　X2 自己資本額・利益額 {k.ScoreX2:N0}\n" +
            $"Y 経営状況 {k.ScoreY:N0} (A点 {k.AnalysisScoreA:0.##})　　" +
            $"Z 技術力 {k.ScoreZ:N0} (技術職員数値 {k.EngineerPoints:0.#} 点 / 元請完工高 {k.PrimeSales:N0} 円)　　" +
            $"W その他 {k.ScoreW:N0}\n" +
            $"総合評定値 P = 0.25×X1 + 0.15×X2 + 0.20×Y + 0.25×Z + 0.15×W = {k.ScoreP:N0}";
        ScoresPending = false;
    }

    private void LoadRoster()
    {
        Roster.Col("Name", "氏名", 140).Col("Grade", "区分", 140).Col("Qual", "資格", 220)
            .Col("Type1", "業種 (主)", 140).Col("Type2", "業種 (従)", 140).Col("Hire", "入社日", 100)
            .Col("Age", "年齢", 60, rightAlign: true).Col("Cpd", "CPD", 70, rightAlign: true).Col("State", "状態", 80);

        var baseDate = Current?.BaseDate ?? DateTime.Today;
        var back = Uri.EscapeDataString(CurrentUrl);

        foreach (var e in S.Keishin.ListEngineers(activeOnly: false))
        {
            var state = e.IsRetired ? "退職" : !e.IsActive ? "無効"
                      : e.IsEligibleAt(baseDate) ? "対象" : "在籍6か月未満";

            var row = Roster.Add(e.EngineerId, e.EngineerName, e.GradeName, e.QualificationName ?? "",
                e.ConstTypeName1 ?? "", e.ConstTypeName2 ?? "",
                e.HireDate?.ToString("yyyy/MM/dd") ?? "",
                e.AgeAt(baseDate)?.ToString() ?? "", e.CpdUnits.ToString("0.#"), state);
            row.Label = e.EngineerName;
            row.Href = $"/Construction/EngineerEdit?id={e.EngineerId}&returnUrl={back}";

            if (state != "対象") row.RowClass = "muted";
            if (e.IsYoungAt(baseDate)) row.Css("Age", "text-accent");
        }
    }

    private void LoadRules()
    {
        Rules.Col("Type", "区分", 110).Col("Key", "キー", 70).Col("Lower", "下限", 130, rightAlign: true)
            .Col("Upper", "上限", 130, rightAlign: true).Col("Slope", "傾き", 120, rightAlign: true)
            .Col("Intercept", "切片", 100, rightAlign: true).Col("Desc", "説明", 360);

        foreach (var r in S.Keishin.ListScoreRules())
        {
            var row = Rules.Add(null, r.RuleType, r.RuleKey ?? "",
                r.LowerBound.ToString("N0"), r.UpperBound?.ToString("N0") ?? "(上限なし)",
                r.Slope.ToString("0.########"), r.Intercept.ToString("0.##"), r.Description ?? "");

            if (r.IsProvisional) row.Css("Type", "text-warning").Css("Key", "text-warning").Css("Lower", "text-warning")
                .Css("Upper", "text-warning").Css("Slope", "text-warning").Css("Intercept", "text-warning").Css("Desc", "text-warning");
        }
    }

    public string SelfUrl(int? id, string? tab) => $"/Construction/Keishin?id={id}&tab={tab}";

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>新規作成 (対象年度・審査基準日・件名)。</summary>
    public IActionResult OnPostCreate()
    {
        if (string.IsNullOrWhiteSpace(NewTitle))
        {
            FlashWarn = "件名を入力してください。";
            return ReturnToSelf();
        }

        var newId = 0;
        if (TryRun(() => newId = S.Keishin.Create(Me, NewYear, NewBaseDate.Date, NewTitle.Trim())))
            return Redirect(SelfUrl(newId, Tab));
        return ReturnToSelf();
    }

    public IActionResult OnPostCollectWorks()
    {
        if (Id is not { } id) { FlashWarn = "経審の申請を選んでください。"; return ReturnToSelf(); }

        var n = 0;
        if (TryRun(() => n = S.Keishin.CollectWorks(Me, id)))
        {
            FlashInfo = $"完成工事高を {n} 件集計しました。\n" +
                        "工事マスタの「工事種別」「元請/下請」「完成年度」が入っている工事だけが対象です。";
        }
        return ReturnToSelf();
    }

    public IActionResult OnPostCollectEngineers()
    {
        if (Id is not { } id) { FlashWarn = "経審の申請を選んでください。"; return ReturnToSelf(); }

        var n = 0;
        if (TryRun(() => n = S.Keishin.CollectEngineers(Me, id)))
            FlashInfo = $"技術職員を {n} 区分に集計しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostCalculate()
    {
        if (Id is not { } id) { FlashWarn = "経審の申請を選んでください。"; return ReturnToSelf(); }

        KeishinBreakdown? b = null;
        if (TryRun(() => b = S.Keishin.Calculate(Me, id)) && b is { Notes.Count: > 0 })
            FlashWarn = "試算しました\n\n" + string.Join("\n\n", b.Notes);
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete()
    {
        if (Id is not { } id) return ReturnToSelf();

        if (TryRun(() => S.Keishin.Delete(Me, id)))
            return Redirect(SelfUrl(null, Tab));
        return ReturnToSelf();
    }

    /// <summary>
    /// 帳票を出力 : 工事経歴書・工事施工金額・技術職員名簿・評点の内訳の CSV を ZIP にまとめて返す。
    /// 様式そのものではなく、様式に転記するための集計データ。
    /// </summary>
    public IActionResult OnGetExport()
    {
        Load();
        if (Current is not { } k)
        {
            FlashWarn = "経審の申請を選んでください。";
            return Redirect(SelfUrl(Id, Tab));
        }

        var stamp = DateTime.Today.ToString("yyyyMMdd");
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes)
            {
                var entry = zip.CreateEntry(name);
                using var s = entry.Open();
                s.Write(bytes);
            }

            // 1. 工事経歴書 (様式第二号の元データ)
            Add($"工事経歴書_{k.KeishinNo}_{stamp}.csv", CsvBytes(ProjectsGrid));

            // 2. 直前3年の各事業年度における工事施工金額 (様式第三号の元データ)
            Add($"工事施工金額_{k.KeishinNo}_{stamp}.csv", Utf8(WorkAmounts(k)));

            // 3. 技術職員名簿
            Add($"技術職員名簿_{k.KeishinNo}_{stamp}.csv", CsvBytes(Roster));

            // 4. 評点の内訳
            Add($"経審評点内訳_{k.KeishinNo}_{stamp}.csv", Utf8(Scores(k)));
        }

        return File(ms.ToArray(), "application/zip", $"経審帳票_{k.KeishinNo}_{stamp}.zip");
    }

    /// <summary>画面の表を CSV にする (一覧の CSV 出力と同じ形)。</summary>
    private byte[] CsvBytes(GridModel grid) => ((FileContentResult)Csv(grid, "x")).FileContents;

    private static byte[] Utf8(string text) =>
        new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();

    private static string WorkAmounts(Keishin k)
    {
        var sb = new StringBuilder();
        var years = k.TargetYears.ToList();

        sb.AppendLine("直前3年の各事業年度における工事施工金額");
        sb.AppendLine($"審査基準日,{k.BaseDate:yyyy/MM/dd}");
        sb.AppendLine();
        sb.Append("工事種別");
        foreach (var y in years) sb.Append($",{y}年度 元請(公共),{y}年度 元請(民間),{y}年度 下請,{y}年度 合計");
        sb.AppendLine();

        foreach (var type in k.Works.Select(w => (w.ConstTypeCode, w.ConstTypeName)).Distinct())
        {
            sb.Append(CsvText(type.ConstTypeName ?? type.ConstTypeCode));
            foreach (var y in years)
            {
                var w = k.Works.FirstOrDefault(x => x.ConstTypeCode == type.ConstTypeCode && x.FiscalYear == y);
                sb.Append($",{w?.PrimePublicAmount ?? 0},{w?.PrimePrivateAmount ?? 0}," +
                          $"{w?.SubAmount ?? 0},{w?.TotalAmount ?? 0}");
            }
            sb.AppendLine();
        }

        sb.Append("合計");
        foreach (var y in years)
        {
            var target = k.Works.Where(w => w.FiscalYear == y).ToList();
            sb.Append($",{target.Sum(w => w.PrimePublicAmount)},{target.Sum(w => w.PrimePrivateAmount)}," +
                      $"{target.Sum(w => w.SubAmount)},{target.Sum(w => w.TotalAmount)}");
        }
        sb.AppendLine();
        return sb.ToString();
    }

    private static string Scores(Keishin k)
    {
        var sb = new StringBuilder();
        sb.AppendLine("経営事項審査 評点の内訳 (試算)");
        sb.AppendLine($"申請番号,{k.KeishinNo}");
        sb.AppendLine($"審査基準日,{k.BaseDate:yyyy/MM/dd}");
        sb.AppendLine($"対象年度,{k.FiscalYear}年度");
        sb.AppendLine();
        sb.AppendLine("区分,内容,数値,評点,重み");
        sb.AppendLine($"X1,平均完成工事高,{k.TotalSales},{k.ScoreX1},0.25");
        sb.AppendLine($"X2,自己資本額,{k.EquityAmount},{k.ScoreX2},0.15");
        sb.AppendLine($"X2,平均利益額,{k.AverageProfit},,");
        sb.AppendLine($"Y,経営状況分析 A点,{k.AnalysisScoreA},{k.ScoreY},0.20");
        sb.AppendLine($"Z,技術職員数値,{k.EngineerPoints},{k.ScoreZ},0.25");
        sb.AppendLine($"Z,元請完成工事高,{k.PrimeSales},,");
        sb.AppendLine($"W,その他審査項目,,{k.ScoreW},0.15");
        sb.AppendLine($"P,総合評定値,,{k.ScoreP},");
        sb.AppendLine();
        sb.AppendLine("※ 評点の換算表が最新の告示と一致しているかを確認してから使用してください。");
        return sb.ToString();
    }

    private static string CsvText(string s) =>
        s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
