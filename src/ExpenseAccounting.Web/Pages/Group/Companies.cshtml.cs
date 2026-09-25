namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// グループ会社の一覧 (WinForms 版 GroupCompanyView)。
///
/// 会社ごとにデータベースが分かれているので、
/// どの会社がどのデータベースを使っていて、いま繋がるかどうかを出す。
///
/// [会社を追加] [編集] は /Group/CompanyEdit、[データベースを作成] は
/// /Group/CompanyEdit?provision=true (作成前の確認) へ移る。
/// [接続を確認] は一覧を読み直す (WinForms 版と同じく ListWithStatus で各社に接続し直す)。
/// </summary>
[Feature(Codes.Features.GroupCompany)]
public sealed class CompaniesModel : KikanPageModel
{
    public GridModel Grid { get; } = new();
    public List<Company> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";

    public void OnGet() => Load();

    private void Load()
    {
        Rows = TryGet(() => S.Companies.ListWithStatus()) ?? new List<Company>();

        Grid.Col("Code", "会社コード", 90).Col("Name", "会社名", 220).Col("Parent", "親会社", 90)
            .Col("Ratio", "持株比率", 80, rightAlign: true).Col("Scope", "連結", 70)
            .Col("Db", "データベース", 220).Col("Fiscal", "決算月", 70, rightAlign: true)
            .Col("State", "接続", 260);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var c in Rows)
        {
            var row = Grid.Add(c.CompanyCode,
                c.CompanyCode, c.CompanyName,
                c.IsParent ? "親会社" : c.ParentCompanyCode ?? "",
                $"{c.OwnershipRatio:0.##}%", c.ScopeName, c.DatabaseName,
                $"{c.FiscalMonth}月",
                c.ConnectionError is null ? "接続できます" : c.ConnectionError);

            row.Label = $"{c.CompanyCode} {c.CompanyName}";
            row.Href = $"/Group/CompanyEdit?code={Uri.EscapeDataString(c.CompanyCode)}&returnUrl={back}";
            row.Css("State", c.ConnectionError is not null ? "text-danger" : "text-accent");
            if (c.IsParent) row.Css("Parent", "bold");
            if (!c.IsActive) row.RowClass = "muted";
        }

        var ok = Rows.Count(c => c.ConnectionError is null);
        string group;
        try { group = S.Companies.GroupName; }
        catch { group = ""; }
        Summary = $"{group} : {Rows.Count} 社 / 接続できる会社 {ok} 社" +
                  (S.CurrentCompany is { } cur ? $" ／ いま開いている会社 : {cur.CompanyName}" : "");
    }
}
