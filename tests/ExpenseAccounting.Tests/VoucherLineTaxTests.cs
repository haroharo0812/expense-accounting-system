using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 振替伝票の明細の消費税額 (JournalService.FillLineTax / PrepareVoucherTax)。
/// 不具合の修正: 振替伝票は明細の消費税額を 0 で保存していたため、伝票単位で計算すると
/// 税額全体が「調整額」になっていた。正しくは明細単位の税額を入れ、調整額は端数の差だけになる。
/// 税区分マスタを読むため DB を使う。書き込みは複製 DB (KIKAN_CS_TESTDB) のときだけ。
/// </summary>
public class VoucherLineTaxTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(TestDatabases.ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static JournalService Service() => new(Db.Value!, new AuditService(Db.Value!));

    private static JournalLine Line(char drCr, string account, decimal amount, string? tax = null, decimal taxAmount = 0m)
        => new() { DrCr = drCr, AccountCode = account, Amount = amount, TaxCode = tax, TaxAmount = taxAmount };

    /// <summary>1,005 + 1,005 + 990 (10%) / 現金 3,000 : 明細単位 100 + 100 + 99 = 299、伝票単位 300。</summary>
    private static Journal Sample() => new()
    {
        JournalDate = new DateTime(2026, 9, 14),
        Description = "振替伝票の税額",
        Lines =
        {
            Line(Codes.Debit, "6210", 1005m, "T10"),
            Line(Codes.Credit, "1110", 3000m),
            Line(Codes.Debit, "6210", 1005m, "T10"),
            Line(Codes.Debit, "6210", 990m, "T10"),
        },
    };

    [SkippableFact]
    public void 明細の消費税額を金額と税率から入れる()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        var j = Sample();

        Service().FillLineTax(j, null);

        Assert.Equal(new[] { 100m, 0m, 100m, 99m }, j.Lines.Select(l => l.TaxAmount));
    }

    [SkippableFact]
    public void 開いたときと同じ明細は元の税額を使う()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        // 経費精算から起票した仕訳などは、控除対象税が 金額 × 税率 と一致しないことがある
        var loaded = new List<JournalLine> { Line(Codes.Debit, "6210", 1005m, "T10", 91m) };
        var j = Sample();

        Service().FillLineTax(j, loaded);

        Assert.Equal(91m, j.Lines[0].TaxAmount);    // 同じ明細 → 元の税額
        Assert.Equal(100m, j.Lines[2].TaxAmount);   // 同じ明細は 1 回だけ使う → 計算
    }

    [SkippableFact]
    public void 伝票単位の調整額は端数の差だけになる()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        var j = Sample();
        j.TaxCalcMode = TaxCodes.CalcVoucher;

        Service().PrepareVoucherTax(j, null, TaxCodes.CalcLine);

        Assert.Equal(TaxCodes.CalcVoucher, j.TaxCalcMode);
        Assert.Equal(1m, j.TaxAdjustment);                // 修正前は 300 (税額全体)
        Assert.Equal(300m, j.TotalTax);
        Assert.Equal(new[] { 101m, 0m, 100m, 99m }, j.Lines.Select(l => l.TaxAmount));
    }

    [SkippableFact]
    public void 伝票単位から明細単位に戻すと寄せた調整額を外す()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        // 伝票単位で保存された明細 (先頭に 1 円寄せてある)
        var loaded = new List<JournalLine>
        {
            Line(Codes.Debit, "6210", 1005m, "T10", 101m), Line(Codes.Credit, "1110", 3000m),
            Line(Codes.Debit, "6210", 1005m, "T10", 100m), Line(Codes.Debit, "6210", 990m, "T10", 99m),
        };
        var j = Sample();
        j.TaxCalcMode = TaxCodes.CalcLine;
        j.TaxAdjustment = 1m;

        Service().PrepareVoucherTax(j, loaded, TaxCodes.CalcVoucher);

        Assert.Equal(TaxCodes.CalcLine, j.TaxCalcMode);
        Assert.Equal(0m, j.TaxAdjustment);
        Assert.Equal(299m, j.TotalTax);
    }

    [SkippableFact]
    public void 明細単位のまま開いて保存しても税額は変わらない()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        var loaded = new List<JournalLine> { Line(Codes.Debit, "6210", 1005m, "T10", 91m) };
        var j = new Journal { Lines = { Line(Codes.Debit, "6210", 1005m, "T10"), Line(Codes.Credit, "1110", 1005m) } };

        Service().PrepareVoucherTax(j, loaded, TaxCodes.CalcLine);

        Assert.Equal(91m, j.Lines[0].TaxAmount);
        Assert.Equal(TaxCodes.CalcLine, j.TaxCalcMode);
    }

    [SkippableFact]
    public void 伝票単位で保存した仕訳を読み戻すと税額と調整額が残る()
    {
        Skip.IfNot(Db.Value is not null, "SQL Server に接続できないためスキップします。");
        Skip.If(TestDatabases.CopyName is null, "書き込むため、複製 DB (KIKAN_CS_TESTDB) のときだけ動かします。");

        var svc = Service();
        var actor = new MasterService(Db.Value!, new AuditService(Db.Value!)).ListUsers(false).First(u => u.LoginId == "keiri");
        var j = Sample();
        j.TaxCalcMode = TaxCodes.CalcVoucher;
        svc.PrepareVoucherTax(j, null, TaxCodes.CalcLine);
        var id = svc.Create(actor, j);

        var got = svc.Get(id)!;
        Assert.Equal(TaxCodes.CalcVoucher, got.TaxCalcMode);
        Assert.Equal(1m, got.TaxAdjustment);
        Assert.Equal(300m, got.Lines.Sum(l => l.TaxAmount));
    }
}
