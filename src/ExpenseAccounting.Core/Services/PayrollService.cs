using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 給与計算。
///
///   年月ごとに 1 件の給与計算を作る
///     → 在籍している社員を並べ、支給と控除を計算する
///     → 勤務日数・時間外時間・その他控除は画面で直してから再計算する
///     → 確定すると金額が固定され、給与仕訳が起票される
///
/// 年が明けたら、その年の給与を集計して源泉徴収票を作る。
///
/// 社会保険料と所得税の計算は <see cref="PayrollCalculator"/> に分けてあり、
/// 料率はシステム設定から読む。制度改定はコードではなく設定の変更で吸収する。
/// </summary>
public sealed class PayrollService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly EmployeeService _employees;

    public PayrollService(Database db, AuditService audit, EmployeeService employees)
    {
        _db = db;
        _audit = audit;
        _employees = employees;
    }

    /*================================================================
     * 料率・等級
     *==============================================================*/

    public PayrollRates LoadRates()
    {
        var c = new MasterService(_db, _audit).LoadConfig();

        decimal Dec(string key, decimal fallback) =>
            c.TryGetValue(key, out var v) && decimal.TryParse(v, out var d) ? d : fallback;

        int Int(string key, int fallback) =>
            c.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : fallback;

        return new PayrollRates
        {
            HealthRate = Dec(Codes.CfgPayHealthRate, 9.98m),
            CareRate = Dec(Codes.CfgPayCareRate, 1.59m),
            CareAge = Int(Codes.CfgPayCareAge, 40),
            PensionRate = Dec(Codes.CfgPayPensionRate, 18.30m),
            EmploymentRate = Dec(Codes.CfgPayEmpInsRate, 0.55m),
            OvertimeRate = Dec(Codes.CfgPayOvertimeRate, 125m),
            MonthlyHours = Dec(Codes.CfgPayMonthlyHours, 160m),
            BasicDeduction = Dec(Codes.CfgPayBasicDeduction, 480000m),
            DependentDeduction = Dec(Codes.CfgPayDependentDed, 380000m),
        };
    }

    public List<InsuranceGrade> ListGrades() => _db.Query(@"
SELECT GradeNo, PensionGradeNo, StandardAmount, LowerAmount, UpperAmount
FROM dbo.m_insurance_grade ORDER BY GradeNo;",
        r => new InsuranceGrade
        {
            GradeNo = Database.GetInt(r, "GradeNo"),
            PensionGradeNo = Database.GetIntOrNull(r, "PensionGradeNo"),
            StandardAmount = Database.GetDecimal(r, "StandardAmount"),
            LowerAmount = Database.GetDecimal(r, "LowerAmount"),
            UpperAmount = Database.GetDecimalOrNull(r, "UpperAmount"),
        });

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT p.PayrollId, p.PeriodYm, p.PayDate, p.Title, p.Status,
       p.TotalEarning, p.TotalDeduction, p.TotalNet, p.EmployeeCount,
       p.JournalId, j.JournalNo, p.FixedAt, p.FixedByUserId, p.Remarks,
       p.CreatedAt, p.UpdatedAt, p.RowVer
FROM dbo.t_payroll p
LEFT JOIN dbo.t_journal j ON j.JournalId = p.JournalId";

    private static Payroll Map(SqlDataReader r) => new()
    {
        PayrollId = Database.GetInt(r, "PayrollId"),
        PeriodYm = Database.GetString(r, "PeriodYm"),
        PayDate = Database.GetDate(r, "PayDate"),
        Title = Database.GetString(r, "Title"),
        Status = Database.GetString(r, "Status"),
        TotalEarning = Database.GetDecimal(r, "TotalEarning"),
        TotalDeduction = Database.GetDecimal(r, "TotalDeduction"),
        TotalNet = Database.GetDecimal(r, "TotalNet"),
        EmployeeCount = Database.GetInt(r, "EmployeeCount"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Payroll> ListPayrolls(int? year = null) => _db.Query(Select + @"
WHERE (@Year IS NULL OR LEFT(p.PeriodYm, 4) = @Year)
ORDER BY p.PeriodYm DESC;",
        Map, ("@Year", year?.ToString()));

    public Payroll? Get(int payrollId, bool withDetails = true)
    {
        var p = _db.QueryFirst(Select + " WHERE p.PayrollId = @Id;", Map, ("@Id", payrollId));
        if (p is null) return null;

        if (withDetails)
        {
            p.Details = ListDetails(payrollId);
            var lines = ListLines(payrollId);
            foreach (var d in p.Details)
                d.Lines = lines.Where(l => l.PayrollDetailId == d.PayrollDetailId).ToList();
        }
        return p;
    }

    public List<PayrollDetail> ListDetails(int payrollId) => _db.Query(@"
SELECT d.PayrollDetailId, d.PayrollId, d.EmployeeId, e.EmployeeNo,
       e.LastName + N' ' + e.FirstName AS EmployeeName, e.DeptCode, dp.DeptName,
       d.WorkDays, d.OvertimeHours, d.TotalEarning, d.TaxableEarning, d.InsuranceBase,
       d.HealthInsurance, d.PensionInsurance, d.EmploymentInsurance,
       d.IncomeTax, d.ResidentTax, d.TotalDeduction, d.NetPay, d.Remarks
FROM dbo.t_payroll_detail d
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
INNER JOIN dbo.m_department dp ON dp.DeptCode = e.DeptCode
WHERE d.PayrollId = @Id
ORDER BY e.EmployeeNo;",
        r => new PayrollDetail
        {
            PayrollDetailId = Database.GetInt(r, "PayrollDetailId"),
            PayrollId = Database.GetInt(r, "PayrollId"),
            EmployeeId = Database.GetInt(r, "EmployeeId"),
            EmployeeNo = Database.GetStringOrNull(r, "EmployeeNo"),
            EmployeeName = Database.GetStringOrNull(r, "EmployeeName"),
            DeptCode = Database.GetStringOrNull(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            WorkDays = Database.GetDecimal(r, "WorkDays"),
            OvertimeHours = Database.GetDecimal(r, "OvertimeHours"),
            TotalEarning = Database.GetDecimal(r, "TotalEarning"),
            TaxableEarning = Database.GetDecimal(r, "TaxableEarning"),
            InsuranceBase = Database.GetDecimal(r, "InsuranceBase"),
            HealthInsurance = Database.GetDecimal(r, "HealthInsurance"),
            PensionInsurance = Database.GetDecimal(r, "PensionInsurance"),
            EmploymentInsurance = Database.GetDecimal(r, "EmploymentInsurance"),
            IncomeTax = Database.GetDecimal(r, "IncomeTax"),
            ResidentTax = Database.GetDecimal(r, "ResidentTax"),
            TotalDeduction = Database.GetDecimal(r, "TotalDeduction"),
            NetPay = Database.GetDecimal(r, "NetPay"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", payrollId));

    private List<PayrollLine> ListLines(int payrollId) => _db.Query(@"
SELECT l.PayrollLineId, l.PayrollDetailId, l.PayItemCode, i.PayItemName, i.ItemType, i.DisplayOrder, l.Amount
FROM dbo.t_payroll_line l
INNER JOIN dbo.t_payroll_detail d ON d.PayrollDetailId = l.PayrollDetailId
INNER JOIN dbo.m_pay_item i ON i.PayItemCode = l.PayItemCode
WHERE d.PayrollId = @Id
ORDER BY i.DisplayOrder, l.PayItemCode;",
        r => new PayrollLine
        {
            PayrollLineId = Database.GetInt(r, "PayrollLineId"),
            PayrollDetailId = Database.GetInt(r, "PayrollDetailId"),
            PayItemCode = Database.GetString(r, "PayItemCode"),
            PayItemName = Database.GetStringOrNull(r, "PayItemName"),
            ItemType = Database.GetStringOrNull(r, "ItemType"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            Amount = Database.GetDecimal(r, "Amount"),
        }, ("@Id", payrollId));

    /// <summary>1 人分の給与明細 (給与明細書の印刷に使う)。</summary>
    public PayrollDetail? GetDetail(int payrollDetailId)
    {
        var d = _db.QueryFirst(@"
SELECT d.PayrollDetailId, d.PayrollId, d.EmployeeId, e.EmployeeNo,
       e.LastName + N' ' + e.FirstName AS EmployeeName, e.DeptCode, dp.DeptName,
       d.WorkDays, d.OvertimeHours, d.TotalEarning, d.TaxableEarning, d.InsuranceBase,
       d.HealthInsurance, d.PensionInsurance, d.EmploymentInsurance,
       d.IncomeTax, d.ResidentTax, d.TotalDeduction, d.NetPay, d.Remarks
FROM dbo.t_payroll_detail d
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
INNER JOIN dbo.m_department dp ON dp.DeptCode = e.DeptCode
WHERE d.PayrollDetailId = @Id;",
            r => new PayrollDetail
            {
                PayrollDetailId = Database.GetInt(r, "PayrollDetailId"),
                PayrollId = Database.GetInt(r, "PayrollId"),
                EmployeeId = Database.GetInt(r, "EmployeeId"),
                EmployeeNo = Database.GetStringOrNull(r, "EmployeeNo"),
                EmployeeName = Database.GetStringOrNull(r, "EmployeeName"),
                DeptCode = Database.GetStringOrNull(r, "DeptCode"),
                DeptName = Database.GetStringOrNull(r, "DeptName"),
                WorkDays = Database.GetDecimal(r, "WorkDays"),
                OvertimeHours = Database.GetDecimal(r, "OvertimeHours"),
                TotalEarning = Database.GetDecimal(r, "TotalEarning"),
                TaxableEarning = Database.GetDecimal(r, "TaxableEarning"),
                InsuranceBase = Database.GetDecimal(r, "InsuranceBase"),
                HealthInsurance = Database.GetDecimal(r, "HealthInsurance"),
                PensionInsurance = Database.GetDecimal(r, "PensionInsurance"),
                EmploymentInsurance = Database.GetDecimal(r, "EmploymentInsurance"),
                IncomeTax = Database.GetDecimal(r, "IncomeTax"),
                ResidentTax = Database.GetDecimal(r, "ResidentTax"),
                TotalDeduction = Database.GetDecimal(r, "TotalDeduction"),
                NetPay = Database.GetDecimal(r, "NetPay"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
            }, ("@Id", payrollDetailId));

        if (d is null) return null;

        d.Lines = _db.Query(@"
SELECT l.PayrollLineId, l.PayrollDetailId, l.PayItemCode, i.PayItemName, i.ItemType, i.DisplayOrder, l.Amount
FROM dbo.t_payroll_line l
INNER JOIN dbo.m_pay_item i ON i.PayItemCode = l.PayItemCode
WHERE l.PayrollDetailId = @Id
ORDER BY i.DisplayOrder, l.PayItemCode;",
            r => new PayrollLine
            {
                PayrollLineId = Database.GetInt(r, "PayrollLineId"),
                PayrollDetailId = Database.GetInt(r, "PayrollDetailId"),
                PayItemCode = Database.GetString(r, "PayItemCode"),
                PayItemName = Database.GetStringOrNull(r, "PayItemName"),
                ItemType = Database.GetStringOrNull(r, "ItemType"),
                DisplayOrder = Database.GetInt(r, "DisplayOrder"),
                Amount = Database.GetDecimal(r, "Amount"),
            }, ("@Id", payrollDetailId));

        return d;
    }

    /*================================================================
     * 給与計算
     *==============================================================*/

    /// <summary>年月を指定して給与計算を作る。同じ年月は 1 件しか作れない。</summary>
    public int Create(User actor, string periodYm, DateTime payDate, string? title = null)
    {
        RequirePermission(actor);

        if (periodYm.Length != 6 || !int.TryParse(periodYm, out _))
            throw new BusinessException("対象年月は yyyyMM の形式で指定してください。");

        return _db.InTransaction((con, tx) =>
        {
            var dup = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_payroll WHERE PeriodYm = @Ym;", ("@Ym", periodYm)));

            if (dup > 0)
                throw new BusinessException($"{periodYm[..4]}年{int.Parse(periodYm[4..])}月分は既に作成されています。");

            var name = title;
            if (string.IsNullOrWhiteSpace(name))
                name = $"{periodYm[..4]}年{int.Parse(periodYm[4..])}月分 給与";

            var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_payroll (PeriodYm, PayDate, Title, Status, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.PayrollId
VALUES (@Ym, @Date, @Title, @Status, @User, @User);",
                ("@Ym", periodYm), ("@Date", payDate.Date), ("@Title", name),
                ("@Status", Codes.PayrollDraft), ("@User", actor.UserId));

            var payrollId = Convert.ToInt32(id);
            AuditService.Log(con, tx, actor, "PAYROLL_CREATED", "PAYROLL", payrollId.ToString(), name);
            return payrollId;
        });
    }

    /// <summary>勤務日数・時間外時間・その他控除を保存する。金額は再計算で反映する。</summary>
    public void SaveInput(User actor, int payrollId, int employeeId,
        decimal workDays, decimal overtimeHours, decimal otherDeduction, string? remarks)
    {
        RequirePermission(actor);

        if (workDays < 0 || overtimeHours < 0 || otherDeduction < 0)
            throw new BusinessException("勤務日数・時間外時間・その他控除にマイナスは指定できません。");

        _db.InTransaction((con, tx) =>
        {
            RequireDraft(con, tx, payrollId);

            var detailId = Database.Scalar(con, tx, @"
SELECT PayrollDetailId FROM dbo.t_payroll_detail
WHERE PayrollId = @P AND EmployeeId = @E;", ("@P", payrollId), ("@E", employeeId));

            if (detailId is null)
                throw new BusinessException("この社員は給与計算の対象に含まれていません。先に計算を実行してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_payroll_detail
SET WorkDays = @Days, OvertimeHours = @Hours, Remarks = @Remarks
WHERE PayrollDetailId = @Id;",
                ("@Id", detailId), ("@Days", workDays), ("@Hours", overtimeHours),
                ("@Remarks", string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()));

            Database.Execute(con, tx,
                "DELETE FROM dbo.t_payroll_line WHERE PayrollDetailId = @Id AND PayItemCode = @Code;",
                ("@Id", detailId), ("@Code", "OTHERDED"));

            if (otherDeduction > 0)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_payroll_line (PayrollDetailId, PayItemCode, Amount)
VALUES (@Id, @Code, @Amount);",
                    ("@Id", detailId), ("@Code", "OTHERDED"), ("@Amount", otherDeduction));
            }
        });
    }

    /// <summary>
    /// 給与を計算する。在籍している社員を対象にし、
    /// 画面で入力済みの勤務日数・時間外時間・その他控除は引き継ぐ。
    /// </summary>
    public Payroll Calculate(User actor, int payrollId)
    {
        RequirePermission(actor);

        var rates = LoadRates();
        var grades = ListGrades();
        var items = _employees.ListPayItems().ToDictionary(i => i.PayItemCode, StringComparer.OrdinalIgnoreCase);
        var employees = _employees.ListPayrollTargets();

        _db.InTransaction((con, tx) =>
        {
            var payroll = RequireDraft(con, tx, payrollId);

            // 画面で入力した値を残しておく
            var inputs = Database.Query(con, tx, @"
SELECT d.EmployeeId, d.WorkDays, d.OvertimeHours, d.Remarks,
       ISNULL((SELECT SUM(Amount) FROM dbo.t_payroll_line l
               WHERE l.PayrollDetailId = d.PayrollDetailId AND l.PayItemCode = N'OTHERDED'), 0) AS OtherDed
FROM dbo.t_payroll_detail d WHERE d.PayrollId = @Id;",
                r => new
                {
                    EmployeeId = r.GetInt32(0),
                    WorkDays = r.GetDecimal(1),
                    Hours = r.GetDecimal(2),
                    Remarks = r.IsDBNull(3) ? null : r.GetString(3),
                    OtherDed = r.GetDecimal(4),
                }, ("@Id", payrollId))
                .ToDictionary(x => x.EmployeeId);

            Database.Execute(con, tx, "DELETE FROM dbo.t_payroll_detail WHERE PayrollId = @Id;",
                ("@Id", payrollId));

            decimal totalEarning = 0m, totalDeduction = 0m, totalNet = 0m;

            foreach (var e in employees)
            {
                inputs.TryGetValue(e.EmployeeId, out var input);

                var result = Compute(e, rates, grades, items, payroll.PayDate,
                    input?.Hours ?? 0m, input?.OtherDed ?? 0m);

                var detailId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_payroll_detail
 (PayrollId, EmployeeId, WorkDays, OvertimeHours, TotalEarning, TaxableEarning, InsuranceBase,
  HealthInsurance, PensionInsurance, EmploymentInsurance, IncomeTax, ResidentTax,
  TotalDeduction, NetPay, Remarks)
OUTPUT INSERTED.PayrollDetailId
VALUES (@P, @E, @Days, @Hours, @Earn, @Taxable, @Base,
        @Health, @Pension, @EmpIns, @Tax, @ResTax, @Ded, @Net, @Remarks);",
                    ("@P", payrollId), ("@E", e.EmployeeId),
                    ("@Days", input?.WorkDays ?? 0m), ("@Hours", input?.Hours ?? 0m),
                    ("@Earn", result.TotalEarning), ("@Taxable", result.TaxableEarning),
                    ("@Base", result.InsuranceBase), ("@Health", result.HealthInsurance),
                    ("@Pension", result.PensionInsurance), ("@EmpIns", result.EmploymentInsurance),
                    ("@Tax", result.IncomeTax), ("@ResTax", result.ResidentTax),
                    ("@Ded", result.TotalDeduction), ("@Net", result.NetPay),
                    ("@Remarks", input?.Remarks)));

                foreach (var line in result.Lines.Where(l => l.Amount != 0m))
                {
                    Database.Execute(con, tx, @"
INSERT INTO dbo.t_payroll_line (PayrollDetailId, PayItemCode, Amount)
VALUES (@Id, @Code, @Amount);",
                        ("@Id", detailId), ("@Code", line.PayItemCode), ("@Amount", line.Amount));
                }

                totalEarning += result.TotalEarning;
                totalDeduction += result.TotalDeduction;
                totalNet += result.NetPay;
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_payroll
SET TotalEarning = @Earn, TotalDeduction = @Ded, TotalNet = @Net, EmployeeCount = @Count,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PayrollId = @Id;",
                ("@Id", payrollId), ("@Earn", totalEarning), ("@Ded", totalDeduction),
                ("@Net", totalNet), ("@Count", employees.Count), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PAYROLL_CALCULATED", "PAYROLL", payrollId.ToString(),
                $"{employees.Count}名 支給計 {totalEarning:N0}円");
        });

        return Get(payrollId)!;
    }

    /// <summary>社員 1 人分の計算。データベースに触れないので、単体でも確かめられる。</summary>
    public static PayrollDetail Compute(Employee e, PayrollRates rates,
        IReadOnlyList<InsuranceGrade> grades, IReadOnlyDictionary<string, PayItem> items,
        DateTime payDate, decimal overtimeHours, decimal otherDeduction)
    {
        var d = new PayrollDetail { EmployeeId = e.EmployeeId, OvertimeHours = overtimeHours };

        void Add(string code, decimal amount)
        {
            if (amount == 0m) return;
            items.TryGetValue(code, out var item);
            d.Lines.Add(new PayrollLine
            {
                PayItemCode = code,
                PayItemName = item?.PayItemName ?? code,
                ItemType = item?.ItemType ?? Codes.PayEarning,
                DisplayOrder = item?.DisplayOrder ?? 100,
                Amount = amount,
            });
        }

        /*--- 支給 ---*/
        Add(Codes.ItemBasic, e.BasicSalary);
        Add(Codes.ItemPosition, e.PositionAllowance);

        foreach (var p in e.FixedPays.Where(p => p.IsValidOn(payDate)))
        {
            // 基本給・役職手当・通勤手当は社員マスタから求めるため、二重に足さない
            if (p.PayItemCode is Codes.ItemBasic or Codes.ItemPosition or Codes.ItemCommute) continue;
            Add(p.PayItemCode, p.Amount);
        }

        // 時間外手当。管理監督者には付けない
        if (!e.IsManagerPosition && overtimeHours > 0)
        {
            var otBase = d.Lines
                .Where(l => l.ItemType == Codes.PayEarning
                         && items.TryGetValue(l.PayItemCode, out var i) && i.IsOvertimeBase)
                .Sum(l => l.Amount);

            Add(Codes.ItemOvertime, PayrollCalculator.Overtime(otBase, overtimeHours, rates));
        }

        Add(Codes.ItemCommute, e.CommuteAllowance);

        d.TotalEarning = d.Lines.Where(l => l.ItemType == Codes.PayEarning).Sum(l => l.Amount);

        d.TaxableEarning = d.Lines
            .Where(l => l.ItemType == Codes.PayEarning
                     && (!items.TryGetValue(l.PayItemCode, out var i) || i.IsTaxable))
            .Sum(l => l.Amount);

        /*--- 社会保険 ---*/
        var insuranceMonthly = d.Lines
            .Where(l => l.ItemType == Codes.PayEarning
                     && (!items.TryGetValue(l.PayItemCode, out var i) || i.IsInsuranceBase))
            .Sum(l => l.Amount);

        d.InsuranceBase = PayrollCalculator.StandardAmount(grades, insuranceMonthly);

        if (e.HealthInsured)
            d.HealthInsurance = PayrollCalculator.HealthInsurance(d.InsuranceBase, rates, e.AgeAt(payDate));

        if (e.PensionInsured)
        {
            var pensionBase = PayrollCalculator.PensionStandardAmount(grades, insuranceMonthly);
            d.PensionInsurance = PayrollCalculator.PensionInsurance(pensionBase, rates);
        }

        if (e.EmploymentInsured)
            d.EmploymentInsurance = PayrollCalculator.EmploymentInsurance(d.TotalEarning, rates);

        /*--- 税 ---*/
        d.IncomeTax = PayrollCalculator.MonthlyIncomeTax(
            d.TaxableEarning, d.SocialInsurance, e.DependentTotal, rates);

        d.ResidentTax = e.ResidentTax;

        Add(Codes.ItemHealth, d.HealthInsurance);
        Add(Codes.ItemPension, d.PensionInsurance);
        Add(Codes.ItemEmpIns, d.EmploymentInsurance);
        Add(Codes.ItemIncomeTax, d.IncomeTax);
        Add(Codes.ItemResTax, d.ResidentTax);
        Add("OTHERDED", otherDeduction);

        d.TotalDeduction = d.Lines.Where(l => l.ItemType == Codes.PayDeduction).Sum(l => l.Amount);
        d.NetPay = d.TotalEarning - d.TotalDeduction;
        return d;
    }

    /*================================================================
     * 確定・仕訳
     *==============================================================*/

    /// <summary>
    /// 給与を確定し、給与仕訳を起票する。
    ///
    ///   借 給料手当 / 役員報酬   総支給額
    ///   借 法定福利費            会社負担の社会保険料
    ///   貸 預り金                本人負担の社会保険料 + 源泉所得税 + 住民税 + 会社負担分
    ///   貸 未払金                差引支給額
    /// </summary>
    public int Fix(User actor, int payrollId, bool postJournal = true)
    {
        RequirePermission(actor);

        var master = new MasterService(_db, _audit);
        var salaryAcc = master.GetConfig(Codes.CfgAccSalary, "6120");
        var officerAcc = master.GetConfig(Codes.CfgAccOfficerSalary, "6110");
        var welfareAcc = master.GetConfig(Codes.CfgAccLegalWelfare, "6130");
        var depositAcc = master.GetConfig(Codes.CfgAccDeposit, "2140");
        var payableAcc = master.GetConfig(Codes.CfgAccPayableOther, "2120");

        return _db.InTransaction((con, tx) =>
        {
            var payroll = RequireDraft(con, tx, payrollId);

            var rows = Database.Query(con, tx, @"
SELECT e.EmploymentType, e.DeptCode, d.TotalEarning, d.HealthInsurance, d.PensionInsurance,
       d.EmploymentInsurance, d.IncomeTax, d.ResidentTax, d.TotalDeduction, d.NetPay
FROM dbo.t_payroll_detail d
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
WHERE d.PayrollId = @Id;",
                r => new
                {
                    Type = r.GetString(0),
                    Dept = r.GetString(1),
                    Earning = r.GetDecimal(2),
                    Health = r.GetDecimal(3),
                    Pension = r.GetDecimal(4),
                    EmpIns = r.GetDecimal(5),
                    Tax = r.GetDecimal(6),
                    ResTax = r.GetDecimal(7),
                    Deduction = r.GetDecimal(8),
                    Net = r.GetDecimal(9),
                }, ("@Id", payrollId));

            if (rows.Count == 0)
                throw new BusinessException("計算されていません。先に計算を実行してください。");

            var officerPay = rows.Where(x => x.Type == Codes.EmpOfficer).Sum(x => x.Earning);
            var staffPay = rows.Where(x => x.Type != Codes.EmpOfficer).Sum(x => x.Earning);

            // 健康保険・厚生年金は労使折半なので、会社負担は本人負担と同額とみなす
            var companyShare = rows.Sum(x => x.Health + x.Pension);
            // C# 版の不具合を修正: 健保・厚年・雇用・所得税・住民税だけを預り金にしていたため、
            // その他控除 (OTHERDED) があると「差引支給額 = 総支給額 − 控除合計」との差だけ貸借が合わず、確定できなかった。
            // 控除合計 (その他控除を含む) をすべて預り金に計上する。
            var withheld = rows.Sum(x => x.Deduction);
            var net = rows.Sum(x => x.Net);

            var journal = new Journal
            {
                JournalDate = payroll.PayDate,
                JournalType = Codes.JnlNormal,
                Description = $"{payroll.Title} 給与計上",
                Status = Codes.JnlDraft,
            };

            var no = 1;
            if (staffPay > 0)
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = salaryAcc,
                    DeptCode = Codes.DeptCommon, Amount = staffPay, Description = "給与",
                });

            if (officerPay > 0)
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = officerAcc,
                    DeptCode = Codes.DeptCommon, Amount = officerPay, Description = "役員報酬",
                });

            if (companyShare > 0)
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = welfareAcc,
                    DeptCode = Codes.DeptCommon, Amount = companyShare, Description = "社会保険料 会社負担分",
                });

            if (withheld + companyShare > 0)
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Credit, AccountCode = depositAcc,
                    DeptCode = Codes.DeptCommon, Amount = withheld + companyShare,
                    Description = "社会保険料・源泉所得税・住民税の預り",
                });

            if (net > 0)
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no, DrCr = Codes.Credit, AccountCode = payableAcc,
                    DeptCode = Codes.DeptCommon, Amount = net, Description = "差引支給額",
                });

            journal.Recalculate();

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            Database.Execute(con, tx, @"
UPDATE dbo.t_payroll
SET Status = @Status, JournalId = @JournalId, FixedAt = SYSDATETIME(), FixedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PayrollId = @Id;",
                ("@Id", payrollId), ("@Status", Codes.PayrollFixed),
                ("@JournalId", journalId), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PAYROLL_FIXED", "PAYROLL", payrollId.ToString(),
                $"{payroll.Title} 差引支給額 {net:N0}円");

            return journalId;
        });
    }

    /// <summary>計算中の給与を削除する。確定済みは消せない。</summary>
    public void Delete(User actor, int payrollId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var p = RequireDraft(con, tx, payrollId);

            Database.Execute(con, tx, "DELETE FROM dbo.t_payroll WHERE PayrollId = @Id;", ("@Id", payrollId));
            AuditService.Log(con, tx, actor, "PAYROLL_DELETED", "PAYROLL", payrollId.ToString(), p.Title);
        });
    }

    /*================================================================
     * 源泉徴収票
     *==============================================================*/

    /// <summary>
    /// 指定した年に確定した給与を集計し、社員ごとの源泉徴収票を作る。
    /// 既にある年の分は作り直す (確定済みのものは残す)。
    /// </summary>
    public int CreateWithholdingSlips(User actor, int year)
    {
        RequirePermission(actor);

        var rates = LoadRates();

        return _db.InTransaction((con, tx) =>
        {
            var sums = Database.Query(con, tx, @"
SELECT d.EmployeeId, e.DependentCount, e.HasSpouse,
       SUM(d.TaxableEarning) AS Payment,
       SUM(d.HealthInsurance + d.PensionInsurance + d.EmploymentInsurance) AS Social,
       SUM(d.IncomeTax) AS Tax
FROM dbo.t_payroll_detail d
INNER JOIN dbo.t_payroll p ON p.PayrollId = d.PayrollId
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
WHERE LEFT(p.PeriodYm, 4) = @Year AND p.Status = @Fixed
GROUP BY d.EmployeeId, e.DependentCount, e.HasSpouse;",
                r => new
                {
                    EmployeeId = r.GetInt32(0),
                    Dependents = r.GetInt32(1),
                    Spouse = r.GetBoolean(2),
                    Payment = r.GetDecimal(3),
                    Social = r.GetDecimal(4),
                    Tax = r.GetDecimal(5),
                }, ("@Year", year.ToString()), ("@Fixed", Codes.PayrollFixed));

            if (sums.Count == 0)
                throw new BusinessException($"{year}年に確定した給与がありません。");

            Database.Execute(con, tx,
                "DELETE FROM dbo.t_withholding_slip WHERE TargetYear = @Y AND Status = @Draft;",
                ("@Y", year), ("@Draft", Codes.SlipDraft));

            var created = 0;
            foreach (var s in sums)
            {
                var exists = Convert.ToInt32(Database.Scalar(con, tx,
                    "SELECT COUNT(*) FROM dbo.t_withholding_slip WHERE TargetYear = @Y AND EmployeeId = @E;",
                    ("@Y", year), ("@E", s.EmployeeId)));

                if (exists > 0) continue;   // 確定済みは作り直さない

                var dependents = s.Dependents + (s.Spouse ? 1 : 0);
                var empDeduction = PayrollCalculator.EmploymentIncomeDeduction(s.Payment);
                var afterDeduction = Math.Max(0m, s.Payment - empDeduction);
                var deductionTotal = s.Social + rates.BasicDeduction + dependents * rates.DependentDeduction;

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_withholding_slip
 (TargetYear, EmployeeId, PaymentAmount, EmploymentDeduction, IncomeAfterDeduction,
  SocialInsurance, DeductionTotal, WithholdingTax, DependentCount, HasSpouse, Status, CreatedByUserId)
VALUES (@Y, @E, @Payment, @EmpDed, @After, @Social, @DedTotal, @Tax, @Dep, @Spouse, @Status, @User);",
                    ("@Y", year), ("@E", s.EmployeeId), ("@Payment", s.Payment),
                    ("@EmpDed", empDeduction), ("@After", afterDeduction),
                    ("@Social", s.Social), ("@DedTotal", deductionTotal), ("@Tax", s.Tax),
                    ("@Dep", s.Dependents), ("@Spouse", s.Spouse),
                    ("@Status", Codes.SlipDraft), ("@User", actor.UserId));

                created++;
            }

            AuditService.Log(con, tx, actor, "WITHHOLDING_CREATED", "WITHHOLDING",
                year.ToString(), $"{created}名分を作成");

            return created;
        });
    }

    public List<WithholdingSlip> ListSlips(int year) => _db.Query(@"
SELECT s.SlipId, s.TargetYear, s.EmployeeId, e.EmployeeNo,
       e.LastName + N' ' + e.FirstName AS EmployeeName,
       ISNULL(e.LastNameKana, N'') + N' ' + ISNULL(e.FirstNameKana, N'') AS EmployeeKana,
       e.Address, p.PositionName,
       s.PaymentAmount, s.EmploymentDeduction, s.IncomeAfterDeduction, s.SocialInsurance,
       s.DeductionTotal, s.WithholdingTax, s.DependentCount, s.HasSpouse, s.Status, s.Remarks, s.CreatedAt
FROM dbo.t_withholding_slip s
INNER JOIN dbo.m_employee e ON e.EmployeeId = s.EmployeeId
LEFT JOIN dbo.m_position p ON p.PositionCode = e.PositionCode
WHERE s.TargetYear = @Year
ORDER BY e.EmployeeNo;",
        r => new WithholdingSlip
        {
            SlipId = Database.GetInt(r, "SlipId"),
            TargetYear = Database.GetInt(r, "TargetYear"),
            EmployeeId = Database.GetInt(r, "EmployeeId"),
            EmployeeNo = Database.GetStringOrNull(r, "EmployeeNo"),
            EmployeeName = Database.GetStringOrNull(r, "EmployeeName"),
            EmployeeKana = Database.GetStringOrNull(r, "EmployeeKana"),
            Address = Database.GetStringOrNull(r, "Address"),
            PositionName = Database.GetStringOrNull(r, "PositionName"),
            PaymentAmount = Database.GetDecimal(r, "PaymentAmount"),
            EmploymentDeduction = Database.GetDecimal(r, "EmploymentDeduction"),
            IncomeAfterDeduction = Database.GetDecimal(r, "IncomeAfterDeduction"),
            SocialInsurance = Database.GetDecimal(r, "SocialInsurance"),
            DeductionTotal = Database.GetDecimal(r, "DeductionTotal"),
            WithholdingTax = Database.GetDecimal(r, "WithholdingTax"),
            DependentCount = Database.GetInt(r, "DependentCount"),
            HasSpouse = Database.GetBool(r, "HasSpouse"),
            Status = Database.GetString(r, "Status"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
        }, ("@Year", year));

    /// <summary>源泉徴収票を確定する。以後は作り直しの対象から外れる。</summary>
    public void FixSlip(User actor, int slipId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx,
                "UPDATE dbo.t_withholding_slip SET Status = @Status WHERE SlipId = @Id;",
                ("@Id", slipId), ("@Status", Codes.SlipFixed));

            AuditService.Log(con, tx, actor, "WITHHOLDING_FIXED", "WITHHOLDING", slipId.ToString(), "");
        });
    }

    /*================================================================
     * 共通
     *==============================================================*/

    private static Payroll RequireDraft(SqlConnection con, SqlTransaction tx, int payrollId)
    {
        var p = Database.QueryFirst(con, tx, @"
SELECT PayrollId, PeriodYm, PayDate, Title, Status
FROM dbo.t_payroll WITH (UPDLOCK) WHERE PayrollId = @Id;",
            r => new Payroll
            {
                PayrollId = r.GetInt32(0),
                PeriodYm = r.GetString(1),
                PayDate = r.GetDateTime(2),
                Title = r.GetString(3),
                Status = r.GetString(4),
            }, ("@Id", payrollId))
            ?? throw new BusinessException("対象の給与計算が見つかりません。");

        if (p.IsFixed)
            throw new BusinessException("確定済みの給与は変更できません。");

        return p;
    }

    /// <summary>給与は経理・役員・システム管理者だけが扱える。</summary>
    public static void RequirePermission(User actor)
    {
        if (actor.RoleCode is Codes.RoleAccounting or Codes.RoleExecutive or Codes.RoleAdmin) return;

        throw new BusinessException("給与の計算・確定は経理・役員・システム管理者だけが行えます。");
    }

    public static bool CanEdit(User actor) =>
        actor.RoleCode is Codes.RoleAccounting or Codes.RoleExecutive or Codes.RoleAdmin;
}
