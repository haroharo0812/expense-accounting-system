using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 給与の確定 (給与仕訳) の不具合修正の確認。
///
/// 以前はその他控除 (OTHERDED) があると、預り金にその他控除が入らず仕訳の貸借が合わないため、
/// 確定が「借方合計と貸方合計が一致していません」で止まっていた。
/// 書き込みを伴うため、複製 DB (環境変数 KIKAN_CS_TESTDB) のときだけ動かす。
/// </summary>
public class HrPayrollFixTests
{
    private static bool Available => TestDatabases.CopyName is not null;

    private static Database Db() => new(TestDatabases.ConnectionString);

    [SkippableFact]
    public void その他控除があっても給与を確定でき仕訳の貸借が一致する()
    {
        Skip.IfNot(Available, "複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");

        var db = Db();
        var audit = new AuditService(db);
        var employees = new EmployeeService(db, audit);
        var payroll = new PayrollService(db, audit, employees);
        var keiri = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "keiri");

        // 計算の対象になる社員を 1 人足す (主任・基本給 330,000・資格手当 20,000)
        var e = new Employee
        {
            EmployeeNo = "G7FIX" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            LastName = "確定", FirstName = "試験", DeptCode = "D200", PositionCode = "P60",
            BirthDate = new DateTime(1988, 11, 5), HireDate = new DateTime(2020, 4, 1),
            BasicSalary = 330000m, CommuteAllowance = 16000m, DependentCount = 1, HasSpouse = true,
            ResidentTax = 18000m,
            FixedPays = { new EmployeePay { PayItemCode = "QUALIFY", Amount = 20000m } },
        };
        var empId = employees.Save(keiri, e);

        // まだ作られていない年月を選ぶ。源泉徴収票の集計の確認 (DatabaseIntegrationTests) に影響しないよう、
        // 源泉徴収票のまだ無い 2027 年で、支給日が会計期間 (2026 年度) に入る月から探す
        var ym = Enumerable.Range(0, 60).Select(i => new DateTime(2027, 2, 1).AddMonths(i).ToString("yyyyMM"))
            .First(x => Convert.ToInt32(db.Scalar("SELECT COUNT(*) FROM dbo.t_payroll WHERE PeriodYm = @Ym;", ("@Ym", x))) == 0);
        var payDate = new DateTime(int.Parse(ym[..4]), int.Parse(ym[4..]), 1).AddMonths(1).AddDays(24);
        var payrollId = payroll.Create(keiri, ym, payDate);

        payroll.Calculate(keiri, payrollId);
        payroll.SaveInput(keiri, payrollId, empId, 20m, 20m, 5000m, "その他控除あり");
        var calc = payroll.Calculate(keiri, payrollId);

        var d = calc.Details.First(x => x.EmployeeId == empId);
        Assert.Contains(d.Lines, l => l.PayItemCode == "OTHERDED" && l.Amount == 5000m);
        Assert.Equal(d.TotalEarning - d.TotalDeduction, d.NetPay);

        // 以前はここで「借方合計と貸方合計が一致していません」になった
        var journalId = payroll.Fix(keiri, payrollId, postJournal: false);

        var fixedPayroll = payroll.Get(payrollId)!;
        Assert.True(fixedPayroll.IsFixed);

        var totals = db.QueryFirst("SELECT TotalDebit, TotalCredit FROM dbo.t_journal WHERE JournalId = @Id;",
            r => (Debit: r.GetDecimal(0), Credit: r.GetDecimal(1)), ("@Id", journalId));
        Assert.Equal(totals.Debit, totals.Credit);

        // 借方 = 総支給額 + 会社負担、預り金 = 控除合計 (その他控除を含む) + 会社負担、未払金 = 差引支給額
        var company = fixedPayroll.Details.Sum(x => x.HealthInsurance + x.PensionInsurance);
        Assert.Equal(fixedPayroll.TotalEarning + company, totals.Debit);

        decimal Sum(string description) => Convert.ToDecimal(db.Scalar(
            "SELECT ISNULL(SUM(Amount), 0) FROM dbo.t_journal_line WHERE JournalId = @Id AND DrCr = 'C' AND Description = @D;",
            ("@Id", journalId), ("@D", description)));

        Assert.Equal(fixedPayroll.TotalDeduction + company, Sum("社会保険料・源泉所得税・住民税の預り"));
        Assert.Equal(fixedPayroll.TotalNet, Sum("差引支給額"));
    }
}
