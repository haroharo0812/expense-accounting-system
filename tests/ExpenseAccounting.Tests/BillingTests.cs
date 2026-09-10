using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

public class InvoiceModelTests
{
    private static Invoice Issued(decimal amount, decimal received, string status) => new()
    {
        InvoiceNo = "INV-202609-0001",
        Amount = amount,
        ReceivedAmount = received,
        Status = status,
        DueDate = DateTime.Today.AddDays(10),
    };

    [Fact]
    public void 未発行のみ編集できる()
    {
        Assert.True(new Invoice { Status = Codes.InvDraft }.IsEditable);
        Assert.False(new Invoice { Status = Codes.InvIssued }.IsEditable);
        Assert.False(new Invoice { Status = Codes.InvPartial }.IsEditable);
        Assert.False(new Invoice { Status = Codes.InvPaid }.IsEditable);
    }

    [Fact]
    public void 消込の対象になるのは発行済と一部入金のみ()
    {
        Assert.False(new Invoice { Status = Codes.InvDraft }.IsOpen);
        Assert.True(new Invoice { Status = Codes.InvIssued }.IsOpen);
        Assert.True(new Invoice { Status = Codes.InvPartial }.IsOpen);
        Assert.False(new Invoice { Status = Codes.InvPaid }.IsOpen);
        Assert.False(new Invoice { Status = Codes.InvCanceled }.IsOpen);
    }

    [Fact]
    public void 残額は請求額から入金済額を引いた額になる()
    {
        Assert.Equal(520_000m, Issued(1_320_000m, 800_000m, Codes.InvPartial).OutstandingAmount);
        Assert.Equal(0m, Issued(451_000m, 451_000m, Codes.InvPaid).OutstandingAmount);
    }

    [Fact]
    public void 期日超過は未入金のものだけを対象にする()
    {
        var overdue = Issued(100_000m, 0m, Codes.InvIssued);
        overdue.DueDate = DateTime.Today.AddDays(-1);
        Assert.True(overdue.IsOverdue);

        // 期日当日はまだ超過ではない
        var today = Issued(100_000m, 0m, Codes.InvIssued);
        today.DueDate = DateTime.Today;
        Assert.False(today.IsOverdue);

        // 入金済みなら期日を過ぎていても超過にしない
        var paid = Issued(100_000m, 100_000m, Codes.InvPaid);
        paid.DueDate = DateTime.Today.AddDays(-30);
        Assert.False(paid.IsOverdue);
    }

    [Fact]
    public void 請求対象期間は両方そろったときだけ表示する()
    {
        var inv = new Invoice
        {
            PeriodFrom = new DateTime(2026, 8, 1),
            PeriodTo = new DateTime(2026, 8, 31),
        };
        Assert.Equal("2026/08/01 〜 2026/08/31", inv.PeriodText);
        Assert.Equal("", new Invoice { PeriodFrom = new DateTime(2026, 8, 1) }.PeriodText);
        Assert.Equal("", new Invoice().PeriodText);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("未発行", Codes.InvoiceStatusName(Codes.InvDraft));
        Assert.Equal("発行済", Codes.InvoiceStatusName(Codes.InvIssued));
        Assert.Equal("一部入金", Codes.InvoiceStatusName(Codes.InvPartial));
        Assert.Equal("入金済", Codes.InvoiceStatusName(Codes.InvPaid));
        Assert.Equal("取消", Codes.InvoiceStatusName(Codes.InvCanceled));
    }

    [Fact]
    public void 数量は整数なら小数点を表示しない()
    {
        Assert.Equal("12枚", new InvoiceLine { Quantity = 12m, UnitName = "枚" }.QuantityText);
        Assert.Equal("0.50式", new InvoiceLine { Quantity = 0.5m, UnitName = "式" }.QuantityText);
    }
}

public class ReceiptModelTests
{
    private static Receipt WithApplied(decimal amount, decimal fee, params decimal[] applied)
    {
        var r = new Receipt { Amount = amount, FeeAmount = fee };
        var no = 1;
        foreach (var a in applied)
            r.Details.Add(new ReceiptDetail { InvoiceId = no++, AppliedAmount = a });
        return r;
    }

    [Fact]
    public void 消し込める上限は入金額と手数料の合計になる()
    {
        // 先方が手数料 660 円を差し引いて 450,340 円を振り込んだ場合、消込は 451,000 円
        var r = WithApplied(450_340m, 660m, 451_000m);
        Assert.Equal(451_000m, r.AvailableAmount);
        Assert.Equal(451_000m, r.AppliedTotal);
        Assert.Equal(0m, r.SuspenseAmount);
    }

    [Fact]
    public void 充当しきれない分は過入金になる()
    {
        var r = WithApplied(500_000m, 0m, 451_000m);
        Assert.Equal(49_000m, r.SuspenseAmount);
    }

    [Fact]
    public void 一部入金では過入金にならない()
    {
        var r = WithApplied(800_000m, 0m, 800_000m);
        Assert.Equal(0m, r.SuspenseAmount);
    }

    [Fact]
    public void 複数の請求書に充当できる()
    {
        var r = WithApplied(1_000_000m, 0m, 451_000m, 231_000m, 318_000m);
        Assert.Equal(1_000_000m, r.AppliedTotal);
        Assert.Equal(0m, r.SuspenseAmount);
    }

    [Fact]
    public void 未確定のみ編集できる()
    {
        Assert.True(new Receipt { Status = Codes.RcpDraft }.IsEditable);
        Assert.False(new Receipt { Status = Codes.RcpConfirmed }.IsEditable);
        Assert.False(new Receipt { Status = Codes.RcpCanceled }.IsEditable);
    }

    [Fact]
    public void 消込明細は充当後の残額を返す()
    {
        var d = new ReceiptDetail
        {
            InvoiceAmount = 1_320_000m,
            AlreadyReceived = 0m,
            AppliedAmount = 800_000m,
        };
        Assert.Equal(520_000m, d.RemainingAmount);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("未確定", Codes.ReceiptStatusName(Codes.RcpDraft));
        Assert.Equal("確定", Codes.ReceiptStatusName(Codes.RcpConfirmed));
        Assert.Equal("取消", Codes.ReceiptStatusName(Codes.RcpCanceled));
    }
}
