using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 明細検索・ドリルダウンの不具合修正の確認 (Java 版で直したものを C# 版にも入れた)。
///
///   ・仕訳以外の種類だけを探すと「'x' の列 1 に列名が指定されませんでした」で止まっていた
///   ・ドリルダウンの「既定 1000 件」が効いていなかった
///   ・ドリルダウンが損益振替 (TRANSFER) と次期繰越 (CARRY) を除かず、試算表と合計が合わなかった
///
/// 仕訳を 1 本書き込むため、複製 DB (KIKAN_CS_TESTDB) のときだけ動かす。
/// </summary>
public sealed class DetailSearchFixTests
{
    private static bool Available => TestDatabases.CopyName is not null;
    private const string SkipMessage = "書き込むため、複製 DB (KIKAN_CS_TESTDB) のときだけ動かします。";

    private static Database Db() => new(TestDatabases.ConnectionString);

    private static DetailFilter Wide() => new()
    {
        From = new DateTime(2000, 1, 1),
        To = new DateTime(2100, 12, 31),
        Limit = 5000,
    };

    [SkippableFact]
    public void 仕訳以外の種類だけでも探せる()
    {
        Skip.IfNot(Available, SkipMessage);
        var search = new DetailSearchService(Db());

        foreach (var (value, _) in Codes.DetailSources)
        {
            var f = Wide();
            f.Sources = new List<string> { value };
            var rows = search.Search(f).Rows;
            Assert.All(rows, r => Assert.Equal(value, r.SourceType));

            /* 件数と内訳も同じ条件で数えられる */
            var count = search.Count(f);
            Assert.Equal(count.Count, search.Breakdown(f).Sum(b => b.Count));
        }
    }

    [SkippableFact]
    public void ドリルダウンは_上限を指定しなければ1000件まで()
    {
        Skip.IfNot(Available, SkipMessage);
        var search = new DetailSearchService(Db());

        var f = new DetailFilter { FiscalYear = 2026 };
        Assert.Equal(1000, search.DrillDown(f).Limit);
        Assert.Equal(1000, f.Limit);

        var limited = new DetailFilter { FiscalYear = 2026, Limit = 200 };
        Assert.Equal(200, search.DrillDown(limited).Limit);
    }

    private static decimal TbNet(List<TrialBalanceRow> rows, string account)
        => rows.FirstOrDefault(r => r.AccountCode == account) is { } r ? r.PeriodDebit - r.PeriodCredit : 0m;

    private static DetailFilter DrillFilter(string account) => new()
    {
        FiscalYear = 2026,
        FromPeriod = 1,
        ToPeriod = 13,
        AccountCode = account,
        Status = Codes.JnlPosted,   // 試算表は転記済みだけを集計する
    };

    [SkippableFact]
    public void 決算振替を外した試算表と_同じ科目と期間のドリルダウン合計が一致する()
    {
        Skip.IfNot(Available, SkipMessage);
        var db = Db();
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var report = new ReportService(db, master);
        var search = new DetailSearchService(db);
        var keiri = master.ListUsers().First(u => u.LoginId == "keiri");

        /* 次期繰越 (CARRY) の仕訳も 1 本置く。試算表は常に除くので、明細からも除かれること */
        db.InTransaction((con, tx) =>
        {
            var id = JournalService.CreateInternal(con, tx, keiri, new Journal
            {
                JournalDate = new DateTime(2026, 10, 11),
                JournalType = Codes.JnlNormal,
                Description = "次期繰越のテスト",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit, AccountCode = "6120", DeptCode = Codes.DeptCommon, Amount = 777m },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = Codes.DeptCommon, Amount = 777m },
                },
            });
            JournalService.PostInternal(con, tx, keiri, id);
            Database.Execute(con, tx, "UPDATE dbo.t_journal SET JournalType = @T WHERE JournalId = @Id;",
                ("@T", Codes.JnlCarry), ("@Id", id));

            /* 未転記の仕訳も 1 本置く。試算表は転記済みだけを集計するので、明細からも除かれること */
            JournalService.CreateInternal(con, tx, keiri, new Journal
            {
                JournalDate = new DateTime(2026, 10, 11),
                JournalType = Codes.JnlNormal,
                Description = "未転記のテスト",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit, AccountCode = "6120", DeptCode = Codes.DeptCommon, Amount = 555m },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = Codes.DeptCommon, Amount = 555m },
                },
            });
        });

        /* 第 13 期間に損益振替のある科目 (6120 は費用、1330 は資産) で確かめる */
        foreach (var account in new[] { "6120", "1330" })
        {
            var withoutTransfer = report.GetTrialBalance(2026, 1, 13, null, false);
            var withTransfer = report.GetTrialBalance(2026, 1, 13, null, true);
            Assert.True(TbNet(withoutTransfer, account) != TbNet(withTransfer, account),
                $"{account} : 複製 DB に損益振替が無く、確かめられない");

            var off = search.DrillDown(DrillFilter(account), includeTransfer: false);
            Assert.Equal(TbNet(withoutTransfer, account), off.TotalAmount);
            Assert.DoesNotContain(off.Rows, r => r.Description == "次期繰越のテスト");
            Assert.DoesNotContain(off.Rows, r => r.Description == "未転記のテスト");

            var on = search.DrillDown(DrillFilter(account), includeTransfer: true);
            Assert.Equal(TbNet(withTransfer, account), on.TotalAmount);
            Assert.Equal(on.TotalAmount, search.DrillDown(DrillFilter(account)).TotalAmount);   // 既定は含む
        }

        /* 明細検索の画面 (Search) は今までどおり、仕訳の種類で絞らない */
        var all = DrillFilter("6120");
        all.Sources = new List<string> { Codes.SrcJournal };
        Assert.Contains(search.Search(all).Rows, r => r.Description == "次期繰越のテスト");
    }

    [SkippableFact]
    public void 第1から12期間のドリルダウンは_第13期間の決算振替を拾わず試算表と一致する()
    {
        Skip.IfNot(Available, SkipMessage);
        var db = Db();
        var report = new ReportService(db, new MasterService(db, new AuditService(db)));
        var search = new DetailSearchService(db);

        foreach (var account in new[] { "6120", "1330" })
        {
            /* 損益振替は第 13 期間にある。1〜12 と 1〜13 で試算表が違うこと */
            var tb12 = TbNet(report.GetTrialBalance(2026, 1, 12, null, true), account);
            var tb13 = TbNet(report.GetTrialBalance(2026, 1, 13, null, true), account);
            Assert.True(tb12 != tb13, $"{account} : 第 13 期間に損益振替が無く、確かめられない");

            var f12 = DrillFilter(account);
            f12.ToPeriod = 12;
            Assert.Equal(tb12, search.DrillDown(f12, includeTransfer: true).TotalAmount);

            Assert.Equal(tb13, search.DrillDown(DrillFilter(account), includeTransfer: true).TotalAmount);

            /* 第 13 期間だけ */
            var only13 = DrillFilter(account);
            only13.FromPeriod = 13;
            only13.ToPeriod = 13;
            Assert.Equal(TbNet(report.GetTrialBalance(2026, 13, 13, null, true), account),
                search.DrillDown(only13, includeTransfer: true).TotalAmount);
        }
    }
}
