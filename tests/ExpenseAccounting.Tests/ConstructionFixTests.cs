using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 工事 (G6) で直した不具合の確認。データベースに書き込むので、複製 DB (KIKAN_CS_TESTDB) のときだけ動く。
/// </summary>
public class ConstructionFixTests
{
    private static (Database Db, AuditService Audit, MasterService Master, User Admin) Services()
    {
        Skip.If(TestDatabases.CopyName is null, "本番 DB には書き込まない。KIKAN_CS_TESTDB を指定すること。");
        var db = new Database(TestDatabases.ConnectionString);
        Skip.IfNot(db.TestConnection() is null, "SQL Server に接続できないためスキップします。");
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        return (db, audit, master, master.ListUsers(false).First(u => u.LoginId == "admin"));
    }

    [SkippableFact]
    public void 取り消した月に同じ基準で配賦し直せる()
    {
        var (db, audit, master, admin) = Services();
        var allocation = new AllocationService(db, audit, master);

        var a = allocation.Calculate("ALLOC_EQUAL", "202609");
        Skip.If(a.SourceAmount <= 0 || a.Lines.Count == 0, "配賦元の発生額が無いためスキップします。");

        // 既に計上済みなら一度取り消してから始める
        foreach (var h in allocation.ListHistory("202609").Where(h => h.RuleCode == "ALLOC_EQUAL" && h.IsPosted))
            allocation.Cancel(admin, h.AllocationId, "テストの準備");

        var first = allocation.Execute(admin, allocation.Calculate("ALLOC_EQUAL", "202609"), new DateTime(2026, 9, 30), true);
        allocation.Cancel(admin, first, "テスト");

        // 以前は UQ_t_allocation (RuleCode, PeriodYm) の一意制約違反で失敗していた
        var redo = allocation.Calculate("ALLOC_EQUAL", "202609");
        var second = allocation.Execute(admin, redo, new DateTime(2026, 9, 30), true);

        var history = allocation.ListHistory("202609").Where(h => h.RuleCode == "ALLOC_EQUAL").ToList();
        Assert.Single(history);
        Assert.Equal(second, history[0].AllocationId);
        Assert.True(history[0].IsPosted);
        Assert.NotNull(history[0].JournalId);

        var lines = allocation.ListLines(second);
        Assert.Equal(redo.Lines.Count, lines.Count);
        Assert.Equal(redo.SourceAmount, lines.Sum(l => l.Amount));

        // 再実行も二重にはできない
        Assert.Throws<BusinessException>(() =>
            allocation.Execute(admin, allocation.Calculate("ALLOC_EQUAL", "202609"), new DateTime(2026, 9, 30), true));
    }

    [SkippableFact]
    public void 積算の明細は複合単価コードと単価コードを保存する()
    {
        var (db, audit, master, admin) = Services();
        var estimates = new EstimateService(db, audit, master);

        var c = estimates.ListComposites(withLines: true).First();
        var price = estimates.ListUnitPrices().First();
        var e = new Estimate { Title = "G6 コード保存テスト", DeptCode = admin.DeptCode, TaxCode = "T10" };
        e.Lines.Add(estimates.ExpandComposite(c, 2m));
        e.Lines.Add(new EstimateLine
        {
            ItemLevel = 3, ItemName = price.PriceName, PriceCode = price.PriceCode,
            CostType = price.CostType, Quantity = 1m, UnitPrice = price.Price,
        });

        var id = estimates.Save(admin, e);
        var saved = estimates.Get(id)!;
        Assert.Equal(c.CompositeCode, saved.Lines[0].CompositeCode);
        Assert.Equal(price.PriceCode, saved.Lines[1].PriceCode);
    }
}
