using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class EmployeeModelTests
{
    private static Employee Employee(DateTime? birth = null, DateTime? hire = null) => new()
    {
        EmployeeNo = "E0001", LastName = "山田", FirstName = "一郎",
        LastNameKana = "ヤマダ", FirstNameKana = "イチロウ",
        BirthDate = birth, HireDate = hire ?? new DateTime(2016, 4, 1),
    };

    [Fact]
    public void 氏名と表示名を組み立てる()
    {
        var e = Employee();

        Assert.Equal("山田 一郎", e.FullName);
        Assert.Equal("ヤマダ イチロウ", e.FullNameKana);
        Assert.Equal("E0001 山田 一郎", e.DisplayName);
    }

    [Fact]
    public void フリガナが無ければ空にする()
    {
        var e = Employee();
        e.LastNameKana = null;
        e.FirstNameKana = null;

        Assert.Equal("", e.FullNameKana);
    }

    [Fact]
    public void 誕生日の前後で年齢が変わる()
    {
        var e = Employee(birth: new DateTime(1986, 6, 15));

        Assert.Equal(39, e.AgeAt(new DateTime(2026, 6, 14)));   // 誕生日の前日
        Assert.Equal(40, e.AgeAt(new DateTime(2026, 6, 15)));   // 誕生日
    }

    [Fact]
    public void 生年月日が無ければ年齢は求めない()
    {
        Assert.Null(Employee().AgeAt(DateTime.Today));
    }

    [Fact]
    public void 勤続年数は退職日で止まる()
    {
        var e = Employee(hire: new DateTime(2016, 4, 1));
        Assert.Equal(10, e.ServiceYearsAt(new DateTime(2026, 4, 1)));

        e.RetireDate = new DateTime(2020, 3, 31);
        Assert.Equal(3, e.ServiceYearsAt(new DateTime(2026, 4, 1)));
    }

    [Fact]
    public void 扶養親族の数は配偶者を含める()
    {
        var e = Employee();
        e.DependentCount = 2;
        e.HasSpouse = true;

        Assert.Equal(3, e.DependentTotal);
    }

    [Fact]
    public void 在籍している社員だけを給与計算の対象にする()
    {
        var e = Employee();

        e.Status = Codes.EmpActive;
        Assert.True(e.IsPayrollTarget);

        e.Status = Codes.EmpLeave;
        Assert.False(e.IsPayrollTarget);

        e.Status = Codes.EmpRetired;
        Assert.False(e.IsPayrollTarget);
    }

    [Fact]
    public void 雇用区分と在籍状況の表示名を返す()
    {
        Assert.Equal("正社員", Codes.EmploymentTypeName(Codes.EmpRegular));
        Assert.Equal("パート・アルバイト", Codes.EmploymentTypeName(Codes.EmpPart));
        Assert.Equal("休職", Codes.EmployeeStatusName(Codes.EmpLeave));
        Assert.Equal("女性", Codes.GenderName(Codes.GenderFemale));
        Assert.Equal("", Codes.GenderName(null));
        Assert.Equal("昇格", Codes.HrEventName(Codes.HrPromote));
    }

    [Fact]
    public void 異動の内容を1行にまとめる()
    {
        var h = new EmployeeHistory
        {
            DeptName = "工事部", PositionName = "部長", BasicSalary = 520000m,
        };

        Assert.Equal("工事部 / 部長 / 基本給 520,000 円", h.ChangeText);
    }

    [Fact]
    public void 内容が無ければ空にする()
    {
        Assert.Equal("", new EmployeeHistory().ChangeText);
    }
}

public class PayrollCalculatorTests
{
    /// <summary>健康保険の等級表 (端の等級と、真ん中の等級をいくつか)。</summary>
    private static List<InsuranceGrade> Grades() => new()
    {
        new() { GradeNo = 1, PensionGradeNo = null, StandardAmount = 58000m, LowerAmount = 0m, UpperAmount = 63000m },
        new() { GradeNo = 4, PensionGradeNo = 1, StandardAmount = 88000m, LowerAmount = 83000m, UpperAmount = 93000m },
        new() { GradeNo = 22, PensionGradeNo = 19, StandardAmount = 300000m, LowerAmount = 290000m, UpperAmount = 310000m },
        new() { GradeNo = 28, PensionGradeNo = 25, StandardAmount = 440000m, LowerAmount = 425000m, UpperAmount = 455000m },
        new() { GradeNo = 35, PensionGradeNo = 32, StandardAmount = 650000m, LowerAmount = 635000m, UpperAmount = 665000m },
        new() { GradeNo = 50, PensionGradeNo = null, StandardAmount = 1390000m, LowerAmount = 1355000m, UpperAmount = null },
    };

    private static PayrollRates Rates() => new();

    [Fact]
    public void 報酬月額が当たる等級の標準報酬を返す()
    {
        Assert.Equal(440000m, PayrollCalculator.StandardAmount(Grades(), 438032m));
        Assert.Equal(300000m, PayrollCalculator.StandardAmount(Grades(), 290000m));   // 下限は含む
    }

    [Fact]
    public void 上限をこえたら最上位の等級を使う()
    {
        Assert.Equal(1390000m, PayrollCalculator.StandardAmount(Grades(), 2000000m));
    }

    [Fact]
    public void 等級表が無ければ報酬月額をそのまま使う()
    {
        Assert.Equal(300000m, PayrollCalculator.StandardAmount(new List<InsuranceGrade>(), 300000m));
    }

    [Fact]
    public void 厚生年金は上限の等級で頭打ちになる()
    {
        // 健康保険は 1,390,000 円まで上がるが、厚生年金は 650,000 円で止まる
        Assert.Equal(1390000m, PayrollCalculator.StandardAmount(Grades(), 1400000m));
        Assert.Equal(650000m, PayrollCalculator.PensionStandardAmount(Grades(), 1400000m));
    }

    [Fact]
    public void 厚生年金は下限の等級より下がらない()
    {
        Assert.Equal(88000m, PayrollCalculator.PensionStandardAmount(Grades(), 50000m));
    }

    [Fact]
    public void 健康保険料は労使折半で1円未満を切り捨てる()
    {
        // 440,000 × 9.98% ÷ 2 = 21,956
        Assert.Equal(21956m, PayrollCalculator.HealthInsurance(440000m, Rates(), age: 39));
    }

    [Fact]
    public void 介護保険の対象年齢になると健康保険料に上乗せする()
    {
        // 500,000 × (9.98% + 1.59%) ÷ 2 = 28,925
        Assert.Equal(28925m, PayrollCalculator.HealthInsurance(500000m, Rates(), age: 40));
        Assert.Equal(24950m, PayrollCalculator.HealthInsurance(500000m, Rates(), age: 39));
    }

    [Fact]
    public void 生年月日が分からなければ介護保険は上乗せしない()
    {
        Assert.Equal(24950m, PayrollCalculator.HealthInsurance(500000m, Rates(), age: null));
    }

    [Fact]
    public void 厚生年金保険料は労使折半で求める()
    {
        // 440,000 × 18.3% ÷ 2 = 40,260
        Assert.Equal(40260m, PayrollCalculator.PensionInsurance(440000m, Rates()));
    }

    [Fact]
    public void 雇用保険料は標準報酬ではなく総支給額にかかる()
    {
        // 438,032 × 0.55% = 2,409.176 → 2,409
        Assert.Equal(2409m, PayrollCalculator.EmploymentInsurance(438032m, Rates()));
    }

    [Fact]
    public void 時間外手当は割増賃金の基礎から時間単価を出す()
    {
        // (330,000 + 15,000 + 20,000) ÷ 160 × 1.25 × 20 = 57,031.25 → 切り上げ 57,032
        Assert.Equal(57032m, PayrollCalculator.Overtime(365000m, 20m, Rates()));
    }

    [Fact]
    public void 時間外が0なら手当も0にする()
    {
        Assert.Equal(0m, PayrollCalculator.Overtime(365000m, 0m, Rates()));
    }

    [Theory]
    [InlineData(1_000_000, 550_000)]      // 最低保障の 55 万円
    [InlineData(1_700_000, 580_000)]      // 40% − 10 万円
    [InlineData(3_000_000, 980_000)]      // 30% + 8 万円
    [InlineData(5_000_000, 1_440_000)]    // 20% + 44 万円
    [InlineData(8_000_000, 1_900_000)]    // 10% + 110 万円
    [InlineData(10_000_000, 1_950_000)]   // 上限
    public void 給与所得控除は収入の段階で決まる(int payment, int expected)
    {
        Assert.Equal(expected, PayrollCalculator.EmploymentIncomeDeduction(payment));
    }

    [Fact]
    public void 収入が控除額より少なければ収入までしか控除しない()
    {
        Assert.Equal(300_000m, PayrollCalculator.EmploymentIncomeDeduction(300_000m));
        Assert.Equal(0m, PayrollCalculator.EmploymentIncomeDeduction(0m));
    }

    [Theory]
    [InlineData(1_000_000, 50_000)]          // 5%
    [InlineData(3_000_000, 202_500)]         // 10% − 97,500
    [InlineData(5_000_000, 572_500)]         // 20% − 427,500
    [InlineData(8_000_000, 1_204_000)]       // 23% − 636,000
    public void 所得税は速算表で求める(int income, int expected)
    {
        Assert.Equal(expected, PayrollCalculator.AnnualIncomeTax(income));
    }

    [Fact]
    public void 課税所得が0以下なら税額も0にする()
    {
        Assert.Equal(0m, PayrollCalculator.AnnualIncomeTax(0m));
        Assert.Equal(0m, PayrollCalculator.AnnualIncomeTax(-100_000m));
    }

    [Fact]
    public void 課税される所得金額は1000円未満を切り捨てる()
    {
        var rates = Rates();

        // 年収 500 万円 / 社会保険料 70 万円 / 扶養 0 人
        // 5,000,000 − (1,440,000 + 700,000 + 480,000) = 2,380,000
        Assert.Equal(2_380_000m, PayrollCalculator.TaxableIncome(5_000_000m, 700_000m, 0, rates));

        // 扶養 2 人なら 380,000 × 2 が減る
        Assert.Equal(1_620_000m, PayrollCalculator.TaxableIncome(5_000_000m, 700_000m, 2, rates));
    }

    [Fact]
    public void 控除が収入を超えたら課税所得は0にする()
    {
        Assert.Equal(0m, PayrollCalculator.TaxableIncome(1_000_000m, 150_000m, 3, Rates()));
    }

    [Fact]
    public void 月の源泉所得税は年税額の12分の1で10円未満を切り捨てる()
    {
        var rates = Rates();

        // 課税支給 400,000 / 社会保険料 60,000 の 12 か月分で年税額を求める
        var annual = PayrollCalculator.TaxableIncome(400_000m * 12, 60_000m * 12, 0, rates);
        var expected = Math.Floor(PayrollCalculator.WithReconstructionTax(
            PayrollCalculator.AnnualIncomeTax(annual)) / 12m / 10m) * 10m;

        Assert.Equal(expected, PayrollCalculator.MonthlyIncomeTax(400_000m, 60_000m, 0, rates));
        Assert.Equal(0m, PayrollCalculator.MonthlyIncomeTax(400_000m, 60_000m, 0, rates) % 10m);
    }

    [Fact]
    public void 扶養が増えると源泉所得税は減る()
    {
        var rates = Rates();
        var none = PayrollCalculator.MonthlyIncomeTax(400_000m, 60_000m, 0, rates);
        var three = PayrollCalculator.MonthlyIncomeTax(400_000m, 60_000m, 3, rates);

        Assert.True(three < none);
    }

    [Fact]
    public void 年間の源泉徴収税額は100円未満を切り捨てる()
    {
        var tax = PayrollCalculator.AnnualWithholdingTax(5_000_000m, 700_000m, 0, Rates());

        Assert.True(tax > 0m);
        Assert.Equal(0m, tax % 100m);
    }

    [Fact]
    public void 復興特別所得税は2点1パーセント上乗せする()
    {
        Assert.Equal(102_100m, PayrollCalculator.WithReconstructionTax(100_000m));
    }
}

public class PayrollComputeTests
{
    private static Dictionary<string, PayItem> Items() => new PayItem[]
    {
        new() { PayItemCode = Codes.ItemBasic, PayItemName = "基本給", ItemType = Codes.PayEarning, DisplayOrder = 10 },
        new() { PayItemCode = Codes.ItemPosition, PayItemName = "役職手当", ItemType = Codes.PayEarning, DisplayOrder = 20 },
        new() { PayItemCode = "QUALIFY", PayItemName = "資格手当", ItemType = Codes.PayEarning, DisplayOrder = 30 },
        new() { PayItemCode = "FAMILY", PayItemName = "家族手当", ItemType = Codes.PayEarning, IsOvertimeBase = false, DisplayOrder = 40 },
        new() { PayItemCode = Codes.ItemOvertime, PayItemName = "時間外手当", ItemType = Codes.PayEarning, IsOvertimeBase = false, DisplayOrder = 50 },
        new() { PayItemCode = Codes.ItemCommute, PayItemName = "通勤手当", ItemType = Codes.PayEarning, IsTaxable = false, IsOvertimeBase = false, DisplayOrder = 60 },
        new() { PayItemCode = Codes.ItemHealth, PayItemName = "健康保険料", ItemType = Codes.PayDeduction, DisplayOrder = 110 },
        new() { PayItemCode = Codes.ItemPension, PayItemName = "厚生年金保険料", ItemType = Codes.PayDeduction, DisplayOrder = 120 },
        new() { PayItemCode = Codes.ItemEmpIns, PayItemName = "雇用保険料", ItemType = Codes.PayDeduction, DisplayOrder = 130 },
        new() { PayItemCode = Codes.ItemIncomeTax, PayItemName = "源泉所得税", ItemType = Codes.PayDeduction, DisplayOrder = 140 },
        new() { PayItemCode = Codes.ItemResTax, PayItemName = "住民税", ItemType = Codes.PayDeduction, DisplayOrder = 150 },
        new() { PayItemCode = "OTHERDED", PayItemName = "その他控除", ItemType = Codes.PayDeduction, DisplayOrder = 190 },
    }.ToDictionary(i => i.PayItemCode, StringComparer.OrdinalIgnoreCase);

    private static List<InsuranceGrade> Grades() => new()
    {
        new() { GradeNo = 22, PensionGradeNo = 19, StandardAmount = 300000m, LowerAmount = 290000m, UpperAmount = 310000m },
        new() { GradeNo = 28, PensionGradeNo = 25, StandardAmount = 440000m, LowerAmount = 425000m, UpperAmount = 455000m },
        new() { GradeNo = 35, PensionGradeNo = 32, StandardAmount = 650000m, LowerAmount = 635000m, UpperAmount = null },
    };

    private static Employee Employee() => new()
    {
        EmployeeId = 4, EmployeeNo = "E0004", LastName = "田中", FirstName = "二郎",
        BirthDate = new DateTime(1988, 11, 5),
        BasicSalary = 330000m, PositionAllowance = 15000m, CommuteAllowance = 16000m,
        DependentCount = 1, HasSpouse = true, ResidentTax = 18000m,
        FixedPays = { new EmployeePay { PayItemCode = "QUALIFY", Amount = 20000m } },
    };

    private static readonly DateTime PayDate = new(2026, 9, 25);

    [Fact]
    public void 支給と控除を積み上げて差引支給額を出す()
    {
        var d = PayrollService.Compute(Employee(), new PayrollRates(), Grades(), Items(),
            PayDate, overtimeHours: 20m, otherDeduction: 0m);

        // 330,000 + 15,000 + 20,000 + 57,032 (時間外) + 16,000 (通勤) = 438,032
        Assert.Equal(438032m, d.TotalEarning);
        Assert.Equal(422032m, d.TaxableEarning);            // 通勤手当は課税しない
        Assert.Equal(16000m, d.NonTaxableEarning);
        Assert.Equal(440000m, d.InsuranceBase);
        Assert.Equal(21956m, d.HealthInsurance);
        Assert.Equal(40260m, d.PensionInsurance);
        Assert.Equal(2409m, d.EmploymentInsurance);
        Assert.Equal(18000m, d.ResidentTax);
        Assert.Equal(d.TotalEarning - d.TotalDeduction, d.NetPay);
    }

    [Fact]
    public void 支給合計は支給の明細の合計と一致する()
    {
        var d = PayrollService.Compute(Employee(), new PayrollRates(), Grades(), Items(),
            PayDate, 20m, 0m);

        Assert.Equal(d.TotalEarning, d.Earnings.Sum(l => l.Amount));
        Assert.Equal(d.TotalDeduction, d.Deductions.Sum(l => l.Amount));
    }

    [Fact]
    public void 通勤手当は社会保険の算定基礎には入れる()
    {
        var e = Employee();
        e.CommuteAllowance = 0m;

        var withCommute = PayrollService.Compute(Employee(), new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);
        var without = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);

        // 365,000 (通勤なし) と 381,000 (通勤あり) で、どちらも同じ等級に入る
        Assert.Equal(withCommute.InsuranceBase, without.InsuranceBase);
        Assert.Equal(16000m, withCommute.TotalEarning - without.TotalEarning);
        Assert.Equal(0m, withCommute.TaxableEarning - without.TaxableEarning);
    }

    [Fact]
    public void 通勤手当と家族手当は割増賃金の基礎から外す()
    {
        var e = Employee();
        e.FixedPays.Add(new EmployeePay { PayItemCode = "FAMILY", Amount = 20000m });

        var d = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 20m, 0m);

        // 家族手当を足しても時間外手当は変わらない
        Assert.Equal(57032m, d.Earnings.First(l => l.PayItemCode == Codes.ItemOvertime).Amount);
    }

    [Fact]
    public void 管理監督者には時間外手当を付けない()
    {
        var e = Employee();
        e.IsManagerPosition = true;

        var d = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 20m, 0m);

        Assert.DoesNotContain(d.Lines, l => l.PayItemCode == Codes.ItemOvertime);
    }

    [Fact]
    public void 加入していない保険の保険料は0にする()
    {
        var e = Employee();
        e.HealthInsured = false;
        e.PensionInsured = false;
        e.EmploymentInsured = false;

        var d = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);

        Assert.Equal(0m, d.HealthInsurance);
        Assert.Equal(0m, d.PensionInsurance);
        Assert.Equal(0m, d.EmploymentInsurance);
        Assert.Equal(0m, d.SocialInsurance);
    }

    [Fact]
    public void 基本給と役職手当は固定手当から二重に足さない()
    {
        var e = Employee();
        e.FixedPays.Add(new EmployeePay { PayItemCode = Codes.ItemBasic, Amount = 999999m });
        e.FixedPays.Add(new EmployeePay { PayItemCode = Codes.ItemCommute, Amount = 999999m });

        var d = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);

        Assert.Equal(330000m, d.Earnings.First(l => l.PayItemCode == Codes.ItemBasic).Amount);
        Assert.Equal(16000m, d.Earnings.First(l => l.PayItemCode == Codes.ItemCommute).Amount);
    }

    [Fact]
    public void 期間の外の固定手当は支給しない()
    {
        var e = Employee();
        e.FixedPays.Clear();
        e.FixedPays.Add(new EmployeePay
        {
            PayItemCode = "QUALIFY", Amount = 20000m,
            ValidFrom = new DateTime(2026, 10, 1),
        });

        var d = PayrollService.Compute(e, new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);

        Assert.DoesNotContain(d.Lines, l => l.PayItemCode == "QUALIFY");
    }

    [Fact]
    public void その他控除を差引支給額に反映する()
    {
        var withOther = PayrollService.Compute(Employee(), new PayrollRates(), Grades(), Items(), PayDate, 0m, 5000m);
        var without = PayrollService.Compute(Employee(), new PayrollRates(), Grades(), Items(), PayDate, 0m, 0m);

        Assert.Equal(5000m, withOther.TotalDeduction - without.TotalDeduction);
        Assert.Equal(-5000m, withOther.NetPay - without.NetPay);
    }
}

public class PayrollModelTests
{
    [Fact]
    public void 対象年月を読める形にする()
    {
        var p = new Payroll { PeriodYm = "202609" };

        Assert.Equal("2026年9月分", p.PeriodText);
        Assert.Equal(new DateTime(2026, 9, 1), p.PeriodStart);
    }

    [Fact]
    public void 確定した給与は編集できない()
    {
        Assert.True(new Payroll { Status = Codes.PayrollDraft }.IsEditable);
        Assert.False(new Payroll { Status = Codes.PayrollFixed }.IsEditable);
        Assert.Equal("確定", Codes.PayrollStatusName(Codes.PayrollFixed));
    }

    [Fact]
    public void 社会保険料の合計を求める()
    {
        var d = new PayrollDetail
        {
            HealthInsurance = 21956m, PensionInsurance = 40260m, EmploymentInsurance = 2409m,
        };

        Assert.Equal(64625m, d.SocialInsurance);
    }

    [Fact]
    public void 源泉徴収票の課税所得はマイナスにしない()
    {
        var s = new WithholdingSlip { IncomeAfterDeduction = 1_000_000m, DeductionTotal = 1_500_000m };

        Assert.Equal(0m, s.TaxableIncome);
    }

    [Fact]
    public void 標準報酬月額の範囲は下限を含み上限を含まない()
    {
        var g = new InsuranceGrade { StandardAmount = 440000m, LowerAmount = 425000m, UpperAmount = 455000m };

        Assert.True(g.Matches(425000m));
        Assert.True(g.Matches(454999m));
        Assert.False(g.Matches(455000m));
        Assert.False(g.Matches(424999m));
    }

    [Fact]
    public void 上限のない等級は上がいくらでも当たる()
    {
        var g = new InsuranceGrade { StandardAmount = 1390000m, LowerAmount = 1355000m, UpperAmount = null };

        Assert.True(g.Matches(9_999_999m));
        Assert.False(g.HasPension);
    }
}

public class AssignmentModelTests
{
    private static Assignment Assignment(DateTime start, DateTime end, int rate = 100) => new()
    {
        TargetType = Codes.AsgProject, TargetId = 1, EmployeeId = 1,
        StartDate = start, EndDate = end, AllocationRate = rate, Status = Codes.AsgConfirmed,
    };

    [Fact]
    public void 手配の日数は両端を含める()
    {
        Assert.Equal(1, Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 1)).Days);
        Assert.Equal(30, Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 30)).Days);
    }

    [Fact]
    public void 稼働率を加味した延べ日数を求める()
    {
        Assert.Equal(5m, Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 10), 50).ManDays);
    }

    [Fact]
    public void 期間が重なるかを判定する()
    {
        var a = Assignment(new DateTime(2026, 9, 10), new DateTime(2026, 9, 20));

        Assert.True(a.Overlaps(new DateTime(2026, 9, 20), new DateTime(2026, 9, 30)));   // 端が接する
        Assert.True(a.Overlaps(new DateTime(2026, 9, 1), new DateTime(2026, 9, 10)));
        Assert.False(a.Overlaps(new DateTime(2026, 9, 21), new DateTime(2026, 9, 30)));
        Assert.False(a.Overlaps(new DateTime(2026, 9, 1), new DateTime(2026, 9, 9)));
    }

    [Fact]
    public void 上限をこえた手配だけを重複とみなす()
    {
        var a = Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), 50);

        a.OverlapRate = 100;
        Assert.False(a.IsOverBooked(100));

        a.OverlapRate = 150;
        Assert.True(a.IsOverBooked(100));
    }

    [Fact]
    public void 取消した手配は重複に数えない()
    {
        var a = Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 30));
        a.Status = Codes.AsgCanceled;
        a.OverlapRate = 200;

        Assert.False(a.IsOverBooked(100));
        Assert.False(a.IsActive);
    }

    [Fact]
    public void 完了した手配は編集できない()
    {
        var a = Assignment(new DateTime(2026, 9, 1), new DateTime(2026, 9, 30));

        a.Status = Codes.AsgPlanned;
        Assert.True(a.IsEditable);

        a.Status = Codes.AsgDone;
        Assert.False(a.IsEditable);
    }

    [Fact]
    public void 対象と状態の表示名を返す()
    {
        Assert.Equal("工事", Codes.AssignTargetName(Codes.AsgProject));
        Assert.Equal("製造ロット", Codes.AssignTargetName(Codes.AsgLot));
        Assert.Equal("作業依頼", Codes.AssignTargetName(Codes.AsgTask));
        Assert.Equal("予定", Codes.AssignStatusName(Codes.AsgPlanned));
    }

    [Fact]
    public void 手配のない社員は空きとして扱う()
    {
        Assert.True(new AssignmentWorkload().IsFree);
        Assert.False(new AssignmentWorkload { Count = 1 }.IsFree);
    }
}
