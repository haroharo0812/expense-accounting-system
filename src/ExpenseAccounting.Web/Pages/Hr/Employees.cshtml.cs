using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 社員マスタ (WinForms 版 EmployeeListView)。個人情報と所属・給与情報を登録し、右側で人事異動の履歴を見る。
/// 個人情報を扱う画面なので、表示できるロールを絞っている (機能キー hr.employee)。
/// </summary>
[Feature(Codes.Features.HrEmployee)]
public sealed class EmployeesModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }

    /// <summary>0=在籍 / 1=休職 / 2=退職 / 3=すべて</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }

    /// <summary>0=すべて / 1=正社員 / 2=契約社員 / 3=パート・アルバイト / 4=役員</summary>
    [BindProperty(SupportsGet = true)] public int EmpType { get; set; }

    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>最初から選んでおく社員 (異動の登録から戻ったときなど)。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    public GridModel Grid { get; } = new();
    public GridModel History { get; } = new("history") { Selectable = false, EmptyText = "社員を選ぶと履歴が表示されます。" };
    public List<Employee> Rows { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    public static readonly string[] StatusNames = { "在籍", "休職", "退職", "すべて" };
    public static readonly string[] TypeNames = { "すべて", "正社員", "契約社員", "パート・アルバイト", "役員" };

    public void OnGet() => Load();

    private void Load()
    {
        Departments = S.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon).ToList();

        var filter = new EmployeeFilter
        {
            DeptCode = Departments.Any(d => d.DeptCode == Dept) ? Dept : null,
            Status = Status switch
            {
                0 => Codes.EmpActive,
                1 => Codes.EmpLeave,
                2 => Codes.EmpRetired,
                _ => null,
            },
            EmploymentType = EmpType switch
            {
                1 => Codes.EmpRegular,
                2 => Codes.EmpContract,
                3 => Codes.EmpPart,
                4 => Codes.EmpOfficer,
                _ => null,
            },
            Keyword = Keyword ?? "",
        };

        Rows = S.Employees.Search(filter);

        Grid.Col("No", "社員番号", 90).Col("Name", "氏名", 130).Col("Kana", "フリガナ", 150).Col("Dept", "所属", 110)
            .Col("Position", "役職", 100).Col("Type", "雇用区分", 120).Col("Status", "在籍", 70).Date("Hire", "入社日", 96)
            .Col("Years", "勤続", 56, rightAlign: true).Col("Age", "年齢", 56, rightAlign: true).Money("Basic", "基本給", 110)
            .Col("Insurance", "社会保険", 130).Col("Login", "利用者", 100);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var e in Rows)
        {
            var insurance = new List<string>();
            if (e.HealthInsured) insurance.Add("健保");
            if (e.PensionInsured) insurance.Add("厚年");
            if (e.EmploymentInsured) insurance.Add("雇用");

            var row = Grid.Add(e.EmployeeId, e.EmployeeNo, e.FullName, e.FullNameKana, e.DeptName ?? "", e.PositionName ?? "",
                e.EmploymentTypeName, e.StatusName, e.HireDate, $"{e.ServiceYears}年", e.Age?.ToString() ?? "-", e.BasicSalary,
                insurance.Count == 0 ? "なし" : string.Join("・", insurance), e.UserLoginId ?? "-");
            row.Label = e.DisplayName;
            row.Href = $"/Hr/EmployeeEdit?id={e.EmployeeId}&returnUrl={back}";
            if (!e.IsActive) row.RowClass = "text-sub";
        }

        if (Sel is { } sel && Rows.Any(e => e.EmployeeId == sel))
        {
            Grid.SelectedKey = sel.ToString();
            FillHistory(sel);
        }
        else
        {
            FillHistory(null);
        }
    }

    public string Summary =>
        $"{Rows.Count} 名 (在籍 {Rows.Count(e => e.IsActive)} 名) / 基本給合計 {Rows.Where(e => e.IsActive).Sum(e => e.BasicSalary):N0} 円";

    /// <summary>人事異動の履歴の表 (選んだ社員の分)。</summary>
    private void FillHistory(int? employeeId)
    {
        History.Date("Date", "発令日", 96).Col("Type", "種別", 90).Col("Change", "内容", 190);
        if (employeeId is not { } id) return;

        foreach (var h in S.Employees.ListHistory(id))
            History.Add(null, h.EventDate, h.EventTypeName,
                string.IsNullOrEmpty(h.ChangeText) ? h.Description ?? "" : h.ChangeText);
    }

    /// <summary>行を選んだときに画面から呼ぶ (人事異動の履歴の表だけを返す)。</summary>
    public IActionResult OnGetHistory(int employeeId)
    {
        History.EmptyText = "履歴はありません。";
        FillHistory(employeeId);
        return Partial("_Grid", History);
    }

    public IActionResult OnGetCsv()
    {
        Load();
        return Csv(Grid, "社員一覧");
    }
}
