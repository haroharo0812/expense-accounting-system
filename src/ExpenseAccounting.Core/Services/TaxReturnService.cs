using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 税務申告。会計データから消費税と法人税の申告内容を組み立てる。
///
///   消費税額試算表 : 税区分ごとの課税標準・消費税額の集計 (帳簿値と理論値の差も出す)
///   消費税申告書   : 原則課税 / 簡易課税
///   法人税申告書   : 別表四 (当期利益 → 所得金額) と税額計算
///
/// 計算はいつでもやり直せる。提出した内容は「確定」として保存し、後から参照できる。
/// </summary>
public sealed class TaxReturnService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly ReportService _report;

    public TaxReturnService(Database db, AuditService audit, MasterService master, ReportService report)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _report = report;
    }

    /*================================================================
     * 消費税額試算表
     *==============================================================*/

    /// <summary>
    /// 税区分ごとに課税標準額と消費税額を集計する。
    ///
    /// 課税標準額は、その税区分が付いた仕訳明細の金額 (税抜) を集計したもの。
    /// 消費税額は明細に記録された税額の合計で、税抜額から計算し直した理論値との差も出す
    /// (伝票単位の端数処理や手修正があると差が出るため)。
    /// </summary>
    public ConsumptionTaxTrialBalance GetTrialBalance(int fiscalYear, int fromPeriod, int toPeriod)
    {
        var rows = _db.Query(@"
SELECT t.TaxCode, t.TaxName, t.TaxType, t.TaxRate, t.NationalRate,
       ISNULL(SUM(CASE WHEN t.TaxType = 2 OR t.TaxType = 3 OR t.TaxType = 4
                       THEN CASE WHEN l.DrCr = N'C' THEN l.Amount ELSE -l.Amount END
                       ELSE CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END END), 0) AS NetAmount,
       ISNULL(SUM(CASE WHEN t.TaxType = 2 OR t.TaxType = 3 OR t.TaxType = 4
                       THEN CASE WHEN l.DrCr = N'C' THEN l.TaxAmount ELSE -l.TaxAmount END
                       ELSE CASE WHEN l.DrCr = N'D' THEN l.TaxAmount ELSE -l.TaxAmount END END), 0) AS TaxAmount,
       COUNT(l.JournalLineId) AS LineCount
FROM dbo.m_tax_class t
LEFT JOIN dbo.t_journal_line l ON l.TaxCode = t.TaxCode
LEFT JOIN dbo.t_journal j ON j.JournalId = l.JournalId
     AND j.FiscalYear = @Year AND j.PeriodNo BETWEEN @From AND @To AND j.Status = N'POSTED'
WHERE l.JournalLineId IS NULL OR j.JournalId IS NOT NULL
GROUP BY t.TaxCode, t.TaxName, t.TaxType, t.TaxRate, t.NationalRate, t.DisplayOrder
ORDER BY t.DisplayOrder, t.TaxCode;", r => new ConsumptionTaxRow
        {
            TaxCode = Database.GetString(r, "TaxCode"),
            TaxName = Database.GetString(r, "TaxName"),
            TaxType = Database.GetByte(r, "TaxType"),
            TaxRate = Database.GetDecimal(r, "TaxRate"),
            NationalRate = Database.GetDecimal(r, "NationalRate"),
            NetAmount = Database.GetDecimal(r, "NetAmount"),
            TaxAmount = Database.GetDecimal(r, "TaxAmount"),
            LineCount = Database.GetInt(r, "LineCount"),
        }, ("@Year", fiscalYear), ("@From", fromPeriod), ("@To", toPeriod));

        var year = _master.GetFiscalYear(fiscalYear);

        return new ConsumptionTaxTrialBalance
        {
            FiscalYear = fiscalYear,
            From = year?.StartDate ?? new DateTime(fiscalYear, 4, 1),
            To = year?.EndDate ?? new DateTime(fiscalYear + 1, 3, 31),
            Rows = rows,
        };
    }

    /*================================================================
     * 消費税申告書
     *==============================================================*/

    /// <summary>
    /// 消費税の申告内容を計算する。
    ///
    /// 原則課税 : 課税標準額に対する消費税額 − 控除対象仕入税額
    /// 簡易課税 : 課税標準額に対する消費税額 × (1 − みなし仕入率)
    ///
    /// 課税売上割合が 95% 未満の場合、原則課税では仕入税額を按分する (一括比例配分方式)。
    /// </summary>
    public ConsumptionTaxReturn CalculateConsumptionTax(int fiscalYear, string? method = null, int? simpleCategory = null)
    {
        var tb = GetTrialBalance(fiscalYear, 1, 13);
        var config = _master.LoadConfig();

        var m = method ?? Get(config, "CTAX_METHOD", TaxCodes.MethodGeneral);
        var category = simpleCategory ?? ParseInt(Get(config, "CTAX_SIMPLE_CATEGORY", "5"), 5);

        var result = new ConsumptionTaxReturn
        {
            FiscalYear = fiscalYear,
            PeriodFrom = tb.From,
            PeriodTo = tb.To,
            Method = m,
            SimpleCategory = category,
        };

        /*--- 課税売上と課税売上割合 ---*/
        var taxableSalesNet = tb.TaxableSalesNet;      // 課税売上 (税抜)
        var exportSales = tb.ExportSales;              // 免税売上
        var exemptSales = tb.ExemptSales;              // 非課税売上

        var numerator = taxableSalesNet + exportSales;
        var denominator = numerator + exemptSales;
        result.TaxableSalesRatio = denominator == 0m ? 100m
            : decimal.Round(numerator / denominator * 100m, 2, MidpointRounding.AwayFromZero);

        /*--- 課税標準額 (千円未満切捨) ---*/
        result.TaxableBase = FloorTo(taxableSalesNet, 1000m);

        /*--- 課税標準額に対する消費税額 (国税) : 税率ごとに計算する ---*/
        var salesNationalTax = tb.Sales.Sum(r => Math.Floor(FloorTo(r.NetAmount, 1000m) * r.NationalRate));
        result.NationalTaxOnSales = salesNationalTax;

        /*--- 控除対象仕入税額 ---*/
        decimal deductible;

        if (m == TaxCodes.MethodSimple)
        {
            var rate = TaxCodes.DeemedPurchaseRate(category);
            deductible = Math.Floor(salesNationalTax * rate);
        }
        else
        {
            // 帳簿上の仮払消費税のうち、控除対象になっている税額を国税相当に換算する
            var purchaseNationalTax = tb.Purchases
                .Sum(r => r.TaxRate == 0m ? 0m : Math.Floor(r.TaxAmount * (r.NationalRate / r.TaxRate)));

            deductible = result.TaxableSalesRatio >= 95m
                ? purchaseNationalTax
                : Math.Floor(purchaseNationalTax * (result.TaxableSalesRatio / 100m));
        }

        result.DeductiblePurchaseTax = deductible;

        /*--- 差引税額 (国税、百円未満切捨) ---*/
        var national = salesNationalTax - deductible;
        result.NationalTaxDue = FloorTo(national, 100m);

        /*--- 地方消費税 (譲渡割額) : 国税 × 22 / 78 ---*/
        result.LocalTaxDue = FloorTo(result.NationalTaxDue * 22m / 78m, 100m);

        result.TotalTaxDue = result.NationalTaxDue + result.LocalTaxDue;

        /*--- 申告書の内訳 ---*/
        var lines = result.Lines;
        lines.Add(new TaxReturnLine("①", "課税標準額 (千円未満切捨)", result.TaxableBase, isTotal: true));
        lines.Add(new TaxReturnLine("②", "消費税額 (国税)", salesNationalTax, isTotal: true));

        foreach (var r in tb.Sales.Where(r => r.NetAmount != 0m))
        {
            lines.Add(new TaxReturnLine(null, $"　{r.TaxName} 課税標準 {FloorTo(r.NetAmount, 1000m):N0} 円",
                Math.Floor(FloorTo(r.NetAmount, 1000m) * r.NationalRate), category: "SALES"));
        }

        if (m == TaxCodes.MethodSimple)
        {
            lines.Add(new TaxReturnLine("③", $"控除対象仕入税額 (みなし仕入率 {TaxCodes.DeemedPurchaseRate(category) * 100:0.#}%)",
                deductible, isTotal: true, remarks: TaxCodes.SimpleCategoryName(category)));
        }
        else
        {
            lines.Add(new TaxReturnLine("③", "控除対象仕入税額", deductible, isTotal: true,
                remarks: result.TaxableSalesRatio >= 95m
                    ? "課税売上割合 95% 以上のため全額控除"
                    : $"課税売上割合 {result.TaxableSalesRatio:0.##}% で按分 (一括比例配分方式)"));

            foreach (var r in tb.Purchases.Where(r => r.TaxAmount != 0m))
            {
                var natTax = r.TaxRate == 0m ? 0m : Math.Floor(r.TaxAmount * (r.NationalRate / r.TaxRate));
                lines.Add(new TaxReturnLine(null, $"　{r.TaxName} 消費税額 {r.TaxAmount:N0} 円 のうち国税分",
                    natTax, category: "PURCHASE"));
            }
        }

        lines.Add(new TaxReturnLine("④", "差引税額 (国税、百円未満切捨)", result.NationalTaxDue, isTotal: true));
        lines.Add(new TaxReturnLine("⑤", "地方消費税 (譲渡割額 = ④ × 22/78)", result.LocalTaxDue, isTotal: true));
        lines.Add(new TaxReturnLine("⑥", "消費税及び地方消費税の合計納付税額", result.TotalTaxDue, isTotal: true));

        lines.Add(new TaxReturnLine(null, "課税売上高 (税抜)", taxableSalesNet, category: "REF"));
        lines.Add(new TaxReturnLine(null, "免税売上高", exportSales, category: "REF"));
        lines.Add(new TaxReturnLine(null, "非課税売上高", exemptSales, category: "REF"));
        lines.Add(new TaxReturnLine(null, "課税売上割合 (%)", result.TaxableSalesRatio, category: "REF"));

        return result;
    }

    /*================================================================
     * 法人税申告書
     *==============================================================*/

    public List<TaxAdjustItem> ListAdjustItems(bool activeOnly = true) => _db.Query(@"
SELECT i.AdjustItemCode, i.ItemName, i.AdjustType, i.Disposition, i.Description,
       i.SourceAccount, a.AccountName AS SourceAccountName, i.IsBuiltIn, i.DisplayOrder, i.IsActive
FROM dbo.m_tax_adjust_item i
LEFT JOIN dbo.m_account a ON a.AccountCode = i.SourceAccount
WHERE (@ActiveOnly = 0 OR i.IsActive = 1)
ORDER BY i.DisplayOrder, i.AdjustItemCode;", r => new TaxAdjustItem
    {
        AdjustItemCode = Database.GetString(r, "AdjustItemCode"),
        ItemName = Database.GetString(r, "ItemName"),
        AdjustType = Database.GetString(r, "AdjustType"),
        Disposition = Database.GetString(r, "Disposition"),
        Description = Database.GetStringOrNull(r, "Description"),
        SourceAccount = Database.GetStringOrNull(r, "SourceAccount"),
        SourceAccountName = Database.GetStringOrNull(r, "SourceAccountName"),
        IsBuiltIn = Database.GetBool(r, "IsBuiltIn"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    }, ("@ActiveOnly", activeOnly));

    /// <summary>年度ごとに入力した加算・減算額。</summary>
    public Dictionary<string, decimal> GetAdjustments(int fiscalYear)
    {
        var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, amount) in _db.Query(
            "SELECT AdjustItemCode, Amount FROM dbo.t_tax_adjustment WHERE FiscalYear = @Y;",
            r => (r.GetString(0), r.GetDecimal(1)), ("@Y", fiscalYear)))
        {
            dict[code] = amount;
        }
        return dict;
    }

    public void SaveAdjustments(User actor, int fiscalYear, IEnumerable<(string Code, decimal Amount)> values)
    {
        RequireAccounting(actor);

        var list = values.ToList();

        _db.InTransaction((con, tx) =>
        {
            foreach (var (code, amount) in list)
            {
                if (amount == 0m)
                {
                    Database.Execute(con, tx,
                        "DELETE FROM dbo.t_tax_adjustment WHERE FiscalYear = @Y AND AdjustItemCode = @C;",
                        ("@Y", fiscalYear), ("@C", code));
                    continue;
                }

                Database.Execute(con, tx, @"
UPDATE dbo.t_tax_adjustment
SET Amount = @A, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @U
WHERE FiscalYear = @Y AND AdjustItemCode = @C;
IF @@ROWCOUNT = 0
    INSERT INTO dbo.t_tax_adjustment (FiscalYear, AdjustItemCode, Amount, UpdatedByUserId)
    VALUES (@Y, @C, @A, @U);",
                    ("@Y", fiscalYear), ("@C", code), ("@A", amount), ("@U", actor.UserId));
            }

            AuditService.Log(con, tx, actor, "TAX_ADJUSTMENT_SAVED", "TAX", fiscalYear.ToString(),
                $"別表四の加算・減算 {list.Count(v => v.Amount != 0m)} 件");
        });
    }

    /// <summary>
    /// 法人税の申告内容を計算する。
    ///
    /// 別表四で当期利益から所得金額を導き、所得に税率を適用して法人税額を求める。
    /// 中小法人の場合、年800万円以下の部分に軽減税率を使う。
    /// </summary>
    public CorporateTaxReturn CalculateCorporateTax(int fiscalYear)
    {
        var config = _master.LoadConfig();
        var year = _master.GetFiscalYear(fiscalYear);

        var result = new CorporateTaxReturn
        {
            FiscalYear = fiscalYear,
            PeriodFrom = year?.StartDate ?? new DateTime(fiscalYear, 4, 1),
            PeriodTo = year?.EndDate ?? new DateTime(fiscalYear + 1, 3, 31),
            IsSmallCompany = Get(config, "CORP_TAX_IS_SMALL", "1") == "1",
            LowRate = ParseDecimal(Get(config, "CORP_TAX_RATE_LOW", "15.0"), 15.0m),
            HighRate = ParseDecimal(Get(config, "CORP_TAX_RATE_HIGH", "23.2"), 23.2m),
            LocalRate = ParseDecimal(Get(config, "CORP_TAX_LOCAL_RATE", "10.3"), 10.3m),
        };

        /*--- 当期利益 ---*/
        result.NetIncome = decimal.Round(_report.GetNetIncome(fiscalYear, 13), 0, MidpointRounding.AwayFromZero);

        /*--- 別表四 ---*/
        var items = ListAdjustItems();
        var amounts = GetAdjustments(fiscalYear);
        var suggestions = GetSuggestedAmounts(fiscalYear, items);

        var rows = result.Schedule4;
        rows.Add(new Schedule4Row
        {
            BoxNo = "1", ItemName = "当期利益又は当期欠損の額",
            Amount = result.NetIncome, IsTotal = true,
            Remarks = "損益計算書の当期純利益",
        });

        rows.Add(new Schedule4Row { ItemName = "加算", IsTotal = true });
        foreach (var item in items.Where(i => i.AdjustType == TaxCodes.AdjustAdd))
        {
            rows.Add(new Schedule4Row
            {
                ItemName = "　" + item.ItemName,
                AdjustItemCode = item.AdjustItemCode,
                AdjustType = item.AdjustType,
                Disposition = item.Disposition,
                Amount = amounts.TryGetValue(item.AdjustItemCode, out var a) ? a : 0m,
                SuggestedAmount = suggestions.TryGetValue(item.AdjustItemCode, out var sug) ? sug : null,
                IsEditable = true,
                Remarks = item.Description,
            });
        }

        result.TotalAdditions = rows.Where(r => r.AdjustType == TaxCodes.AdjustAdd).Sum(r => r.Amount);
        rows.Add(new Schedule4Row { BoxNo = "11", ItemName = "小計 (加算)", Amount = result.TotalAdditions, IsTotal = true });

        rows.Add(new Schedule4Row { ItemName = "減算", IsTotal = true });
        foreach (var item in items.Where(i => i.AdjustType == TaxCodes.AdjustSubtract))
        {
            rows.Add(new Schedule4Row
            {
                ItemName = "　" + item.ItemName,
                AdjustItemCode = item.AdjustItemCode,
                AdjustType = item.AdjustType,
                Disposition = item.Disposition,
                Amount = amounts.TryGetValue(item.AdjustItemCode, out var a) ? a : 0m,
                SuggestedAmount = suggestions.TryGetValue(item.AdjustItemCode, out var sug) ? sug : null,
                IsEditable = true,
                Remarks = item.Description,
            });
        }

        result.TotalSubtractions = rows.Where(r => r.AdjustType == TaxCodes.AdjustSubtract).Sum(r => r.Amount);
        rows.Add(new Schedule4Row { BoxNo = "21", ItemName = "小計 (減算)", Amount = result.TotalSubtractions, IsTotal = true });

        result.TaxableIncome = result.NetIncome + result.TotalAdditions - result.TotalSubtractions;
        rows.Add(new Schedule4Row
        {
            BoxNo = "52", ItemName = "所得金額又は欠損金額",
            Amount = result.TaxableIncome, IsTotal = true,
        });

        /*--- 税額計算 ---*/
        result.RoundedIncome = result.TaxableIncome <= 0m ? 0m : FloorTo(result.TaxableIncome, 1000m);

        const decimal LowBracketLimit = 8_000_000m;
        var lowBase = result.IsSmallCompany ? Math.Min(result.RoundedIncome, LowBracketLimit) : 0m;
        var highBase = result.RoundedIncome - lowBase;

        result.LowBracketTax = Math.Floor(lowBase * result.LowRate / 100m);
        result.HighBracketTax = Math.Floor(highBase * result.HighRate / 100m);
        result.CorporateTax = FloorTo(result.LowBracketTax + result.HighBracketTax, 100m);
        result.LocalCorporateTax = FloorTo(result.CorporateTax * result.LocalRate / 100m, 100m);
        result.TotalTaxDue = result.CorporateTax + result.LocalCorporateTax;

        var calc = result.TaxCalculation;
        calc.Add(new TaxReturnLine("1", "所得金額 (千円未満切捨)", result.RoundedIncome, isTotal: true));

        if (result.IsSmallCompany)
        {
            calc.Add(new TaxReturnLine(null, $"　年800万円以下の部分 {lowBase:N0} 円 × {result.LowRate:0.#}%", result.LowBracketTax));
            calc.Add(new TaxReturnLine(null, $"　年800万円超の部分 {highBase:N0} 円 × {result.HighRate:0.#}%", result.HighBracketTax));
        }
        else
        {
            calc.Add(new TaxReturnLine(null, $"　所得金額 {result.RoundedIncome:N0} 円 × {result.HighRate:0.#}%", result.HighBracketTax));
        }

        calc.Add(new TaxReturnLine("2", "法人税額 (百円未満切捨)", result.CorporateTax, isTotal: true));
        calc.Add(new TaxReturnLine("3", $"地方法人税額 (法人税額 × {result.LocalRate:0.#}%)", result.LocalCorporateTax, isTotal: true));
        calc.Add(new TaxReturnLine("4", "納付すべき法人税等の合計", result.TotalTaxDue, isTotal: true));

        if (result.TaxableIncome <= 0m)
        {
            calc.Add(new TaxReturnLine(null, "所得金額が 0 以下のため、法人税額は 0 円です (欠損金の繰越控除は別途)", 0m,
                category: "NOTE"));
        }

        return result;
    }

    /// <summary>集計元の勘定科目がある項目について、当期の残高を参考値として提示する。</summary>
    private Dictionary<string, decimal> GetSuggestedAmounts(int fiscalYear, List<TaxAdjustItem> items)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        var codes = items.Where(i => i.SourceAccount is not null)
            .Select(i => i.SourceAccount!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 0) return result;

        var balances = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _report.GetTrialBalance(fiscalYear, 1, 13))
        {
            balances[row.AccountCode] = row.BalanceDebit - row.BalanceCredit;
        }

        foreach (var item in items.Where(i => i.SourceAccount is not null))
        {
            if (balances.TryGetValue(item.SourceAccount!, out var v))
                result[item.AdjustItemCode] = decimal.Round(Math.Abs(v), 0, MidpointRounding.AwayFromZero);
        }

        return result;
    }

    /*================================================================
     * 申告書の保存
     *==============================================================*/

    private const string ReturnSelect = @"
SELECT r.TaxReturnId, r.FiscalYear, r.ReturnType, r.TaxMethod, r.PeriodFrom, r.PeriodTo,
       r.TaxableBase, r.NationalTax, r.LocalTax, r.TotalTax, r.Status, r.FixedAt,
       r.FixedByUserId, fu.UserName AS FixedByName, r.Remarks, r.CreatedAt, r.CreatedByUserId
FROM dbo.t_tax_return r
LEFT JOIN dbo.m_user fu ON fu.UserId = r.FixedByUserId";

    private static TaxReturn MapReturn(SqlDataReader r) => new()
    {
        TaxReturnId = Database.GetInt(r, "TaxReturnId"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        ReturnType = Database.GetString(r, "ReturnType"),
        TaxMethod = Database.GetStringOrNull(r, "TaxMethod"),
        PeriodFrom = Database.GetDate(r, "PeriodFrom"),
        PeriodTo = Database.GetDate(r, "PeriodTo"),
        TaxableBase = Database.GetDecimal(r, "TaxableBase"),
        NationalTax = Database.GetDecimal(r, "NationalTax"),
        LocalTax = Database.GetDecimal(r, "LocalTax"),
        TotalTax = Database.GetDecimal(r, "TotalTax"),
        Status = Database.GetString(r, "Status"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        FixedByName = Database.GetStringOrNull(r, "FixedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
    };

    public List<TaxReturn> ListReturns(int? fiscalYear = null) => _db.Query(ReturnSelect + @"
WHERE (@Year IS NULL OR r.FiscalYear = @Year)
ORDER BY r.FiscalYear DESC, r.ReturnType;", MapReturn, ("@Year", fiscalYear));

    public TaxReturn? GetReturn(int fiscalYear, string returnType)
    {
        var ret = _db.QueryFirst(ReturnSelect + " WHERE r.FiscalYear = @Y AND r.ReturnType = @T;",
            MapReturn, ("@Y", fiscalYear), ("@T", returnType));
        if (ret is null) return null;

        ret.Lines = _db.Query(@"
SELECT TaxReturnLineId, TaxReturnId, [LineNo], BoxNo, ItemName, Amount, SubAmount, Category, IsTotal, Remarks
FROM dbo.t_tax_return_line WHERE TaxReturnId = @Id ORDER BY [LineNo];", r => new TaxReturnLine
        {
            TaxReturnLineId = Database.GetInt(r, "TaxReturnLineId"),
            TaxReturnId = Database.GetInt(r, "TaxReturnId"),
            LineNo = Database.GetInt(r, "LineNo"),
            BoxNo = Database.GetStringOrNull(r, "BoxNo"),
            ItemName = Database.GetString(r, "ItemName"),
            Amount = Database.GetDecimal(r, "Amount"),
            SubAmount = Database.GetDecimalOrNull(r, "SubAmount"),
            Category = Database.GetStringOrNull(r, "Category"),
            IsTotal = Database.GetBool(r, "IsTotal"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", ret.TaxReturnId));

        return ret;
    }

    /// <summary>消費税の申告内容を保存する。確定した申告は上書きできない。</summary>
    public int SaveConsumptionTaxReturn(User actor, ConsumptionTaxReturn calc, bool fix, string? remarks)
    {
        RequireAccounting(actor);

        return SaveReturn(actor, new TaxReturn
        {
            FiscalYear = calc.FiscalYear,
            ReturnType = TaxCodes.ReturnConsumption,
            TaxMethod = calc.Method,
            PeriodFrom = calc.PeriodFrom,
            PeriodTo = calc.PeriodTo,
            TaxableBase = calc.TaxableBase,
            NationalTax = calc.NationalTaxDue,
            LocalTax = calc.LocalTaxDue,
            TotalTax = calc.TotalTaxDue,
            Remarks = remarks,
        }, calc.Lines, fix);
    }

    /// <summary>法人税の申告内容を保存する。</summary>
    public int SaveCorporateTaxReturn(User actor, CorporateTaxReturn calc, bool fix, string? remarks)
    {
        RequireAccounting(actor);

        var lines = new List<TaxReturnLine>();

        foreach (var r in calc.Schedule4)
        {
            lines.Add(new TaxReturnLine(r.BoxNo, r.ItemName, r.Amount, r.IsTotal, "SCHEDULE4", r.DispositionName));
        }
        foreach (var l in calc.TaxCalculation)
        {
            lines.Add(new TaxReturnLine(l.BoxNo, l.ItemName, l.Amount, l.IsTotal, "TAX", l.Remarks));
        }

        return SaveReturn(actor, new TaxReturn
        {
            FiscalYear = calc.FiscalYear,
            ReturnType = TaxCodes.ReturnCorporate,
            PeriodFrom = calc.PeriodFrom,
            PeriodTo = calc.PeriodTo,
            TaxableBase = calc.RoundedIncome,
            NationalTax = calc.CorporateTax,
            LocalTax = calc.LocalCorporateTax,
            TotalTax = calc.TotalTaxDue,
            Remarks = remarks,
        }, lines, fix);
    }

    private int SaveReturn(User actor, TaxReturn ret, List<TaxReturnLine> lines, bool fix)
    {
        return _db.InTransaction((con, tx) =>
        {
            var existing = Database.QueryFirst(con, tx,
                "SELECT TaxReturnId, Status FROM dbo.t_tax_return WITH (UPDLOCK) WHERE FiscalYear = @Y AND ReturnType = @T;",
                r => new { Id = r.GetInt32(0), Status = r.GetString(1) },
                ("@Y", ret.FiscalYear), ("@T", ret.ReturnType));

            if (existing is { Status: TaxCodes.ReturnFixed })
                throw new BusinessException("確定済みの申告書です。作り直す場合は先に確定を解除してください。");

            int id;
            var status = fix ? TaxCodes.ReturnFixed : TaxCodes.ReturnDraft;

            if (existing is null)
            {
                id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_tax_return
 (FiscalYear, ReturnType, TaxMethod, PeriodFrom, PeriodTo, TaxableBase, NationalTax, LocalTax,
  TotalTax, Status, FixedAt, FixedByUserId, Remarks, CreatedByUserId)
OUTPUT INSERTED.TaxReturnId
VALUES (@Y, @T, @M, @From, @To, @Base, @Nat, @Local, @Total, @Status, @FixedAt, @FixedBy, @Remarks, @User);",
                    ReturnParams(ret, status, fix, actor)));
            }
            else
            {
                id = existing.Id;
                Database.Execute(con, tx, @"
UPDATE dbo.t_tax_return
SET TaxMethod = @M, PeriodFrom = @From, PeriodTo = @To, TaxableBase = @Base,
    NationalTax = @Nat, LocalTax = @Local, TotalTax = @Total, Status = @Status,
    FixedAt = @FixedAt, FixedByUserId = @FixedBy, Remarks = @Remarks
WHERE FiscalYear = @Y AND ReturnType = @T;", ReturnParams(ret, status, fix, actor));

                Database.Execute(con, tx, "DELETE FROM dbo.t_tax_return_line WHERE TaxReturnId = @Id;", ("@Id", id));
            }

            var no = 1;
            foreach (var l in lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_tax_return_line (TaxReturnId, [LineNo], BoxNo, ItemName, Amount, SubAmount, Category, IsTotal, Remarks)
VALUES (@Id, @No, @Box, @Name, @Amount, @Sub, @Cat, @Total, @Remarks);",
                    ("@Id", id), ("@No", no++), ("@Box", l.BoxNo), ("@Name", Shorten(l.ItemName, 80)),
                    ("@Amount", decimal.Round(l.Amount, 0, MidpointRounding.AwayFromZero)),
                    ("@Sub", l.SubAmount), ("@Cat", l.Category), ("@Total", l.IsTotal),
                    ("@Remarks", Shorten(l.Remarks, 300)));
            }

            AuditService.Log(con, tx, actor, fix ? "TAX_RETURN_FIXED" : "TAX_RETURN_SAVED",
                "TAX", id.ToString(),
                $"{TaxCodes.ReturnTypeName(ret.ReturnType)} {ret.FiscalYear}年度 / 納付税額 {ret.TotalTax:N0}円");

            return id;
        });
    }

    private static (string, object?)[] ReturnParams(TaxReturn r, string status, bool fix, User actor) => new (string, object?)[]
    {
        ("@Y", r.FiscalYear), ("@T", r.ReturnType), ("@M", r.TaxMethod),
        ("@From", r.PeriodFrom.Date), ("@To", r.PeriodTo.Date),
        ("@Base", r.TaxableBase), ("@Nat", r.NationalTax), ("@Local", r.LocalTax), ("@Total", r.TotalTax),
        ("@Status", status), ("@FixedAt", fix ? DateTime.Now : null), ("@FixedBy", fix ? actor.UserId : null),
        ("@Remarks", r.Remarks), ("@User", actor.UserId),
    };

    /// <summary>確定を解除して、申告内容を作り直せるようにする。</summary>
    public void UnfixReturn(User actor, int fiscalYear, string returnType, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("確定を解除する理由を入力してください。");

        var n = _db.Execute(@"
UPDATE dbo.t_tax_return
SET Status = @Draft, FixedAt = NULL, FixedByUserId = NULL,
    Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500)
WHERE FiscalYear = @Y AND ReturnType = @T AND Status = @Fixed;",
            ("@Y", fiscalYear), ("@T", returnType), ("@Draft", TaxCodes.ReturnDraft),
            ("@Fixed", TaxCodes.ReturnFixed), ("@Reason", $"確定解除 : {reason.Trim()}"));

        if (n == 0) throw new BusinessException("確定済みの申告書が見つかりません。");

        _audit.Log(actor, "TAX_RETURN_UNFIXED", "TAX", $"{fiscalYear}/{returnType}", reason.Trim());
    }

    /*================================================================
     * ヘルパー
     *==============================================================*/

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("税務申告を操作する権限がありません。経理担当者に依頼してください。");
    }

    /// <summary>指定の単位で切り捨てる (千円未満切捨など)。負数は 0 に丸める。</summary>
    public static decimal FloorTo(decimal value, decimal unit)
    {
        if (value <= 0m) return 0m;
        return Math.Floor(value / unit) * unit;
    }

    private static string Get(Dictionary<string, string> config, string key, string fallback) =>
        config.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    private static int ParseInt(string s, int fallback) => int.TryParse(s, out var v) ? v : fallback;

    private static decimal ParseDecimal(string s, decimal fallback) => decimal.TryParse(s, out var v) ? v : fallback;

    private static string? Shorten(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
