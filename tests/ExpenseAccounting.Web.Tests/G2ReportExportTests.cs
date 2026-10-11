using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Web.Infrastructure;

namespace ExpenseAccounting.Web.Tests;

/// <summary>帳票 (Excel・印刷) に渡す表の組み立て。画面の合計行を二重に足さないこと。</summary>
public class G2ReportExportTests
{
    private static GridModel TrialGrid()
    {
        var g = new GridModel();
        g.Col("AccountCode", "コード", 70).Col("AccountName", "勘定科目", 190).Col("Type", "区分", 70)
            .Money("OpeningDebit", "前期繰越 借方").Money("OpeningCredit", "前期繰越 貸方")
            .Money("PeriodDebit", "当期間 借方").Money("PeriodCredit", "当期間 貸方")
            .Money("TotalDebit", "累計 借方").Money("TotalCredit", "累計 貸方")
            .Money("BalanceDebit", "残高 借方").Money("BalanceCredit", "残高 貸方");
        g.Add("1110", "1110", "現金", "資産", 100m, 0m, 50m, 30m, 150m, 30m, 120m, 0m);
        g.Add("3310", "3310", "繰越利益剰余金", "純資産", 0m, 100m, 30m, 50m, 30m, 150m, 0m, 120m);
        var total = g.Add(null, "", "合計", "", 100m, 100m, 80m, 80m, 180m, 180m, 120m, 120m);
        total.RowClass = "total";
        total.IsSummary = true;
        return g;
    }

    [Fact]
    public void 画面の合計行は帳票の明細に入れず帳票の合計は画面と一致する()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        Assert.True(layout.ShowTotalRow);

        var table = ReportExport.BuildTable(TrialGrid(), layout, "合計残高試算表", null);

        Assert.Equal(2, table.Rows.Count);
        var total = table.BuildTotalRow()!;
        var idx = table.Columns.FindIndex(c => c.ColumnKey == "BalanceDebit");
        Assert.Equal(120m, (decimal)total[idx]!);   // 二重に足すと 240 になっていた
    }

    [Fact]
    public void 帳票の合計行を出さない設定なら画面の合計行をそのまま載せる()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        layout.ShowTotalRow = false;

        var table = ReportExport.BuildTable(TrialGrid(), layout, "合計残高試算表", null);

        Assert.Equal(3, table.Rows.Count);
        Assert.Equal("合計", table.Rows[2][table.Columns.FindIndex(c => c.ColumnKey == "AccountName")]);
    }
}
