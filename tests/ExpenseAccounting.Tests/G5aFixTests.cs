using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 商品・販売見積・在庫で直した不具合の確認 (複製 DB でだけ動かす。本番には書き込まない)。
/// </summary>
public class G5aFixTests
{
    private static (Database Db, AuditService Audit, MasterService Master, User Keiri) Services()
    {
        var db = new Database(TestDatabases.ConnectionString);
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        return (db, audit, master, master.ListUsers(false).First(u => u.LoginId == "keiri"));
    }

    [SkippableFact]
    public void 製造や在庫で使われた商品の削除は業務のメッセージで止める()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (db, audit, master, keiri) = Services();
        var product = new ProductService(db, audit, master);
        var inventory = new InventoryService(db, audit);

        var p = product.CreateNew();
        p.ProductCode = "G5A-DEL";
        p.ProductName = "削除できない商品";
        product.Save(keiri, p, isNew: true);
        inventory.Receive(keiri, "G5A-DEL", Codes.StockMaterial, 1m, 100m, DateTime.Today, "MANUAL", null, null);

        // 直す前は外部キーの SQL エラー (547) がそのまま出ていた
        var ex = Assert.Throws<BusinessException>(() => product.Delete(keiri, "G5A-DEL"));
        Assert.Equal("この商品は製造ロット・在庫・計画などの記録で使われているため削除できません。使わない場合は「無効」にしてください。",
            ex.Message);
        Assert.NotNull(product.Get("G5A-DEL"));
    }

    [SkippableFact]
    public void 在庫の行が無い商品も棚卸で数量を入れられる()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (db, audit, _, keiri) = Services();
        var inventory = new InventoryService(db, audit);
        db.Execute("DELETE FROM dbo.t_inventory_move WHERE ProductCode = N'A1020' AND StockState = N'MATERIAL';");
        db.Execute("DELETE FROM dbo.t_inventory WHERE ProductCode = N'A1020' AND StockState = N'MATERIAL';");
        Assert.Null(inventory.GetStock("A1020", Codes.StockMaterial));

        // 直す前は履歴だけが残り、在庫の行ができなかった
        inventory.Adjust(keiri, "A1020", Codes.StockMaterial, 3m, DateTime.Today, "初回棚卸");

        var s = inventory.GetStock("A1020", Codes.StockMaterial);
        Assert.NotNull(s);
        Assert.Equal(3m, s!.Quantity);
        Assert.Single(inventory.ListMoves(new ManufacturingFilter { ProductCode = "A1020", StockState = Codes.StockMaterial }));
    }

    [SkippableFact]
    public void 期限切れで絞り込むと有効期限を過ぎた見積が出る()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (db, audit, master, keiri) = Services();
        var product = new ProductService(db, audit, master);
        var svc = new SalesQuotationService(db, audit, master, product);

        var q = svc.CreateNew(keiri);
        q.PartnerCode = "P0040";
        q.Title = "G5a 期限切れの見積";
        q.QuoteDate = DateTime.Today.AddDays(-40);
        q.ExpiryDate = DateTime.Today.AddDays(-10);
        q.Lines.Add(svc.BuildLine("A3010", 1m, q.DeptCode));
        var id = svc.Save(keiri, q);

        // 直す前は EXPIRED を書き込む処理が無いため、常に 0 件だった
        var rows = svc.Search(new SalesFilter
        {
            From = DateTime.Today.AddYears(-1), To = DateTime.Today, Status = Codes.SqExpired,
        });
        Assert.Contains(rows, r => r.SalesQuotationId == id);
        Assert.All(rows, r => Assert.True(r.IsExpired || r.Status == Codes.SqExpired));
    }
}
