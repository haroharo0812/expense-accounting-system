using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 検収・発行・入金確定を「仕訳を転記せずに」行ったあと取り消すと、
/// 以前は伝票の JournalId が仕訳を参照したまま仕訳を消そうとして FK 違反で止まっていた。
/// 取消ができ、下書きの仕訳が消えることを確かめる。DB に書き込むため複製 DB (KIKAN_CS_TESTDB) でだけ動かす。
/// </summary>
public class G3CancelDraftJournalTests
{
    private static bool Available => TestDatabases.CopyName is not null;

    private static Database Db => new(TestDatabases.ConnectionString);

    private static (AuditService Audit, MasterService Master) Base()
    {
        var db = Db;
        var audit = new AuditService(db);
        return (audit, new MasterService(db, audit));
    }

    private static User Keiri()
    {
        var (_, master) = Base();
        return master.ListUsers(false).First(u => u.LoginId == "keiri");
    }

    private static bool JournalExists(int journalId) =>
        Db.Scalar("SELECT 1 FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", journalId)) is not null;

    [SkippableFact]
    public void 下書きの検収仕訳がある発注の検収を取り消せる()
    {
        Skip.IfNot(Available, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (audit, master) = Base();
        var service = new PurchaseOrderService(Db, audit, master, new QuotationService(Db, audit, master));
        var keiri = Keiri();

        var order = new PurchaseOrder
        {
            PartnerCode = "P0010", DeptCode = "D800", Title = "G3 検収取消 (下書き仕訳)", OrderDate = DateTime.Today,
        };
        order.Lines.Add(new PurchaseOrderLine
        {
            ItemName = "備品", Quantity = 1m, UnitPrice = 22_000m, AccountCode = "6250", TaxCode = "T10",
        });
        var id = service.Save(keiri, order);
        service.PlaceOrder(keiri, id);

        var journalId = service.Receive(keiri, id, DateTime.Today, null, postJournal: false);
        Assert.True(JournalExists(journalId));

        service.CancelReceipt(keiri, id, "数量違い");

        var back = service.Get(id)!;
        Assert.Equal(Codes.PoOrdered, back.Status);
        Assert.Null(back.JournalId);
        Assert.Null(back.PayableId);
        Assert.False(JournalExists(journalId));
    }

    [SkippableFact]
    public void 下書きの売上仕訳がある請求の発行を取り消せる()
    {
        Skip.IfNot(Available, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (audit, master) = Base();
        var service = new InvoiceService(Db, audit, master);
        var keiri = Keiri();

        var inv = new Invoice
        {
            PartnerCode = "P0030", DeptCode = "D200", Title = "G3 発行取消 (下書き仕訳)",
            InvoiceDate = DateTime.Today, DueDate = DateTime.Today.AddMonths(1),
        };
        inv.Lines.Add(new InvoiceLine
        {
            ItemName = "点検", Quantity = 1m, UnitPrice = 110_000m, AccountCode = "4120", TaxCode = "T10S",
        });
        var id = service.Save(keiri, inv);

        var journalId = service.Issue(keiri, id, postJournal: false);
        Assert.True(JournalExists(journalId));

        service.CancelIssue(keiri, id, "宛名誤り");

        var back = service.Get(id)!;
        Assert.Equal(Codes.InvDraft, back.Status);
        Assert.Null(back.JournalId);
        Assert.False(JournalExists(journalId));
    }

    [SkippableFact]
    public void 下書きの入金仕訳がある入金の確定を取り消せる()
    {
        Skip.IfNot(Available, "複製 DB (KIKAN_CS_TESTDB) でだけ動かします。");
        var (audit, master) = Base();
        var invoices = new InvoiceService(Db, audit, master);
        var service = new ReceiptService(Db, audit, master, invoices);
        var keiri = Keiri();

        // 消込あり (請求の入金状況も元に戻ること)
        var inv = new Invoice
        {
            PartnerCode = "P0010", DeptCode = "D100", Title = "G3 確定取消 (下書き仕訳)",
            InvoiceDate = DateTime.Today, DueDate = DateTime.Today.AddMonths(1),
        };
        inv.Lines.Add(new InvoiceLine
        {
            ItemName = "保守", Quantity = 1m, UnitPrice = 33_000m, AccountCode = "4120", TaxCode = "T10S",
        });
        var invId = invoices.Save(keiri, inv);
        invoices.Issue(keiri, invId, postJournal: true);

        var receipt = new Receipt
        {
            PartnerCode = "P0010", ReceiptDate = DateTime.Today, DepositAccountCode = "1120", Amount = 33_000m,
        };
        receipt.Details.Add(new ReceiptDetail { InvoiceId = invId, AppliedAmount = 33_000m });
        var id = service.Save(keiri, receipt);

        var journalId = service.Confirm(keiri, id, postJournal: false);
        Assert.Equal(Codes.InvPaid, invoices.Get(invId)!.Status);

        service.CancelConfirm(keiri, id, "取り直し");

        var back = service.Get(id)!;
        Assert.Equal(Codes.RcpDraft, back.Status);
        Assert.Null(back.JournalId);
        Assert.False(JournalExists(journalId));
        var invBack = invoices.Get(invId)!;
        Assert.Equal(Codes.InvIssued, invBack.Status);
        Assert.Equal(0m, invBack.ReceivedAmount);

        // 下書きに戻ったので削除できる
        service.Delete(keiri, id);
        Assert.Null(service.Get(id));
    }
}
