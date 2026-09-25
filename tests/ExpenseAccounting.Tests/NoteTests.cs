using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 期日管理 (手形・でんさい・ファクタリング) と明細検索の検証。
///
/// データベースに触らず確かめられるところ ——
/// コード値の名前、状態の判定、期日の計算 —— を対象にする。
/// データベースを使う通しの確認は DatabaseIntegrationTests 側で行う。
/// </summary>
public sealed class NoteTests
{
    /*================================================================
     * コード値と表示名
     *
     * 画面はここが返す名前をそのまま出すため、
     * 抜けがあると「RECEIVABLE」のような生の値が画面に出てしまう。
     *==============================================================*/

    [Fact]
    public void 区分と種類と状態とできごとに_すべて日本語の名前がある()
    {
        foreach (var v in new[] { Codes.NoteReceivable, Codes.NotePayable })
            Assert.NotEqual(v, Codes.NoteKindName(v));

        foreach (var v in new[] { Codes.InstBill, Codes.InstDensai, Codes.InstFactoring, Codes.InstCheck })
            Assert.NotEqual(v, Codes.InstrumentName(v));

        foreach (var v in new[]
        {
            Codes.NoteHeld, Codes.NoteEndorsed, Codes.NoteDiscounted, Codes.NoteFactored,
            Codes.NoteSettled, Codes.NoteDishonored, Codes.NoteCanceled,
        })
            Assert.NotEqual(v, Codes.NoteStatusName(v));

        foreach (var v in new[]
        {
            Codes.NoteEvReceive, Codes.NoteEvIssue, Codes.NoteEvEndorse, Codes.NoteEvDiscount,
            Codes.NoteEvFactor, Codes.NoteEvSettle, Codes.NoteEvDishonor, Codes.NoteEvJump,
        })
            Assert.NotEqual(v, Codes.NoteEventName(v));
    }

    [Fact]
    public void 知らないコードが来ても_そのまま返して落ちない()
    {
        Assert.Equal("UNKNOWN", Codes.NoteKindName("UNKNOWN"));
        Assert.Equal("XXX", Codes.NoteStatusName("XXX"));
        Assert.Equal("", Codes.SettlementTypeName(null));
        Assert.Equal("", Codes.SettlementTypeName(""));
    }

    [Fact]
    public void 状態の名前は取り違えていない()
    {
        Assert.Equal("保有", Codes.NoteStatusName(Codes.NoteHeld));
        Assert.Equal("決済済", Codes.NoteStatusName(Codes.NoteSettled));
        Assert.Equal("不渡", Codes.NoteStatusName(Codes.NoteDishonored));
        Assert.Equal("受取", Codes.NoteKindName(Codes.NoteReceivable));
        Assert.Equal("支払", Codes.NoteKindName(Codes.NotePayable));
        Assert.Equal("でんさい", Codes.InstrumentName(Codes.InstDensai));
    }

    /*================================================================
     * 証書の状態
     *==============================================================*/

    [Fact]
    public void 保有中のものだけが動かせる()
    {
        var held = new Note { Status = Codes.NoteHeld };
        Assert.True(held.IsOpen);

        foreach (var s in new[]
        {
            Codes.NoteEndorsed, Codes.NoteDiscounted, Codes.NoteFactored,
            Codes.NoteSettled, Codes.NoteDishonored, Codes.NoteCanceled,
        })
        {
            Assert.False(new Note { Status = s }.IsOpen, $"{s} が動かせる扱いになっている");
        }
    }

    [Fact]
    public void 期日を過ぎていても_決済済みなら注意の対象にしない()
    {
        var yesterday = DateTime.Today.AddDays(-1);

        Assert.True(new Note { Status = Codes.NoteHeld, DueDate = yesterday }.IsOverdue);
        Assert.False(new Note { Status = Codes.NoteSettled, DueDate = yesterday }.IsOverdue);
        Assert.False(new Note { Status = Codes.NoteHeld, DueDate = DateTime.Today }.IsOverdue);
    }

    [Fact]
    public void 振出日から期日までの日数がサイトになる()
    {
        var note = new Note
        {
            IssueDate = new DateTime(2026, 9, 30),
            DueDate = new DateTime(2027, 1, 28),
        };

        Assert.Equal(120, note.SiteDays);
    }

    [Fact]
    public void 受取と支払を取り違えない()
    {
        Assert.True(new Note { NoteKind = Codes.NoteReceivable }.IsReceivable);
        Assert.False(new Note { NoteKind = Codes.NotePayable }.IsReceivable);
    }

    /*================================================================
     * 消し込み
     *==============================================================*/

    [Fact]
    public void 残額は金額から消し込み済みを引いたもの()
    {
        var t = new NoteTarget { Amount = 231_000m, SettledAmount = 100_000m };
        Assert.Equal(131_000m, t.Outstanding);

        var paid = new NoteTarget { Amount = 231_000m, SettledAmount = 231_000m };
        Assert.Equal(0m, paid.Outstanding);
    }

    /*================================================================
     * できごとの金額
     *==============================================================*/

    [Fact]
    public void 手取りは金額から手数料を引いたもの()
    {
        var e = new NoteEvent { Amount = 1_000_000m, FeeAmount = 5_917m };
        Assert.Equal(994_083m, e.NetAmount);
    }

    /*================================================================
     * 期日の集計
     *==============================================================*/

    [Fact]
    public void 資金の増減は_入金を正_支払を負として数える()
    {
        var inRow = new DueScheduleRow { Direction = Codes.DueIn, Amount = 500_000m };
        var outRow = new DueScheduleRow { Direction = Codes.DueOut, Amount = 300_000m };

        Assert.Equal(500_000m, inRow.SignedAmount);
        Assert.Equal(-300_000m, outRow.SignedAmount);
        Assert.Equal(200_000m, inRow.SignedAmount + outRow.SignedAmount);
    }

    [Fact]
    public void 月別のまとめは_入金から支払を引いた差を出す()
    {
        var row = new DueSummaryRow
        {
            Bucket = new DateTime(2026, 10, 1),
            InAmount = 2_162_600m,
            OutAmount = 80_300m,
        };

        Assert.Equal(2_082_300m, row.NetAmount);
        Assert.Equal("2026年10月", row.BucketName);
    }

    [Fact]
    public void 週別のまとめは_その週の始まりで表す()
    {
        var row = new DueSummaryRow { Bucket = new DateTime(2026, 10, 5), Unit = "WEEK" };
        Assert.Equal("10/05 の週", row.BucketName);
    }

    /*================================================================
     * 明細検索
     *==============================================================*/

    [Fact]
    public void 探せる明細の種類は7つで_値と名前が揃っている()
    {
        Assert.Equal(7, Codes.DetailSources.Count);

        foreach (var (value, label) in Codes.DetailSources)
        {
            Assert.False(string.IsNullOrWhiteSpace(value));
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.Equal(value.ToUpperInvariant(), value);
            Assert.Equal(label, Codes.DetailSourceName(value));
        }

        var values = Codes.DetailSources.Select(s => s.Value).ToList();
        Assert.Equal(values.Count, values.Distinct().Count());
    }

    [Fact]
    public void 明細の種類は_ブラウザ版と同じ並び()
    {
        Assert.Equal(
            new[] { "EXPENSE", "INVOICE", "JOURNAL", "NOTE", "ORDER", "PAYMENT", "RECEIPT" },
            Codes.DetailSources.Select(s => s.Value).OrderBy(v => v, StringComparer.Ordinal));
    }

    [Fact]
    public void 明細検索の条件は_未指定なら素通しになる()
    {
        var f = new DetailFilter();

        Assert.Null(f.AccountCode);
        Assert.Null(f.PartnerCode);
        Assert.Null(f.MinAmount);
        Assert.Empty(f.Sources);         // 空なら全部を探す
        Assert.Equal(500, f.Limit);      // 既定の上限
    }

    /*================================================================
     * 手形サイトと割引料
     *
     * 期日と割引料は間違えると金額に直結するため、境目を確かめておく。
     *==============================================================*/

    /// <summary>支払日にサイト (日数) を足して期日を出す。</summary>
    private static DateTime DueFromSite(DateTime payDate, int siteDays)
        => payDate.Date.AddDays(siteDays);

    [Fact]
    public void 手形サイトから期日を出す()
    {
        Assert.Equal(new DateTime(2027, 1, 28), DueFromSite(new DateTime(2026, 9, 30), 120));
        Assert.Equal(new DateTime(2026, 12, 29), DueFromSite(new DateTime(2026, 9, 30), 90));
        Assert.Equal(new DateTime(2027, 3, 1), DueFromSite(new DateTime(2026, 12, 31), 60));
    }

    [Fact]
    public void うるう年をまたいでも日数どおりに進む()
    {
        Assert.Equal(new DateTime(2028, 3, 1), DueFromSite(new DateTime(2028, 1, 31), 30));
        Assert.Equal(new DateTime(2027, 3, 2), DueFromSite(new DateTime(2027, 1, 31), 30));
    }

    /// <summary>券面額・年利・残日数から割引料を出す (日割り・1 円未満切り捨て)。</summary>
    private static decimal DiscountFee(decimal face, decimal annualRate, int days)
        => Math.Floor(face * annualRate * days / 365m);

    [Fact]
    public void 割引料は日割りで出し_1円未満は切り捨てる()
    {
        Assert.Equal(5_917m, DiscountFee(1_000_000m, 0.024m, 90));
        Assert.Equal(1_232m, DiscountFee(500_000m, 0.03m, 30));
    }

    [Fact]
    public void 割引料は券面額を超えず_手取りは正になる()
    {
        const decimal face = 231_000m;
        var fee = DiscountFee(face, 0.024m, 84);

        Assert.True(fee > 0m);
        Assert.True(fee < face);
        Assert.Equal(1_275m, fee);
        Assert.Equal(229_725m, face - fee);
    }

    [Fact]
    public void 十進数で持っているので_率を掛けても桁落ちしない()
    {
        /* JavaScript 版はここで浮動小数点の誤差が出るため、
           率を整数に直してから掛けている。C# は decimal なのでそのまま書ける。 */
        Assert.Equal(100m, Math.Floor(1100m * 0.10m / 1.10m));
        Assert.Equal(102_100m, Math.Floor(100_000m * 1.021m / 100m) * 100m);
    }
}
