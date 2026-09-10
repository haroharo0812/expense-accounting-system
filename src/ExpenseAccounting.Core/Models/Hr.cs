namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 人事
 *==================================================================*/

/// <summary>役職。役職手当の月額と、管理監督者かどうかを持つ。</summary>
public sealed class Position
{
    public string PositionCode { get; set; } = "";
    public string PositionName { get; set; } = "";
    public decimal Allowance { get; set; }

    /// <summary>管理監督者。時間外手当の対象にしない。</summary>
    public bool IsManager { get; set; }

    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;

    public override string ToString() => PositionName;
}

/// <summary>
/// 社員。利用者マスタ (ログインと承認に使う) とは別に、
/// 人事と給与のための情報をまとめて持つ。
/// ログインしない社員も登録できるよう、UserId は任意にしている。
/// </summary>
public sealed class Employee
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = "";
    public int? UserId { get; set; }
    public string? UserLoginId { get; set; }

    public string LastName { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string? LastNameKana { get; set; }
    public string? FirstNameKana { get; set; }
    public string? Gender { get; set; }
    public DateTime? BirthDate { get; set; }

    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? PositionCode { get; set; }
    public string? PositionName { get; set; }

    /// <summary>役職手当の月額 (役職マスタから引く)。</summary>
    public decimal PositionAllowance { get; set; }

    /// <summary>管理監督者か (役職マスタから引く)。時間外手当を付けない。</summary>
    public bool IsManagerPosition { get; set; }

    public string EmploymentType { get; set; } = Codes.EmpRegular;
    public string Status { get; set; } = Codes.EmpActive;
    public DateTime HireDate { get; set; } = DateTime.Today;
    public DateTime? RetireDate { get; set; }

    public string? PostalCode { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? EmergencyName { get; set; }
    public string? EmergencyPhone { get; set; }

    public decimal BasicSalary { get; set; }
    public decimal CommuteAllowance { get; set; }
    public int DependentCount { get; set; }
    public bool HasSpouse { get; set; }

    public bool HealthInsured { get; set; } = true;
    public bool PensionInsured { get; set; } = true;
    public bool EmploymentInsured { get; set; } = true;
    public decimal ResidentTax { get; set; }

    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[]? RowVer { get; set; }

    /// <summary>社員ごとの固定手当 (資格手当・家族手当など)。</summary>
    public List<EmployeePay> FixedPays { get; set; } = new();

    public string FullName => $"{LastName} {FirstName}";

    public string FullNameKana =>
        string.IsNullOrWhiteSpace(LastNameKana) && string.IsNullOrWhiteSpace(FirstNameKana)
            ? "" : $"{LastNameKana} {FirstNameKana}".Trim();

    /// <summary>一覧やコンボボックスに出す表記。</summary>
    public string DisplayName => $"{EmployeeNo} {FullName}";

    public string EmploymentTypeName => Codes.EmploymentTypeName(EmploymentType);
    public string StatusName => Codes.EmployeeStatusName(Status);
    public string GenderName => Codes.GenderName(Gender);

    public bool IsActive => Status == Codes.EmpActive;

    /// <summary>給与計算の対象か。休職・退職は対象にしない。</summary>
    public bool IsPayrollTarget => Status == Codes.EmpActive;

    /// <summary>基準日時点の年齢。介護保険の加算の判定に使う。</summary>
    public int? AgeAt(DateTime baseDate)
    {
        if (BirthDate is not { } b) return null;

        var age = baseDate.Year - b.Year;
        if (baseDate.Month < b.Month || (baseDate.Month == b.Month && baseDate.Day < b.Day)) age--;
        return age;
    }

    public int? Age => AgeAt(DateTime.Today);

    /// <summary>基準日時点の勤続年数 (満年数)。</summary>
    public int ServiceYearsAt(DateTime baseDate)
    {
        var end = RetireDate is { } r && r < baseDate ? r : baseDate;
        var years = end.Year - HireDate.Year;
        if (end.Month < HireDate.Month || (end.Month == HireDate.Month && end.Day < HireDate.Day)) years--;
        return Math.Max(0, years);
    }

    public int ServiceYears => ServiceYearsAt(DateTime.Today);

    /// <summary>扶養親族等の数 (配偶者を含む)。源泉所得税の計算に使う。</summary>
    public int DependentTotal => DependentCount + (HasSpouse ? 1 : 0);

    public override string ToString() => DisplayName;
}

/// <summary>人事異動の履歴。入社・異動・昇格・休職・退職・給与改定を時系列で残す。</summary>
public sealed class EmployeeHistory
{
    public int HistoryId { get; set; }
    public int EmployeeId { get; set; }
    public DateTime EventDate { get; set; } = DateTime.Today;
    public string EventType { get; set; } = Codes.HrTransfer;
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }
    public string? PositionCode { get; set; }
    public string? PositionName { get; set; }
    public decimal? BasicSalary { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }

    public string EventTypeName => Codes.HrEventName(EventType);

    /// <summary>異動後の所属・役職・給与を 1 行の文にまとめる。</summary>
    public string ChangeText
    {
        get
        {
            var parts = new List<string>();
            if (DeptName is not null) parts.Add(DeptName);
            if (PositionName is not null) parts.Add(PositionName);
            if (BasicSalary is { } s) parts.Add($"基本給 {s:#,0} 円");
            return string.Join(" / ", parts);
        }
    }
}

/// <summary>社員マスタの絞り込み条件。</summary>
public sealed class EmployeeFilter
{
    public string? DeptCode { get; set; }
    public string? Status { get; set; } = Codes.EmpActive;
    public string? EmploymentType { get; set; }
    public string? Keyword { get; set; }
}

/*====================================================================
 * 給与
 *==================================================================*/

/// <summary>支給控除項目。</summary>
public sealed class PayItem
{
    public string PayItemCode { get; set; } = "";
    public string PayItemName { get; set; } = "";
    public string ItemType { get; set; } = Codes.PayEarning;
    public string CalcType { get; set; } = Codes.PayFixed;

    /// <summary>課税対象か。通勤手当のような非課税の支給は 0 にする。</summary>
    public bool IsTaxable { get; set; } = true;

    /// <summary>社会保険の算定基礎に入れるか。</summary>
    public bool IsInsuranceBase { get; set; } = true;

    /// <summary>割増賃金 (時間外手当) の基礎に入れるか。通勤手当・家族手当は法律上の除外項目。</summary>
    public bool IsOvertimeBase { get; set; } = true;

    public string? AccountCode { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;

    public string ItemTypeName => Codes.PayItemTypeName(ItemType);
    public string CalcTypeName => Codes.PayCalcTypeName(CalcType);
    public bool IsEarning => ItemType == Codes.PayEarning;

    public override string ToString() => PayItemName;
}

/// <summary>社員ごとの固定支給控除。</summary>
public sealed class EmployeePay
{
    public int EmployeePayId { get; set; }
    public int EmployeeId { get; set; }
    public string PayItemCode { get; set; } = "";
    public string? PayItemName { get; set; }
    public string? ItemType { get; set; }
    public decimal Amount { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public string? Remarks { get; set; }

    /// <summary>指定した日に有効な設定か。</summary>
    public bool IsValidOn(DateTime date) =>
        (ValidFrom is null || ValidFrom.Value.Date <= date.Date) &&
        (ValidTo is null || ValidTo.Value.Date >= date.Date);
}

/// <summary>標準報酬月額の等級。</summary>
public sealed class InsuranceGrade
{
    public int GradeNo { get; set; }
    public int? PensionGradeNo { get; set; }
    public decimal StandardAmount { get; set; }
    public decimal LowerAmount { get; set; }
    public decimal? UpperAmount { get; set; }

    /// <summary>報酬月額がこの等級に当たるか (下限以上・上限未満)。</summary>
    public bool Matches(decimal monthly) =>
        monthly >= LowerAmount && (UpperAmount is null || monthly < UpperAmount.Value);

    /// <summary>厚生年金の対象等級か。上下限の外側は対象外になる。</summary>
    public bool HasPension => PensionGradeNo is not null;
}

/// <summary>給与計算 (年月ごとに 1 件)。</summary>
public sealed class Payroll
{
    public int PayrollId { get; set; }

    /// <summary>対象年月 (yyyyMM)。</summary>
    public string PeriodYm { get; set; } = DateTime.Today.ToString("yyyyMM");

    public DateTime PayDate { get; set; } = DateTime.Today;
    public string Title { get; set; } = "";
    public string Status { get; set; } = Codes.PayrollDraft;
    public decimal TotalEarning { get; set; }
    public decimal TotalDeduction { get; set; }
    public decimal TotalNet { get; set; }
    public int EmployeeCount { get; set; }
    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[]? RowVer { get; set; }

    public List<PayrollDetail> Details { get; set; } = new();

    public string StatusName => Codes.PayrollStatusName(Status);
    public bool IsFixed => Status == Codes.PayrollFixed;

    /// <summary>確定した給与は再計算しない。</summary>
    public bool IsEditable => !IsFixed;

    /// <summary>「2026年9月分」のような表記。</summary>
    public string PeriodText =>
        PeriodYm.Length == 6 ? $"{PeriodYm[..4]}年{int.Parse(PeriodYm[4..])}月分" : PeriodYm;

    /// <summary>年月の 1 日。集計の基準日に使う。</summary>
    public DateTime PeriodStart =>
        PeriodYm.Length == 6 && int.TryParse(PeriodYm[..4], out var y) && int.TryParse(PeriodYm[4..], out var m)
            ? new DateTime(y, m, 1) : DateTime.Today;
}

/// <summary>社員ごとの給与計算の結果。給与明細書 1 枚に当たる。</summary>
public sealed class PayrollDetail
{
    public int PayrollDetailId { get; set; }
    public int PayrollId { get; set; }
    public int EmployeeId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? EmployeeName { get; set; }
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }

    public decimal WorkDays { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal TotalEarning { get; set; }
    public decimal TaxableEarning { get; set; }
    public decimal InsuranceBase { get; set; }
    public decimal HealthInsurance { get; set; }
    public decimal PensionInsurance { get; set; }
    public decimal EmploymentInsurance { get; set; }
    public decimal IncomeTax { get; set; }
    public decimal ResidentTax { get; set; }
    public decimal TotalDeduction { get; set; }
    public decimal NetPay { get; set; }
    public string? Remarks { get; set; }

    public List<PayrollLine> Lines { get; set; } = new();

    /// <summary>社会保険料の合計 (源泉徴収票の「社会保険料等の金額」に当たる)。</summary>
    public decimal SocialInsurance => HealthInsurance + PensionInsurance + EmploymentInsurance;

    /// <summary>支給のうち非課税の分 (通勤手当など)。</summary>
    public decimal NonTaxableEarning => TotalEarning - TaxableEarning;

    public List<PayrollLine> Earnings =>
        Lines.Where(l => l.ItemType == Codes.PayEarning).OrderBy(l => l.DisplayOrder).ToList();

    public List<PayrollLine> Deductions =>
        Lines.Where(l => l.ItemType == Codes.PayDeduction).OrderBy(l => l.DisplayOrder).ToList();
}

/// <summary>給与明細の 1 行 (項目ごとの金額)。</summary>
public sealed class PayrollLine
{
    public int PayrollLineId { get; set; }
    public int PayrollDetailId { get; set; }
    public string PayItemCode { get; set; } = "";
    public string? PayItemName { get; set; }
    public string? ItemType { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public decimal Amount { get; set; }
}

/// <summary>源泉徴収票。1 年分の給与を社員ごとに集計したもの。</summary>
public sealed class WithholdingSlip
{
    public int SlipId { get; set; }
    public int TargetYear { get; set; } = DateTime.Today.Year;
    public int EmployeeId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? EmployeeName { get; set; }
    public string? EmployeeKana { get; set; }
    public string? Address { get; set; }
    public string? PositionName { get; set; }

    /// <summary>支払金額 (課税対象の支給の年間合計)。</summary>
    public decimal PaymentAmount { get; set; }

    /// <summary>給与所得控除額。</summary>
    public decimal EmploymentDeduction { get; set; }

    /// <summary>給与所得控除後の金額。</summary>
    public decimal IncomeAfterDeduction { get; set; }

    /// <summary>社会保険料等の金額。</summary>
    public decimal SocialInsurance { get; set; }

    /// <summary>所得控除の額の合計額。</summary>
    public decimal DeductionTotal { get; set; }

    /// <summary>源泉徴収税額。</summary>
    public decimal WithholdingTax { get; set; }

    public int DependentCount { get; set; }
    public bool HasSpouse { get; set; }
    public string Status { get; set; } = Codes.SlipDraft;
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }

    public string StatusName => Status == Codes.SlipFixed ? "確定" : "作成中";

    /// <summary>課税される所得金額。所得控除を引いた残り (マイナスにはしない)。</summary>
    public decimal TaxableIncome => Math.Max(0m, IncomeAfterDeduction - DeductionTotal);
}

/*====================================================================
 * 人員手配
 *==================================================================*/

/// <summary>
/// 人員手配。工事・製造ロット・作業依頼に対して、
/// 「いつ・誰を・どれだけ」割り当てるかの予定を持つ。
/// </summary>
public sealed class Assignment
{
    public int AssignmentId { get; set; }
    public string TargetType { get; set; } = Codes.AsgProject;
    public int TargetId { get; set; }

    /// <summary>対象の表示名 (工事名・ロット番号など)。</summary>
    public string? TargetName { get; set; }

    public int EmployeeId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? EmployeeName { get; set; }
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }

    public string? RoleName { get; set; }
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today;

    /// <summary>稼働率 (%)。1 日の何割をこの手配に充てるか。</summary>
    public int AllocationRate { get; set; } = 100;

    public decimal PlannedHours { get; set; }
    public string Status { get; set; } = Codes.AsgPlanned;
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[]? RowVer { get; set; }

    /// <summary>同じ期間に重なる他の手配の稼働率の合計 (自分を含む)。</summary>
    public int OverlapRate { get; set; }

    public string TargetTypeName => Codes.AssignTargetName(TargetType);
    public string StatusName => Codes.AssignStatusName(Status);

    public bool IsActive => Status is Codes.AsgPlanned or Codes.AsgConfirmed;
    public bool IsEditable => Status != Codes.AsgDone;

    public string PeriodText => $"{StartDate:yyyy/MM/dd} 〜 {EndDate:yyyy/MM/dd}";

    /// <summary>手配している日数 (両端を含む)。</summary>
    public int Days => (EndDate.Date - StartDate.Date).Days + 1;

    /// <summary>稼働率を加味した延べ日数。</summary>
    public decimal ManDays => Math.Round(Days * AllocationRate / 100m, 2);

    /// <summary>他の手配と合わせて上限を超えているか。</summary>
    public bool IsOverBooked(int maxRate) => IsActive && OverlapRate > maxRate;

    /// <summary>指定した期間と日が重なるか。</summary>
    public bool Overlaps(DateTime from, DateTime to) =>
        StartDate.Date <= to.Date && EndDate.Date >= from.Date;
}

/// <summary>人員手配の絞り込み条件。</summary>
public sealed class AssignmentFilter
{
    public string? TargetType { get; set; }
    public int? TargetId { get; set; }
    public int? EmployeeId { get; set; }
    public string? DeptCode { get; set; }
    public string? Status { get; set; }

    /// <summary>この期間に重なる手配だけを対象にする。</summary>
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    /// <summary>取消した手配を含めるか。</summary>
    public bool IncludeCanceled { get; set; }
}

/// <summary>社員ごとの手配の状況 (人員手配の画面の集計行)。</summary>
public sealed class AssignmentWorkload
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string DeptName { get; set; } = "";

    /// <summary>期間内の手配の件数。</summary>
    public int Count { get; set; }

    /// <summary>期間内の予定工数の合計。</summary>
    public decimal PlannedHours { get; set; }

    /// <summary>期間内で稼働率の合計が上限を超えた日数。</summary>
    public int OverBookedDays { get; set; }

    /// <summary>手配が 1 件も無い社員か。空きの確認に使う。</summary>
    public bool IsFree => Count == 0;
}
