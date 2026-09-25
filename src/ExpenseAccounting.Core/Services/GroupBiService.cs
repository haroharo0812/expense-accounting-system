using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 統合 BI と連結税務。
///
/// 会社ごとに接続を開き直して読み、アプリケーション側で合算する。
/// 連結パッケージ (消去仕訳まで入れたもの) とは別に、
/// 「グループ全体の商売がどうなっているか」を素早く見るための道具。
/// </summary>
public sealed class GroupBiService
{
    private readonly CompanyService _companies;

    public GroupBiService(CompanyService companies)
    {
        _companies = companies;
    }

    /*================================================================
     * 統合 BI
     *==============================================================*/

    /// <summary>
    /// 会社ごとの売上・原価・販管費と、予算に対する達成率。
    /// 1 社でも読めない会社があれば、その行の Error に理由を入れて他は続ける。
    /// </summary>
    public List<GroupPerformanceRow> GetPerformance(int fiscalYear, int? periodNo = null)
    {
        var rows = new List<GroupPerformanceRow>();

        foreach (var c in _companies.ListCompanies().Where(c => c.IsConsolidated))
        {
            var row = new GroupPerformanceRow
            {
                CompanyCode = c.CompanyCode,
                CompanyName = c.CompanyName,
            };

            try
            {
                var db = _companies.DatabaseFor(c);

                var pl = db.QueryFirst(@"
SELECT
    SUM(CASE WHEN PlCategory = N'SALES' THEN CreditAmount - DebitAmount ELSE 0 END) AS Sales,
    SUM(CASE WHEN PlCategory = N'COGS'  THEN DebitAmount - CreditAmount ELSE 0 END) AS Cogs,
    SUM(CASE WHEN PlCategory = N'SGA'   THEN DebitAmount - CreditAmount ELSE 0 END) AS Sga
FROM dbo.v_journal_line_ext
WHERE FiscalYear = @Year
  AND Status = @Posted
  AND JournalType NOT IN (@Carry, @Transfer)
  AND (@Period IS NULL OR PeriodNo <= @Period);",
                    r => (Sales: r.IsDBNull(0) ? 0m : r.GetDecimal(0),
                          Cogs: r.IsDBNull(1) ? 0m : r.GetDecimal(1),
                          Sga: r.IsDBNull(2) ? 0m : r.GetDecimal(2)),
                    ("@Year", fiscalYear), ("@Posted", Codes.JnlPosted),
                    ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer),
                    ("@Period", periodNo));

                row.Sales = pl.Sales;
                row.CostOfSales = pl.Cogs;
                row.Sga = pl.Sga;

                // 予算 (確定しているものだけ)
                var budget = db.Scalar(@"
SELECT SUM(l.TotalAmount)
FROM dbo.t_budget_line l
INNER JOIN dbo.t_budget b ON b.BudgetId = l.BudgetId
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE b.FiscalYear = @Year AND b.Status = @Fixed AND a.PlCategory = N'SALES';",
                    ("@Year", fiscalYear), ("@Fixed", Codes.BudgetFixed));

                row.BudgetSales = budget is null or DBNull ? 0m : Convert.ToDecimal(budget);
            }
            catch (Exception ex)
            {
                row.Error = ex.Message;
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>会社ごと・月ごとの売上の推移。</summary>
    public List<GroupMonthlyRow> GetMonthlyTrend(int fiscalYear)
    {
        var byMonth = new Dictionary<int, GroupMonthlyRow>();

        foreach (var c in _companies.ListCompanies().Where(c => c.IsConsolidated))
        {
            try
            {
                var db = _companies.DatabaseFor(c);

                var rows = db.Query(@"
SELECT MONTH(JournalDate) AS M,
       SUM(CASE WHEN PlCategory = N'SALES' THEN CreditAmount - DebitAmount ELSE 0 END) AS Sales,
       SUM(CASE WHEN PlCategory = N'SALES' THEN CreditAmount - DebitAmount
                WHEN PlCategory IN (N'COGS', N'SGA') THEN -(DebitAmount - CreditAmount)
                ELSE 0 END) AS Profit
FROM dbo.v_journal_line_ext
WHERE FiscalYear = @Year AND Status = @Posted AND JournalType NOT IN (@Carry, @Transfer)
GROUP BY MONTH(JournalDate);",
                    r => (Month: r.GetInt32(0),
                          Sales: r.IsDBNull(1) ? 0m : r.GetDecimal(1),
                          Profit: r.IsDBNull(2) ? 0m : r.GetDecimal(2)),
                    ("@Year", fiscalYear), ("@Posted", Codes.JnlPosted),
                    ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer));

                foreach (var r in rows)
                {
                    if (!byMonth.TryGetValue(r.Month, out var row))
                    {
                        row = new GroupMonthlyRow { FiscalYear = fiscalYear, Month = r.Month };
                        byMonth[r.Month] = row;
                    }
                    row.SalesByCompany[c.CompanyCode] = r.Sales;
                    row.TotalSales += r.Sales;
                    row.TotalProfit += r.Profit;
                }
            }
            catch (Exception)
            {
                // 読めない会社は飛ばす。GetPerformance 側で理由が分かる
            }
        }

        // 会計年度は 4 月始まりを想定して並べ替える
        return byMonth.Values
            .OrderBy(r => r.Month >= 4 ? r.Month - 4 : r.Month + 8)
            .ToList();
    }

    /*================================================================
     * 連結税務 (グループ通算の試算)
     *==============================================================*/

    /// <summary>
    /// グループ通算を前提にした所得と税額の試算。
    ///
    /// 黒字会社の所得と赤字会社の欠損を通算し、グループ全体での
    /// 課税所得を求める。欠損は黒字会社へ所得の比で配分する。
    ///
    /// ※ 実際のグループ通算には、通算前の欠損金の切捨てや、
    ///   投資簿価修正など多くの決まりがある。ここで出すのは
    ///   「通算するとどれだけ変わるか」を掴むための試算である。
    /// </summary>
    public GroupTaxResult CalculateGroupTax(int fiscalYear, decimal taxRate = 23.2m)
    {
        var result = new GroupTaxResult { FiscalYear = fiscalYear, TaxRate = taxRate };

        foreach (var c in _companies.ListCompanies().Where(c => c.IsConsolidated))
        {
            var row = new GroupTaxRow
            {
                CompanyCode = c.CompanyCode,
                CompanyName = c.CompanyName,
            };

            try
            {
                var db = _companies.DatabaseFor(c);

                // 税引前当期純利益 = 収益 - 費用 (法人税等を除く)
                var profit = db.QueryFirst(@"
SELECT
    SUM(CASE WHEN AccountType = 4 THEN CreditAmount - DebitAmount ELSE 0 END)
  - SUM(CASE WHEN AccountType = 5 AND ISNULL(PlCategory, N'') <> N'TAX'
             THEN DebitAmount - CreditAmount ELSE 0 END) AS Pretax
FROM dbo.v_journal_line_ext
WHERE FiscalYear = @Year AND Status = @Posted AND JournalType NOT IN (@Carry, @Transfer);",
                    r => r.IsDBNull(0) ? 0m : r.GetDecimal(0),
                    ("@Year", fiscalYear), ("@Posted", Codes.JnlPosted),
                    ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer));

                row.PretaxProfit = profit;

                // 税務調整 (交際費の損金不算入など) は税務申告の機能から引く
                var adjust = db.Scalar(@"
SELECT SUM(CASE WHEN i.AdjustType = N'ADD' THEN a.Amount ELSE -a.Amount END)
FROM dbo.t_tax_adjustment a
INNER JOIN dbo.m_tax_adjust_item i ON i.AdjustItemCode = a.AdjustItemCode
WHERE a.FiscalYear = @Year;", ("@Year", fiscalYear));

                var adjustAmount = adjust is null or DBNull ? 0m : Convert.ToDecimal(adjust);
                row.TaxableIncome = profit + adjustAmount;
            }
            catch (Exception ex)
            {
                row.Error = ex.Message;
            }

            result.Rows.Add(row);
        }

        /*--- 欠損を黒字会社へ配分する --------------------------------
           黒字会社の所得の比で、赤字会社の欠損を割り振る。
           欠損の合計が黒字の合計を超える場合は、黒字をすべて消す。 */
        var profitRows = result.Rows.Where(r => r.TaxableIncome > 0).ToList();
        var lossTotal = result.Rows.Where(r => r.TaxableIncome < 0).Sum(r => -r.TaxableIncome);
        var profitTotal = profitRows.Sum(r => r.TaxableIncome);

        var usableLoss = Math.Min(lossTotal, profitTotal);

        foreach (var r in result.Rows)
        {
            if (r.TaxableIncome > 0 && profitTotal > 0)
            {
                r.AllocatedLoss = Math.Round(usableLoss * (r.TaxableIncome / profitTotal), 0,
                                             MidpointRounding.AwayFromZero);
                r.AdjustedIncome = Math.Max(0m, r.TaxableIncome - r.AllocatedLoss);
            }
            else if (r.TaxableIncome < 0)
            {
                // 赤字会社は、使われた分だけ欠損が減る (残りは繰り越す)
                r.AllocatedLoss = lossTotal == 0 ? 0m
                    : -Math.Round(usableLoss * (-r.TaxableIncome / lossTotal), 0, MidpointRounding.AwayFromZero);
                r.AdjustedIncome = 0m;
                r.CarriedLoss = -r.TaxableIncome + r.AllocatedLoss;
            }
            else
            {
                r.AdjustedIncome = 0m;
            }

            r.CorporateTax = Math.Round(r.AdjustedIncome * taxRate / 100m, 0, MidpointRounding.AwayFromZero);
        }

        return result;
    }
}
