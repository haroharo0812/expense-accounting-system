using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class PaymentTermsTests
{
    private static Partner WithTerms(int closing, int offset, int payDay) => new()
    {
        PartnerCode = "P0001",
        PartnerName = "テスト取引先",
        ClosingDay = closing,
        PaymentMonthOffset = offset,
        PaymentDay = payDay,
    };

    [Fact]
    public void 支払条件が未設定なら翌月末になる()
    {
        var p = new Partner { PartnerCode = "P0001" };
        Assert.False(p.HasPaymentTerms);
        Assert.Equal(new DateTime(2026, 10, 31), p.CalculateDueDate(new DateTime(2026, 9, 12)));
    }

    [Fact]
    public void 末日締め翌月末払いは翌月末になる()
    {
        var p = WithTerms(31, 1, 31);
        Assert.Equal(new DateTime(2026, 10, 31), p.CalculateDueDate(new DateTime(2026, 9, 12)));
        Assert.Equal(new DateTime(2026, 10, 31), p.CalculateDueDate(new DateTime(2026, 9, 30)));
    }

    [Fact]
    public void 末日締め翌々月25日払いは2ヶ月後の25日になる()
    {
        var p = WithTerms(31, 2, 25);
        Assert.Equal(new DateTime(2026, 11, 25), p.CalculateDueDate(new DateTime(2026, 9, 12)));
    }

    [Fact]
    public void 締日を過ぎた取引は翌月締めになる()
    {
        var p = WithTerms(20, 1, 20);

        // 20日までは当月締め → 翌月20日払い
        Assert.Equal(new DateTime(2026, 10, 20), p.CalculateDueDate(new DateTime(2026, 9, 20)));

        // 21日は翌月締め → 翌々月20日払い
        Assert.Equal(new DateTime(2026, 11, 20), p.CalculateDueDate(new DateTime(2026, 9, 21)));
    }

    [Fact]
    public void 支払日が月末を超える場合はその月の末日に丸める()
    {
        var p = WithTerms(31, 1, 31);
        Assert.Equal(new DateTime(2026, 2, 28), p.CalculateDueDate(new DateTime(2026, 1, 15)));
    }

    [Fact]
    public void 締日が月末より大きくても当月締めとして扱う()
    {
        var p = WithTerms(31, 1, 31);
        // 2月28日は2月の末日なので当月締め
        Assert.Equal(new DateTime(2026, 3, 31), p.CalculateDueDate(new DateTime(2026, 2, 28)));
    }

    [Fact]
    public void 支払条件の表示文言を組み立てる()
    {
        Assert.Equal("末日締 1ヶ月後末日払", WithTerms(31, 1, 31).PaymentTermsText);
        Assert.Equal("20日締 1ヶ月後20日払", WithTerms(20, 1, 20).PaymentTermsText);
        Assert.Equal("", new Partner().PaymentTermsText);
    }
}

public class QuotationModelTests
{
    [Fact]
    public void 下書きと入手済みのみ編集できる()
    {
        Assert.True(new Quotation { Status = Codes.QuoDraft }.IsEditable);
        Assert.True(new Quotation { Status = Codes.QuoReceived }.IsEditable);
        Assert.False(new Quotation { Status = Codes.QuoAdopted }.IsEditable);
        Assert.False(new Quotation { Status = Codes.QuoRejected }.IsEditable);
    }

    [Fact]
    public void 有効期限は当日までは期限内とする()
    {
        Assert.False(new Quotation { ValidUntil = DateTime.Today }.IsExpired);
        Assert.True(new Quotation { ValidUntil = DateTime.Today.AddDays(-1) }.IsExpired);
        Assert.False(new Quotation { ValidUntil = null }.IsExpired);
    }

    [Fact]
    public void 期限切れは表示文言でわかる()
    {
        var expired = new Quotation { ValidUntil = new DateTime(2020, 1, 31) };
        Assert.Contains("期限切れ", expired.ValidUntilText);

        var valid = new Quotation { ValidUntil = DateTime.Today.AddDays(10) };
        Assert.DoesNotContain("期限切れ", valid.ValidUntilText);

        Assert.Equal("", new Quotation().ValidUntilText);
    }

    [Fact]
    public void 数量は整数なら小数点を表示しない()
    {
        Assert.Equal("2個", new QuotationLine { Quantity = 2m, UnitName = "個" }.QuantityText);
        Assert.Equal("1.50式", new QuotationLine { Quantity = 1.5m, UnitName = "式" }.QuantityText);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("下書き", Codes.QuotationStatusName(Codes.QuoDraft));
        Assert.Equal("入手済", Codes.QuotationStatusName(Codes.QuoReceived));
        Assert.Equal("採用", Codes.QuotationStatusName(Codes.QuoAdopted));
        Assert.Equal("不採用", Codes.QuotationStatusName(Codes.QuoRejected));
    }
}

public class PurchaseOrderModelTests
{
    [Fact]
    public void 未発注のみ編集でき発注済みのみ検収できる()
    {
        Assert.True(new PurchaseOrder { Status = Codes.PoDraft }.IsEditable);
        Assert.False(new PurchaseOrder { Status = Codes.PoOrdered }.IsEditable);
        Assert.False(new PurchaseOrder { Status = Codes.PoReceived }.IsEditable);

        Assert.False(new PurchaseOrder { Status = Codes.PoDraft }.CanReceive);
        Assert.True(new PurchaseOrder { Status = Codes.PoOrdered }.CanReceive);
        Assert.False(new PurchaseOrder { Status = Codes.PoReceived }.CanReceive);
    }

    [Fact]
    public void 費用計上額は税抜額に控除対象外消費税を加えた額になる()
    {
        var line = new PurchaseOrderLine { NetAmount = 8_000m, DeductibleTax = 640m, NonDeductibleTax = 160m };
        Assert.Equal(8_160m, line.ExpenseCharge);

        var order = new PurchaseOrder { NetAmount = 8_000m, NonDeductibleTax = 160m };
        Assert.Equal(8_160m, order.ExpenseCharge);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("未発注", Codes.OrderStatusName(Codes.PoDraft));
        Assert.Equal("発注済", Codes.OrderStatusName(Codes.PoOrdered));
        Assert.Equal("検収済", Codes.OrderStatusName(Codes.PoReceived));
        Assert.Equal("取消", Codes.OrderStatusName(Codes.PoCanceled));
    }
}

public class EntraSettingsTests
{
    [Fact]
    public void 無効なら設定済みとみなさない()
    {
        var s = new EntraSettings { Enabled = false, TenantId = "t", ClientId = "c" };
        Assert.False(s.IsConfigured);
        Assert.Equal("Entra ID サインインは無効です。", s.Describe());
    }

    [Fact]
    public void テナントIDとクライアントIDが揃って初めて有効になる()
    {
        Assert.NotNull(new EntraSettings { Enabled = true, ClientId = "c" }.Describe());
        Assert.NotNull(new EntraSettings { Enabled = true, TenantId = "t" }.Describe());

        var ok = new EntraSettings { Enabled = true, TenantId = "t", ClientId = "c" };
        Assert.True(ok.IsConfigured);
        Assert.Null(ok.Describe());
    }

    [Fact]
    public void 既定ではパスワード認証も併用できる()
    {
        Assert.True(new EntraSettings().AllowPasswordLogin);
        Assert.True(new EntraSettings().AutoLinkByEmail);
        Assert.Equal(new[] { "User.Read" }, new EntraSettings().Scopes);
    }

    [Fact]
    public void 紐づけの復元先が両方そろって初めて有効になる()
    {
        var none = new EntraSettings();
        Assert.False(none.HasLinkTarget);

        var loginOnly = new EntraSettings { LinkLoginId = "admin" };
        Assert.False(loginOnly.HasLinkTarget);   // 相手が分からないので復元しない

        var byUpn = new EntraSettings { LinkLoginId = "admin", LinkUserPrincipalName = "a@example.com" };
        Assert.True(byUpn.HasLinkTarget);

        var byObjectId = new EntraSettings { LinkLoginId = "admin", LinkObjectId = "0000-1111" };
        Assert.True(byObjectId.HasLinkTarget);
    }

    [Fact]
    public void 紐づけが必要な失敗はそれと分かる()
    {
        var plain = LoginResult.Fail("ログインIDまたはパスワードが正しくありません。");
        Assert.False(plain.Success);
        Assert.False(plain.NeedsLink);

        var link = LoginResult.LinkRequired("対応する利用者が登録されていません。");
        Assert.False(link.Success);
        Assert.True(link.NeedsLink);
    }

    [Fact]
    public void 未設定ならEntraサービスはサインインを受け付けない()
    {
        var service = new EntraAuthService(new AppSettings());
        Assert.False(service.IsConfigured);

        // 設定が未完了でも、パスワード認証は使える状態にしておく
        Assert.True(service.AllowPasswordLogin);
    }

    [Fact]
    public void 利用者モデルは紐づけの有無を返す()
    {
        Assert.False(new User().HasEntraLink);
        Assert.False(new User { EntraObjectId = "  " }.HasEntraLink);
        Assert.True(new User { EntraObjectId = "00000000-0000-0000-0000-000000000001" }.HasEntraLink);
    }
}
