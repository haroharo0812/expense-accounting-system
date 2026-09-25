using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// 連結精算表 (WinForms 版 ConsolWorksheetView)。
///
/// 個別合算 → 消去 → 連結 の並びで、どこで数字が動いたかが見える。
/// 会社ごとの列も出すので、どの会社の残高が効いているかも分かる。
///
/// 選べるのは取込が済んだ (下書きでない) 連結パッケージだけ。
/// </summary>
[Feature(Codes.Features.ConsolWorksheet)]
public sealed class WorksheetModel : KikanPageModel
{
    /// <summary>連結パッケージの ID。無ければ先頭。</summary>
    [BindProperty(SupportsGet = true)] public int? Package { get; set; }

    /// <summary>0=貸借対照表 / 1=損益計算書 / 2=すべて</summary>
    [BindProperty(SupportsGet = true)] public int Statement { get; set; } = 2;

    public static readonly string[] Statements = { "貸借対照表", "損益計算書", "すべて" };

    public List<Consolidation> Packages { get; private set; } = new();
    public Consolidation? Selected { get; private set; }
    public GridModel Grid { get; } = new() { Selectable = false };
    public string Summary { get; private set; } = "";
    public string ProfitText { get; private set; } = "";
    public bool ProfitNegative { get; private set; }

    public void OnGet() => Load();

    private void Load()
    {
        Packages = (TryGet(() => S.Consolidation.ListConsolidations()) ?? new List<Consolidation>())
            .Where(c => c.Status != Codes.CnsDraft).ToList();

        Selected = Packages.FirstOrDefault(p => p.ConsolidationId == Package) ?? Packages.FirstOrDefault();
        Package = Selected?.ConsolidationId;

        if (Selected is null)
        {
            Summary = "取込が済んだ連結パッケージがありません。";
            return;
        }

        var rows = TryGet(() => S.Consolidation.GetWorksheet(Selected.ConsolidationId)) ?? new List<ConsolWorksheetRow>();
        var companies = TryGet(() => S.Consolidation.ListConsolCompanies(Selected.ConsolidationId)) ?? new List<ConsolCompany>();

        /* 列 */
        Grid.Col("Section", "区分", 140).Col("Account", "連結科目", 200);

        // 列見出しは略称を使う。正式名称は幅に収まらず折り返して切れてしまう。
        var shortNames = (TryGet(() => S.Companies.ListCompanies(activeOnly: false)) ?? new List<Company>())
            .ToDictionary(c => c.CompanyCode, c => c.ShortName, StringComparer.OrdinalIgnoreCase);

        foreach (var c in companies)
        {
            var label = shortNames.GetValueOrDefault(c.CompanyCode, c.CompanyName);
            Grid.Money($"C_{c.CompanyCode}", label, 130);
        }

        Grid.Money("Simple", "個別合算", 140).Money("ElimDr", "消去 借方", 120)
            .Money("ElimCr", "消去 貸方", 120).Money("Consolidated", "連結", 140);

        /* 行 */
        var filter = Statement switch
        {
            0 => "BS",
            1 => "PL",
            _ => null,
        };
        var target = filter is null ? rows : rows.Where(r => r.StatementType == filter).ToList();

        foreach (var r in target)
        {
            var values = new List<object?> { r.SectionName, r.ConsolAccountName };
            foreach (var c in companies) values.Add(r.ByCompany.GetValueOrDefault(c.CompanyCode));
            values.Add(r.Simple);
            values.Add(r.ElimDebit == 0 ? null : r.ElimDebit);
            values.Add(r.ElimCredit == 0 ? null : r.ElimCredit);
            values.Add(r.Consolidated);

            var row = Grid.Add(null, values.ToArray());
            if (r.ElimDebit != 0 || r.ElimCredit != 0)
            {
                row.Css("ElimDr", "text-danger");
                row.Css("ElimCr", "text-danger");
            }
            row.Css("Consolidated", "bold");
        }

        var bsCount = rows.Count(r => r.StatementType == "BS");
        var plCount = rows.Count(r => r.StatementType == "PL");
        var elimTotal = rows.Sum(r => r.ElimDebit);
        Summary = $"科目 {target.Count} 行 (BS {bsCount} / PL {plCount}) ／ 消去の総額 {elimTotal:N0} 円";

        /* 連結損益 */
        if (TryGet(() => S.Consolidation.GetProfitSummary(Selected.ConsolidationId)) is { } s)
        {
            ProfitText =
                $"売上高 {s.Sales:N0}　　売上総利益 {s.GrossProfit:N0} ({s.GrossMarginRate:0.0}%)　　" +
                $"営業利益 {s.OperatingProfit:N0} ({s.OperatingMarginRate:0.0}%)　　経常利益 {s.OrdinaryProfit:N0}" +
                Environment.NewLine +
                $"税引前当期純利益 {s.PretaxProfit:N0}　　当期純利益 {s.NetProfit:N0}　　" +
                $"うち非支配株主に帰属 {s.MinorityProfit:N0}　　親会社株主に帰属する当期純利益 {s.ParentNetProfit:N0}";
            ProfitNegative = s.ParentNetProfit < 0;
        }
    }

    /// <summary>[CSV出力] (WinForms 版と同じく、いま表示している行と列)。</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力するデータがありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "連結精算表");
    }
}
