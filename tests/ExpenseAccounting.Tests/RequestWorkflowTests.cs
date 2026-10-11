using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 経費申請・汎用申請の保存と削除 (G1a で直した不具合の確認)。
/// 書き込むので、複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。
/// </summary>
public class RequestWorkflowTests
{
    private static Database Db() => new(TestDatabases.ConnectionString);

    private static (ExpenseService Expense, GeneralRequestService General, EvidenceService Evidence, MasterService Master) Services(string receiptFolder)
    {
        var db = Db();
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var settings = new AppSettings { ConnectionString = TestDatabases.ConnectionString, ReceiptFolder = receiptFolder };
        return (new ExpenseService(db, audit, master), new GeneralRequestService(db, audit), new EvidenceService(db, audit, settings), master);
    }

    private static User UserOf(MasterService master, string loginId)
        => master.ListUsers(false).First(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));

    private static ExpenseRequest NewExpense(User u, string title) => new()
    {
        ApplicantUserId = u.UserId,
        DeptCode = u.DeptCode,
        RequestDate = DateTime.Today,
        Title = title,
        Lines =
        {
            new ExpenseLine
            {
                ExpenseDate = DateTime.Today.AddDays(-3), CategoryCode = "E220", AccountCode = "6250", DeptCode = u.DeptCode,
                Description = "テスト用 消耗品", Amount = 2200m, TaxCode = "T10", HasReceipt = true,
                HasInvoiceReg = true, InvoiceRegNo = "T1234567890123",
            },
        },
    };

    private static GeneralRequest NewRingi(User u, string title) => new()
    {
        RequestTypeCode = "RINGI",
        ApplicantUserId = u.UserId,
        DeptCode = u.DeptCode,
        RequestDate = DateTime.Today,
        Title = title,
        Amount = 10_000m,
        Values = { [1] = "業務効率化のため", [2] = DateTime.Today.AddDays(10).ToString("yyyy/MM/dd") },
    };

    [SkippableFact]
    public void 経費申請は保存した画面のままもう一度保存できる()
    {
        Skip.If(TestDatabases.CopyName is null, "書き込むため複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");
        var (expense, _, _, master) = Services(Path.GetTempPath());
        var yamada = UserOf(master, "yamada");

        var req = NewExpense(yamada, "G1a 再保存");
        var id = expense.Save(yamada, req);
        req.Title = "1 回目";
        expense.Save(yamada, req);   // 修正前はここで「他の利用者がこの申請を更新しました」
        req.Title = "2 回目";
        expense.Save(yamada, req);

        Assert.Equal("2 回目", expense.Get(id)!.Title);
    }

    [SkippableFact]
    public void 汎用申請は保存した画面のままもう一度保存できる()
    {
        Skip.If(TestDatabases.CopyName is null, "書き込むため複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");
        var (_, general, _, master) = Services(Path.GetTempPath());
        var yamada = UserOf(master, "yamada");

        var req = NewRingi(yamada, "G1a 稟議 再保存");
        var id = general.Save(yamada, req);
        req.Title = "1 回目";
        general.Save(yamada, req);
        req.Title = "2 回目";
        general.Save(yamada, req);

        Assert.Equal("2 回目", general.Get(id)!.Title);
    }

    [SkippableFact]
    public void 他の利用者が更新した申請は保存できない()
    {
        Skip.If(TestDatabases.CopyName is null, "書き込むため複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");
        var (expense, _, _, master) = Services(Path.GetTempPath());
        var yamada = UserOf(master, "yamada");

        var id = expense.Save(yamada, NewExpense(yamada, "G1a 楽観排他"));
        var a = expense.Get(id)!;
        var b = expense.Get(id)!;
        a.Title = "先に保存";
        expense.Save(yamada, a);
        b.Title = "後から保存";
        var ex = Assert.Throws<BusinessException>(() => expense.Save(yamada, b));
        Assert.Equal("他の利用者がこの申請を更新しました。画面を再表示してからやり直してください。", ex.Message);
    }

    [SkippableFact]
    public void 下書きを削除すると証憑の登録も消える()
    {
        Skip.If(TestDatabases.CopyName is null, "書き込むため複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");
        var dir = Path.Combine(Path.GetTempPath(), "g1a_cs_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (expense, general, evidence, master) = Services(dir);
            var yamada = UserOf(master, "yamada");
            var file = Path.Combine(dir, "a.pdf");
            File.WriteAllText(file, "a");

            var id = expense.Save(yamada, NewExpense(yamada, "G1a 削除 証憑"));
            evidence.Register(yamada, EvidenceSource.ExpenseRequest, id, null, file, EvidenceStorage.Link);
            Assert.Equal(1, evidence.CountFor(EvidenceSource.ExpenseRequest, id));
            expense.Delete(yamada, id);
            Assert.Null(expense.Get(id));
            Assert.Equal(0, evidence.CountFor(EvidenceSource.ExpenseRequest, id));   // 修正前は 1 件残っていた
            Assert.True(File.Exists(file));   // ファイルの実体は消さない

            var gid = general.Save(yamada, NewRingi(yamada, "G1a 稟議 削除 証憑"));
            evidence.Register(yamada, EvidenceSource.GeneralRequest, gid, null, file, EvidenceStorage.Link);
            general.Delete(yamada, gid);
            Assert.Equal(0, evidence.CountFor(EvidenceSource.GeneralRequest, gid));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 残っても次のテストに影響しない */ }
        }
    }

    [SkippableFact]
    public void 少額の経費申請は部門長と経理の承認で承認済みになる()
    {
        Skip.If(TestDatabases.CopyName is null, "書き込むため複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。");
        var (expense, _, _, master) = Services(Path.GetTempPath());
        var yamada = UserOf(master, "yamada");

        var id = expense.Save(yamada, NewExpense(yamada, "G1a 承認"));
        expense.Submit(yamada, id);
        Assert.Equal(Codes.ReqPending, expense.Get(id)!.Status);
        expense.Approve(UserOf(master, "suzuki"), id, null);
        expense.Approve(UserOf(master, "keiri"), id, null);
        Assert.Equal(Codes.ReqApproved, expense.Get(id)!.Status);
    }
}
