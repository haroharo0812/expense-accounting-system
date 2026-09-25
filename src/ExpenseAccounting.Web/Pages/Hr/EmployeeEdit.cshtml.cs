using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 社員の登録・編集 (WinForms 版 EmployeeEditForm)。個人情報・所属・給与の情報をひとつの画面でまとめて扱う。
/// マイナンバーは取り扱いに別の管理体制が要るため、この画面では持たない。
/// 所属・役職・基本給を変更すると、人事異動の履歴が自動で残る (EmployeeService.Save)。
/// </summary>
[Feature(Codes.Features.HrEmployee)]
public sealed class EmployeeEditModel : KikanPageModel
{
    public sealed class PayInput
    {
        public string? PayItemCode { get; set; }
        public decimal Amount { get; set; }
        public string? Remarks { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? EmployeeNo { get; set; }
    [BindProperty] public int? UserId { get; set; }
    [BindProperty] public string EmpStatus { get; set; } = Codes.EmpActive;
    [BindProperty] public string? LastName { get; set; }
    [BindProperty] public string? FirstName { get; set; }
    [BindProperty] public string? Gender { get; set; }
    [BindProperty] public string? LastNameKana { get; set; }
    [BindProperty] public string? FirstNameKana { get; set; }
    [BindProperty] public bool HasBirth { get; set; }
    [BindProperty] public DateTime BirthDate { get; set; } = new(1990, 1, 1);
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? PositionCode { get; set; }
    [BindProperty] public string EmploymentType { get; set; } = Codes.EmpRegular;
    [BindProperty] public DateTime HireDate { get; set; } = DateTime.Today;
    [BindProperty] public bool HasRetire { get; set; }
    [BindProperty] public DateTime RetireDate { get; set; } = DateTime.Today;
    [BindProperty] public string? PostalCode { get; set; }
    [BindProperty] public string? Address { get; set; }
    [BindProperty] public string? Phone { get; set; }
    [BindProperty] public string? EmergencyName { get; set; }
    [BindProperty] public string? EmergencyPhone { get; set; }
    [BindProperty] public decimal BasicSalary { get; set; }
    [BindProperty] public decimal CommuteAllowance { get; set; }
    [BindProperty] public decimal ResidentTax { get; set; }
    [BindProperty] public int DependentCount { get; set; }
    [BindProperty] public bool HasSpouse { get; set; }
    [BindProperty] public bool HealthInsured { get; set; }
    [BindProperty] public bool PensionInsured { get; set; }
    [BindProperty] public bool EmploymentInsured { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<PayInput> Pays { get; set; } = new();
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Employee E { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Position> Positions { get; private set; } = new();
    public List<User> Users { get; private set; } = new();

    /// <summary>固定の手当に使える項目 (支給・社員ごとの固定額)。</summary>
    public List<PayItem> PayItems { get; private set; } = new();

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public static readonly string[] Genders = { Codes.GenderMale, Codes.GenderFemale, Codes.GenderOther };
    public static readonly string[] Types = { Codes.EmpRegular, Codes.EmpContract, Codes.EmpPart, Codes.EmpOfficer };
    public static readonly string[] Statuses = { Codes.EmpActive, Codes.EmpLeave, Codes.EmpRetired };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Hr/Employees" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!Load(out var result)) return result!;
        FromModel();
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Load(out var result)) return result!;
        var e = E;

        e.EmployeeNo = EmployeeNo?.Trim() ?? "";
        e.LastName = LastName?.Trim() ?? "";
        e.FirstName = FirstName?.Trim() ?? "";
        e.LastNameKana = LastNameKana?.Trim() ?? "";
        e.FirstNameKana = FirstNameKana?.Trim() ?? "";
        e.Gender = Genders.Contains(Gender) ? Gender : null;
        e.BirthDate = HasBirth ? BirthDate.Date : null;

        var dept = Departments.FirstOrDefault(d => d.DeptCode == DeptCode);
        var position = Positions.FirstOrDefault(p => p.PositionCode == PositionCode);
        e.DeptCode = dept?.DeptCode ?? "";
        e.PositionCode = position?.PositionCode;
        e.PositionAllowance = position?.Allowance ?? 0m;
        e.UserId = Users.FirstOrDefault(u => u.UserId == UserId)?.UserId;
        e.EmploymentType = Types.Contains(EmploymentType) ? EmploymentType : Codes.EmpRegular;
        e.Status = Statuses.Contains(EmpStatus) ? EmpStatus : Codes.EmpActive;
        e.HireDate = HireDate.Date;
        e.RetireDate = HasRetire ? RetireDate.Date : null;

        e.PostalCode = PostalCode?.Trim() ?? "";
        e.Address = Address?.Trim() ?? "";
        e.Phone = Phone?.Trim() ?? "";
        e.EmergencyName = EmergencyName?.Trim() ?? "";
        e.EmergencyPhone = EmergencyPhone?.Trim() ?? "";

        e.BasicSalary = Money(BasicSalary);
        e.CommuteAllowance = Money(CommuteAllowance);
        e.ResidentTax = Money(ResidentTax);
        e.DependentCount = Math.Clamp(DependentCount, 0, 20);
        e.HasSpouse = HasSpouse;
        e.HealthInsured = HealthInsured;
        e.PensionInsured = PensionInsured;
        e.EmploymentInsured = EmploymentInsured;
        e.Remarks = Remarks?.Trim() ?? "";

        e.FixedPays = ReadPays();

        try
        {
            var warnings = S.Employees.Validate(e).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.Employees.Save(Me, e);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /// <summary>金額欄の値 (Ui.Money と同じく 0〜999,999,999 円・整数)。</summary>
    private static decimal Money(decimal v) => Math.Round(Math.Clamp(v, 0m, 999_999_999m), 0, MidpointRounding.AwayFromZero);

    /*================================================================
     * 読み込み
     *==============================================================*/

    private bool Load(out IActionResult? result)
    {
        result = null;

        if (!EmployeeService.CanEdit(Me))
        {
            FlashWarn = "社員情報の登録・変更は部門長・経理・役員・システム管理者だけが行えます。";
            result = Redirect(Back);
            return false;
        }

        Departments = S.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon).ToList();
        Positions = S.Employees.ListPositions();
        Users = S.Master.ListUsers();
        PayItems = S.Employees.ListPayItems().Where(i => i.IsEarning && i.CalcType == Codes.PayFixed).ToList();

        if (Id > 0)
        {
            var e = S.Employees.Get(Id);
            if (e is null)
            {
                FlashWarn = "対象の社員が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            if (Request.Method == "POST" && !string.IsNullOrEmpty(RowVersion))
            {
                try { e.RowVer = Convert.FromBase64String(RowVersion); } catch (FormatException) { }
            }
            E = e;
        }
        else
        {
            E = new Employee();
        }
        return true;
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadEmployee)。</summary>
    private void FromModel()
    {
        var e = E;
        Id = e.EmployeeId;
        EmployeeNo = e.EmployeeNo;
        LastName = e.LastName;
        FirstName = e.FirstName;
        LastNameKana = e.LastNameKana ?? "";
        FirstNameKana = e.FirstNameKana ?? "";
        Gender = Genders.Contains(e.Gender) ? e.Gender : "";
        HasBirth = e.BirthDate is not null;
        BirthDate = e.BirthDate ?? new DateTime(1990, 1, 1);
        DeptCode = Departments.Any(d => d.DeptCode == e.DeptCode) ? e.DeptCode : Departments.FirstOrDefault()?.DeptCode;
        PositionCode = Positions.Any(p => p.PositionCode == e.PositionCode) ? e.PositionCode : "";
        UserId = Users.Any(u => u.UserId == e.UserId) ? e.UserId : null;
        EmploymentType = e.EmploymentType;
        EmpStatus = e.Status;
        HireDate = e.HireDate;
        HasRetire = e.RetireDate is not null;
        RetireDate = e.RetireDate ?? DateTime.Today;
        PostalCode = e.PostalCode ?? "";
        Address = e.Address ?? "";
        Phone = e.Phone ?? "";
        EmergencyName = e.EmergencyName ?? "";
        EmergencyPhone = e.EmergencyPhone ?? "";
        BasicSalary = e.BasicSalary;
        CommuteAllowance = e.CommuteAllowance;
        ResidentTax = e.ResidentTax;
        DependentCount = e.DependentCount;
        HasSpouse = e.HasSpouse;
        HealthInsured = e.HealthInsured;
        PensionInsured = e.PensionInsured;
        EmploymentInsured = e.EmploymentInsured;
        Remarks = e.Remarks ?? "";
        RowVersion = e.RowVer is null ? null : Convert.ToBase64String(e.RowVer);

        Pays = e.FixedPays
            .Where(p => PayItems.Any(i => i.PayItemCode == p.PayItemCode))
            .Select(p => new PayInput { PayItemCode = p.PayItemCode, Amount = Math.Round(p.Amount, 0), Remarks = p.Remarks ?? "" })
            .ToList();

        ModelState.Clear();
    }

    private List<EmployeePay> ReadPays()
    {
        var list = new List<EmployeePay>();

        foreach (var row in Pays)
        {
            var item = PayItems.FirstOrDefault(i => i.PayItemCode == row.PayItemCode);
            if (item is null) continue;
            if (row.Amount == 0m) continue;

            list.Add(new EmployeePay
            {
                EmployeeId = E.EmployeeId,
                PayItemCode = item.PayItemCode,
                Amount = row.Amount,
                Remarks = row.Remarks,
            });
        }

        // 同じ項目を 2 行入れられないようにする (データベース側も一意制約で守っている)
        return list.GroupBy(p => p.PayItemCode).Select(g => g.First()).ToList();
    }

    /// <summary>入力中の月額の目安。給与計算そのものではなく、入力の確認に使う (WinForms 版 UpdateEstimate)。</summary>
    public string EstimateText
    {
        get
        {
            var allowance = Positions.FirstOrDefault(p => p.PositionCode == PositionCode)?.Allowance ?? 0m;
            var total = BasicSalary + allowance + CommuteAllowance;
            return $"月額の目安 : 基本給 {BasicSalary:N0} + 役職手当 {allowance:N0} + 通勤手当 {CommuteAllowance:N0} = {total:N0} 円 (固定の手当は別)";
        }
    }
}

/// <summary>_PayRow (固定の手当 1 行) に渡すもの。</summary>
public sealed record PayRow(string Key, EmployeeEditModel.PayInput Input, IReadOnlyList<PayItem> Items);
