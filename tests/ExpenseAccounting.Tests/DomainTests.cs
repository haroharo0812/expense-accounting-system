using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void 作成したハッシュは同じパスワードで検証できる()
    {
        var (hash, salt) = PasswordHasher.Create("Pass#2026");

        Assert.Equal(PasswordHasher.KeySize, hash.Length);
        Assert.Equal(PasswordHasher.SaltSize, salt.Length);
        Assert.True(PasswordHasher.Verify("Pass#2026", hash, salt));
    }

    [Fact]
    public void 誤ったパスワードは検証に失敗する()
    {
        var (hash, salt) = PasswordHasher.Create("Pass#2026");

        Assert.False(PasswordHasher.Verify("pass#2026", hash, salt));
        Assert.False(PasswordHasher.Verify("", hash, salt));
        Assert.False(PasswordHasher.Verify("Pass#2027", hash, salt));
    }

    [Fact]
    public void ソルトが異なればハッシュも異なる()
    {
        var a = PasswordHasher.Create("Pass#2026");
        var b = PasswordHasher.Create("Pass#2026");

        Assert.NotEqual(a.Salt, b.Salt);
        Assert.NotEqual(a.Hash, b.Hash);
    }

    [Theory]
    [InlineData("Pass#2026", null)]
    [InlineData("Abcd1234", null)]
    [InlineData("short1A", "パスワードは8文字以上にしてください。")]
    [InlineData("", "パスワードを入力してください。")]
    [InlineData("alllowercase", "英大文字・英小文字・数字・記号のうち3種類以上を含めてください。")]
    [InlineData("12345678", "英大文字・英小文字・数字・記号のうち3種類以上を含めてください。")]
    public void パスワード強度を判定する(string password, string? expected)
    {
        Assert.Equal(expected, PasswordHasher.ValidateStrength(password));
    }
}

public class InvoiceNumberTests
{
    [Theory]
    [InlineData("T1234567890123", true)]
    [InlineData("t1234567890123", true)]
    [InlineData("T123456789012", false)]     // 12桁
    [InlineData("T12345678901234", false)]   // 14桁
    [InlineData("1234567890123", false)]     // T なし
    [InlineData("TABCDEFGHIJKLM", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void 適格請求書発行事業者の登録番号を検証する(string? value, bool expected)
    {
        Assert.Equal(expected, ExpenseService.IsValidInvoiceRegNo(value));
    }
}

public class JournalModelTests
{
    [Fact]
    public void 明細から貸借合計を再計算できる()
    {
        var j = new Journal
        {
            Lines =
            {
                new JournalLine { DrCr = Codes.Debit, AccountCode = "6210", Amount = 8475m },
                new JournalLine { DrCr = Codes.Debit, AccountCode = "1210", Amount = 845m },
                new JournalLine { DrCr = Codes.Credit, AccountCode = "2120", Amount = 9320m },
            },
        };

        j.Recalculate();

        Assert.Equal(9320m, j.TotalDebit);
        Assert.Equal(9320m, j.TotalCredit);
        Assert.True(j.IsBalanced);
    }

    [Fact]
    public void 貸借が一致しない仕訳を検出できる()
    {
        var j = new Journal
        {
            Lines =
            {
                new JournalLine { DrCr = Codes.Debit, AccountCode = "6210", Amount = 1000m },
                new JournalLine { DrCr = Codes.Credit, AccountCode = "2120", Amount = 900m },
            },
        };

        j.Recalculate();
        Assert.False(j.IsBalanced);
    }

    [Fact]
    public void 未転記の仕訳のみ編集できる()
    {
        Assert.True(new Journal { Status = Codes.JnlDraft }.IsEditable);
        Assert.False(new Journal { Status = Codes.JnlPosted }.IsEditable);
        Assert.False(new Journal { Status = Codes.JnlReversed }.IsEditable);
    }
}

public class ExpenseModelTests
{
    [Fact]
    public void 下書きと差戻しのみ編集できる()
    {
        Assert.True(new ExpenseRequest { Status = Codes.ReqDraft }.IsEditable);
        Assert.True(new ExpenseRequest { Status = Codes.ReqReturned }.IsEditable);
        Assert.False(new ExpenseRequest { Status = Codes.ReqPending }.IsEditable);
        Assert.False(new ExpenseRequest { Status = Codes.ReqApproved }.IsEditable);
        Assert.False(new ExpenseRequest { Status = Codes.ReqPaid }.IsEditable);
    }

    [Fact]
    public void 却下と取下げと支払済はワークフロー終了とみなす()
    {
        Assert.True(new ExpenseRequest { Status = Codes.ReqRejected }.IsClosed);
        Assert.True(new ExpenseRequest { Status = Codes.ReqCanceled }.IsClosed);
        Assert.True(new ExpenseRequest { Status = Codes.ReqPaid }.IsClosed);
        Assert.False(new ExpenseRequest { Status = Codes.ReqPending }.IsClosed);
    }

    [Theory]
    [InlineData(95180, 120000, -24820)]   // 仮払が余る → 返金
    [InlineData(150000, 120000, 30000)]   // 仮払を超える → 追加支給
    [InlineData(120000, 120000, 0)]
    public void 仮払精算の差額を求める(decimal total, decimal advance, decimal expected)
    {
        var req = new ExpenseRequest { TotalAmount = total, AdvanceAmount = advance };
        Assert.Equal(expected, req.AdvanceDifference);
    }

    [Fact]
    public void 費用計上額は税抜額と控除対象外消費税の合計になる()
    {
        var line = new ExpenseLine { NetAmount = 8000m, NonDeductibleTax = 160m };
        Assert.Equal(8160m, line.ExpenseChargeAmount);
    }
}

public class TrialBalanceRowTests
{
    [Fact]
    public void 借方残の科目は残高借方に表示される()
    {
        var row = new TrialBalanceRow
        {
            NormalBalance = Codes.Debit,
            OpeningDebit = 500_000m,
            PeriodDebit = 100_000m,
            PeriodCredit = 300_000m,
        };

        Assert.Equal(600_000m, row.TotalDebit);
        Assert.Equal(300_000m, row.TotalCredit);
        Assert.Equal(300_000m, row.BalanceDebit);
        Assert.Equal(0m, row.BalanceCredit);
        Assert.Equal(300_000m, row.NaturalBalance);
    }

    [Fact]
    public void 貸方残の科目は残高貸方に表示される()
    {
        var row = new TrialBalanceRow
        {
            NormalBalance = Codes.Credit,
            OpeningCredit = 1_800_000m,
            PeriodDebit = 9_320m,
            PeriodCredit = 9_320m,
        };

        Assert.Equal(0m, row.BalanceDebit);
        Assert.Equal(1_800_000m, row.BalanceCredit);
        Assert.Equal(1_800_000m, row.NaturalBalance);
    }

    [Fact]
    public void 動きのない科目を判別できる()
    {
        Assert.False(new TrialBalanceRow().HasActivity);
        Assert.True(new TrialBalanceRow { PeriodDebit = 1m }.HasActivity);
        Assert.True(new TrialBalanceRow { OpeningCredit = 1m }.HasActivity);
    }
}

public class PayableModelTests
{
    [Fact]
    public void 未払残額を求める()
    {
        var p = new Payable { Amount = 100_000m, PaidAmount = 30_000m };
        Assert.Equal(70_000m, p.RemainingAmount);
    }

    [Fact]
    public void 支払期日を過ぎた未払を検出する()
    {
        var overdue = new Payable { Status = Codes.PayableOpen, DueDate = DateTime.Today.AddDays(-1) };
        var future = new Payable { Status = Codes.PayableOpen, DueDate = DateTime.Today.AddDays(1) };
        var paid = new Payable { Status = Codes.PayablePaid, DueDate = DateTime.Today.AddDays(-30) };

        Assert.True(overdue.IsOverdue);
        Assert.False(future.IsOverdue);
        Assert.False(paid.IsOverdue);
    }

    [Fact]
    public void 振込先の登録有無を判定する()
    {
        var full = new Payable
        {
            BankCode = "0001", BranchCode = "001", BankAccountType = "1",
            BankAccountNo = "1234567", BankAccountKana = "ﾔﾏﾀﾞ ｲﾁﾛｳ",
        };
        Assert.True(full.HasBankAccount);

        var missing = new Payable { BankCode = "0001", BranchCode = "001" };
        Assert.False(missing.HasBankAccount);
    }
}

public class CodesTests
{
    [Theory]
    [InlineData(Codes.ReqDraft, "下書き")]
    [InlineData(Codes.ReqPending, "承認待ち")]
    [InlineData(Codes.ReqJournalized, "仕訳起票済")]
    [InlineData("UNKNOWN", "UNKNOWN")]
    public void ステータスの表示名を返す(string code, string expected)
    {
        Assert.Equal(expected, Codes.RequestStatusName(code));
    }

    [Fact]
    public void 経理権限の判定はロールに基づく()
    {
        Assert.True(new User { RoleCode = Codes.RoleAccounting }.IsAccountingStaff);
        Assert.True(new User { RoleCode = Codes.RoleAdmin }.IsAccountingStaff);
        Assert.False(new User { RoleCode = Codes.RoleManager }.IsAccountingStaff);
        Assert.False(new User { RoleCode = Codes.RoleEmployee }.IsAccountingStaff);

        Assert.True(new User { RoleCode = Codes.RoleAdmin }.IsAdmin);
        Assert.False(new User { RoleCode = Codes.RoleAccounting }.IsAdmin);
    }
}
