using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>締め処理の事前チェック結果。</summary>
public sealed class ClosingCheck
{
    public ClosingCheck(bool isBlocking, string title, string detail)
    {
        IsBlocking = isBlocking;
        Title = title;
        Detail = detail;
    }

    /// <summary>true=締められない / false=注意喚起のみ。</summary>
    public bool IsBlocking { get; }
    public string Title { get; }
    public string Detail { get; }
    public string Level => IsBlocking ? "要対応" : "確認";
}

/// <summary>月次締め・決算・繰越処理。</summary>
public sealed class ClosingService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly ReportService _report;

    public ClosingService(Database db, AuditService audit, MasterService master, ReportService report)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _report = report;
    }

    /*================================================================
     * 月次締め
     *==============================================================*/

    /// <summary>月次締めの事前チェック。</summary>
    public List<ClosingCheck> CheckMonthlyClosing(int fiscalYear, int periodNo)
    {
        var checks = new List<ClosingCheck>();

        var period = _master.GetPeriod(fiscalYear, periodNo);
        if (period is null)
        {
            checks.Add(new ClosingCheck(true, "会計期間", $"{fiscalYear}年度 第{periodNo}期間が存在しません。"));
            return checks;
        }

        if (period.IsClosed)
            checks.Add(new ClosingCheck(true, "会計期間", $"{period.DisplayName} は既に締め済みです。"));

        var year = _master.GetFiscalYear(fiscalYear);
        if (year is { Status: Codes.YearClosed })
            checks.Add(new ClosingCheck(true, "会計年度", $"{fiscalYear}年度は決算確定済みです。"));

        var openPrior = _db.Query(@"
SELECT PeriodNo FROM dbo.m_fiscal_period
WHERE FiscalYear = @Y AND PeriodNo < @P AND Status = @Open
ORDER BY PeriodNo;", r => r.GetInt32(0),
            ("@Y", fiscalYear), ("@P", periodNo), ("@Open", Codes.PeriodOpen));

        if (openPrior.Count > 0)
            checks.Add(new ClosingCheck(true, "前月以前の締め",
                $"先に第{string.Join("・", openPrior)}期間を締めてください。"));

        var draftJournals = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_journal
WHERE FiscalYear = @Y AND PeriodNo = @P AND Status = @Draft;",
            ("@Y", fiscalYear), ("@P", periodNo), ("@Draft", Codes.JnlDraft)));

        if (draftJournals > 0)
            checks.Add(new ClosingCheck(true, "未転記の仕訳",
                $"未転記の仕訳が {draftJournals} 件あります。転記または削除してください。"));

        var pendingExpense = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_expense_request
WHERE RequestDate BETWEEN @From AND @To AND Status IN (@Pending, @Returned);",
            ("@From", period.StartDate), ("@To", period.EndDate),
            ("@Pending", Codes.ReqPending), ("@Returned", Codes.ReqReturned)));

        if (pendingExpense > 0)
            checks.Add(new ClosingCheck(false, "承認途中の経費申請",
                $"承認待ち・差戻し中の経費申請が {pendingExpense} 件あります。締め後は当月付けで仕訳できません。"));

        var unjournalized = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_expense_request
WHERE RequestDate BETWEEN @From AND @To AND Status = @Approved AND JournalId IS NULL;",
            ("@From", period.StartDate), ("@To", period.EndDate), ("@Approved", Codes.ReqApproved)));

        if (unjournalized > 0)
            checks.Add(new ClosingCheck(true, "仕訳未起票の経費申請",
                $"承認済みで未起票の経費申請が {unjournalized} 件あります。仕訳起票を済ませてください。"));

        var tb = _report.GetTrialBalance(fiscalYear, 1, periodNo);
        var dr = tb.Sum(x => x.TotalDebit);
        var cr = tb.Sum(x => x.TotalCredit);
        if (dr != cr)
            checks.Add(new ClosingCheck(true, "貸借不一致",
                $"試算表の借方合計 {dr:N0} 円と貸方合計 {cr:N0} 円が一致していません。"));
        else
            checks.Add(new ClosingCheck(false, "貸借一致", $"借方・貸方とも {dr:N0} 円で一致しています。"));

        return checks;
    }

    /// <summary>月次締めを実行する。</summary>
    public void CloseMonthly(User actor, int fiscalYear, int periodNo)
    {
        RequireAccounting(actor);

        var blocking = CheckMonthlyClosing(fiscalYear, periodNo).Where(c => c.IsBlocking).ToList();
        if (blocking.Count > 0)
            throw new BusinessException("月次締めができません。\n\n" +
                string.Join("\n", blocking.Select(c => $"・{c.Title} : {c.Detail}")));

        _db.Execute(@"
UPDATE dbo.m_fiscal_period
SET Status = @Closed, ClosedAt = SYSDATETIME(), ClosedByUserId = @User
WHERE FiscalYear = @Y AND PeriodNo = @P;",
            ("@Closed", Codes.PeriodClosed), ("@User", actor.UserId),
            ("@Y", fiscalYear), ("@P", periodNo));

        _audit.Log(actor, "PERIOD_CLOSED", "PERIOD", $"{fiscalYear}-{periodNo}");
    }

    /// <summary>月次締めを取り消す。後続の期間が締まっている場合は不可。</summary>
    public void ReopenMonthly(User actor, int fiscalYear, int periodNo, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("締め解除の理由を入力してください。");

        var year = _master.GetFiscalYear(fiscalYear);
        if (year is { Status: Codes.YearClosed })
            throw new BusinessException($"{fiscalYear}年度は決算確定済みのため、締め解除できません。");

        var laterClosed = _db.Query(@"
SELECT PeriodNo FROM dbo.m_fiscal_period
WHERE FiscalYear = @Y AND PeriodNo > @P AND Status = @Closed
ORDER BY PeriodNo;", r => r.GetInt32(0),
            ("@Y", fiscalYear), ("@P", periodNo), ("@Closed", Codes.PeriodClosed));

        if (laterClosed.Count > 0)
            throw new BusinessException($"第{string.Join("・", laterClosed)}期間が締め済みです。新しい期間から順に解除してください。");

        _db.Execute(@"
UPDATE dbo.m_fiscal_period
SET Status = @Open, ClosedAt = NULL, ClosedByUserId = NULL
WHERE FiscalYear = @Y AND PeriodNo = @P;",
            ("@Open", Codes.PeriodOpen), ("@Y", fiscalYear), ("@P", periodNo));

        _audit.Log(actor, "PERIOD_REOPENED", "PERIOD", $"{fiscalYear}-{periodNo}", reason);
    }

    /*================================================================
     * 決算
     *==============================================================*/

    /// <summary>決算確定の事前チェック。</summary>
    public List<ClosingCheck> CheckYearClosing(int fiscalYear)
    {
        var checks = new List<ClosingCheck>();

        var year = _master.GetFiscalYear(fiscalYear);
        if (year is null)
        {
            checks.Add(new ClosingCheck(true, "会計年度", $"{fiscalYear}年度が存在しません。"));
            return checks;
        }

        if (year.Status == Codes.YearClosed)
            checks.Add(new ClosingCheck(true, "会計年度", $"{fiscalYear}年度は既に決算確定済みです。"));

        var openPeriods = _db.Query(@"
SELECT PeriodNo FROM dbo.m_fiscal_period
WHERE FiscalYear = @Y AND PeriodNo <= 12 AND Status = @Open
ORDER BY PeriodNo;", r => r.GetInt32(0), ("@Y", fiscalYear), ("@Open", Codes.PeriodOpen));

        if (openPeriods.Count > 0)
            checks.Add(new ClosingCheck(true, "月次締め",
                $"第{string.Join("・", openPeriods)}期間が未締めです。すべての月次締めを完了してください。"));

        var draft = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_journal WHERE FiscalYear = @Y AND Status = @Draft;",
            ("@Y", fiscalYear), ("@Draft", Codes.JnlDraft)));
        if (draft > 0)
            checks.Add(new ClosingCheck(true, "未転記の仕訳", $"未転記の仕訳が {draft} 件あります。"));

        var alreadyTransferred = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_journal WHERE FiscalYear = @Y AND JournalType = @Transfer AND Status = @Posted;",
            ("@Y", fiscalYear), ("@Transfer", Codes.JnlTransfer), ("@Posted", Codes.JnlPosted)));
        if (alreadyTransferred > 0)
            checks.Add(new ClosingCheck(true, "損益振替", $"損益振替仕訳が既に {alreadyTransferred} 件作成されています。"));

        var netIncome = _report.GetNetIncome(fiscalYear, 13);
        checks.Add(new ClosingCheck(false, "当期純利益",
            $"{netIncome:N0} 円 ({(netIncome >= 0 ? "利益" : "損失")}) を繰越利益剰余金へ振り替えます。"));

        var tb = _report.GetTrialBalance(fiscalYear, 1, 13);
        var dr = tb.Sum(x => x.TotalDebit);
        var cr = tb.Sum(x => x.TotalCredit);
        if (dr != cr)
            checks.Add(new ClosingCheck(true, "貸借不一致", $"借方 {dr:N0} 円 / 貸方 {cr:N0} 円が一致していません。"));

        var nextYear = _master.GetFiscalYear(fiscalYear + 1);
        checks.Add(new ClosingCheck(false, "次年度",
            nextYear is null
                ? $"{fiscalYear + 1}年度は未作成です。決算確定時に自動作成します。"
                : $"{fiscalYear + 1}年度は作成済みです。期首残高を再生成します。"));

        return checks;
    }

    /// <summary>
    /// 決算を確定する。
    ///  1. 損益振替仕訳 (収益・費用 → 損益 → 繰越利益剰余金) を作成し転記する
    ///  2. 次年度を作成し、貸借対照表科目の残高を次年度の期首残高として繰り越す
    ///  3. 会計年度を CLOSED にする
    /// </summary>
    public (int TransferJournalId, int NextFiscalYear) CloseFiscalYear(User actor, int fiscalYear)
    {
        RequireAccounting(actor);

        var blocking = CheckYearClosing(fiscalYear).Where(c => c.IsBlocking).ToList();
        if (blocking.Count > 0)
            throw new BusinessException("決算確定ができません。\n\n" +
                string.Join("\n", blocking.Select(c => $"・{c.Title} : {c.Detail}")));

        var year = _master.GetFiscalYear(fiscalYear)!;

        return _db.InTransaction((con, tx) =>
        {
            var accIncomeSummary = MasterService.GetConfig(con, tx, Codes.CfgAccIncomeSummary, "9990");
            var accRetained = MasterService.GetConfig(con, tx, Codes.CfgAccRetainedEarn, "3310");

            /*--- 1. 損益振替 ---------------------------------------*/
            var plBalances = Database.Query(con, tx, @"
SELECT l.AccountCode, a.AccountName, a.AccountType,
       SUM(l.DebitAmount) - SUM(l.CreditAmount) AS RawBalance
FROM dbo.v_journal_line_ext l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE l.Status = @Posted AND l.FiscalYear = @Y
  AND l.StatementType = @Pl AND ISNULL(l.PlCategory, N'') <> N'SUMM'
  AND l.JournalType NOT IN (@Transfer, @Carry)
GROUP BY l.AccountCode, a.AccountName, a.AccountType
HAVING SUM(l.DebitAmount) - SUM(l.CreditAmount) <> 0;",
                r => new
                {
                    Code = r.GetString(0),
                    Name = r.GetString(1),
                    Type = r.GetByte(2),
                    Raw = r.GetDecimal(3),
                },
                ("@Posted", Codes.JnlPosted), ("@Y", fiscalYear), ("@Pl", Codes.StPl),
                ("@Transfer", Codes.JnlTransfer), ("@Carry", Codes.JnlCarry));

            var transfer = new Journal
            {
                JournalDate = year.EndDate,
                JournalType = Codes.JnlTransfer,
                Description = $"{fiscalYear}年度 損益振替",
                Status = Codes.JnlPosted,
                SourceType = "CLOSING",
                SourceId = fiscalYear,
            };

            decimal summaryCredit = 0m;   // 損益勘定の貸方 (＝収益)
            decimal summaryDebit = 0m;    // 損益勘定の借方 (＝費用)

            foreach (var b in plBalances.OrderBy(x => x.Code))
            {
                // 残高を反対側に計上して各科目をゼロにする
                if (b.Raw < 0m)
                {
                    // 貸方残 (収益) → 借方に振替
                    transfer.Lines.Add(new JournalLine
                    {
                        DrCr = Codes.Debit,
                        AccountCode = b.Code,
                        DeptCode = Codes.DeptCommon,
                        Amount = -b.Raw,
                        Description = $"{b.Name} 損益振替",
                    });
                    summaryCredit += -b.Raw;
                }
                else
                {
                    // 借方残 (費用) → 貸方に振替
                    transfer.Lines.Add(new JournalLine
                    {
                        DrCr = Codes.Credit,
                        AccountCode = b.Code,
                        DeptCode = Codes.DeptCommon,
                        Amount = b.Raw,
                        Description = $"{b.Name} 損益振替",
                    });
                    summaryDebit += b.Raw;
                }
            }

            if (summaryCredit > 0m)
            {
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit,
                    AccountCode = accIncomeSummary,
                    DeptCode = Codes.DeptCommon,
                    Amount = summaryCredit,
                    Description = "収益 → 損益",
                });
            }

            if (summaryDebit > 0m)
            {
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit,
                    AccountCode = accIncomeSummary,
                    DeptCode = Codes.DeptCommon,
                    Amount = summaryDebit,
                    Description = "費用 → 損益",
                });
            }

            // 損益 → 繰越利益剰余金
            var netIncome = summaryCredit - summaryDebit;
            if (netIncome > 0m)
            {
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit, AccountCode = accIncomeSummary, DeptCode = Codes.DeptCommon,
                    Amount = netIncome, Description = "当期純利益 振替",
                });
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit, AccountCode = accRetained, DeptCode = Codes.DeptCommon,
                    Amount = netIncome, Description = "当期純利益 繰越利益剰余金へ",
                });
            }
            else if (netIncome < 0m)
            {
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit, AccountCode = accIncomeSummary, DeptCode = Codes.DeptCommon,
                    Amount = -netIncome, Description = "当期純損失 振替",
                });
                transfer.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit, AccountCode = accRetained, DeptCode = Codes.DeptCommon,
                    Amount = -netIncome, Description = "当期純損失 繰越利益剰余金へ",
                });
            }

            if (transfer.Lines.Count < 2)
                throw new BusinessException("振り替える損益がありません。仕訳の登録状況を確認してください。");

            transfer.Recalculate();
            var transferId = JournalService.CreateInternal(con, tx, actor, transfer);
            Database.Execute(con, tx, @"
UPDATE dbo.t_journal SET Status = @Posted, PostedAt = SYSDATETIME(), PostedByUserId = @User
WHERE JournalId = @Id;",
                ("@Posted", Codes.JnlPosted), ("@User", actor.UserId), ("@Id", transferId));

            /*--- 2. 次年度の作成と期首残高の繰越 --------------------*/
            var nextYear = fiscalYear + 1;
            EnsureFiscalYear(con, tx, nextYear, year.EndDate.AddDays(1));

            var carry = Database.Query(con, tx, @"
SELECT AccountCode, DeptCode, SUM(Dr) - SUM(Cr) AS Net
FROM (
    SELECT AccountCode, DeptCode, DebitAmount AS Dr, CreditAmount AS Cr
    FROM dbo.t_opening_balance WHERE FiscalYear = @Y
    UNION ALL
    SELECT l.AccountCode, l.DeptCode, l.DebitAmount, l.CreditAmount
    FROM dbo.v_journal_line_ext l
    WHERE l.Status = @Posted AND l.FiscalYear = @Y
      AND l.StatementType = @Bs AND l.JournalType <> @Carry
) x
GROUP BY AccountCode, DeptCode
HAVING SUM(Dr) - SUM(Cr) <> 0;",
                r => new { Code = r.GetString(0), Dept = r.GetString(1), Net = r.GetDecimal(2) },
                ("@Y", fiscalYear), ("@Posted", Codes.JnlPosted),
                ("@Bs", Codes.StBs), ("@Carry", Codes.JnlCarry));

            Database.Execute(con, tx,
                "DELETE FROM dbo.t_opening_balance WHERE FiscalYear = @Y;", ("@Y", nextYear));

            foreach (var c in carry)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_balance (FiscalYear, AccountCode, DeptCode, DebitAmount, CreditAmount)
VALUES (@Y, @Acc, @Dept, @Dr, @Cr);",
                    ("@Y", nextYear), ("@Acc", c.Code), ("@Dept", c.Dept),
                    ("@Dr", c.Net > 0 ? c.Net : 0m), ("@Cr", c.Net < 0 ? -c.Net : 0m));
            }

            var carryDr = carry.Where(c => c.Net > 0).Sum(c => c.Net);
            var carryCr = carry.Where(c => c.Net < 0).Sum(c => -c.Net);
            if (carryDr != carryCr)
                throw new BusinessException(
                    $"繰越残高の貸借が一致しません (借方 {carryDr:N0} 円 / 貸方 {carryCr:N0} 円)。処理を中止しました。");

            /*--- 3. 年度・期間のクローズ ----------------------------*/
            Database.Execute(con, tx, @"
UPDATE dbo.m_fiscal_period
SET Status = @Closed, ClosedAt = SYSDATETIME(), ClosedByUserId = @User
WHERE FiscalYear = @Y AND Status = @Open;",
                ("@Closed", Codes.PeriodClosed), ("@Open", Codes.PeriodOpen),
                ("@User", actor.UserId), ("@Y", fiscalYear));

            Database.Execute(con, tx, @"
UPDATE dbo.m_fiscal_year
SET Status = @Closed, ClosedAt = SYSDATETIME(), ClosedByUserId = @User
WHERE FiscalYear = @Y;",
                ("@Closed", Codes.YearClosed), ("@User", actor.UserId), ("@Y", fiscalYear));

            Database.Execute(con, tx, @"
UPDATE dbo.m_system_config SET ConfigValue = @V, UpdatedAt = SYSDATETIME()
WHERE ConfigKey = @K;",
                ("@V", nextYear.ToString()), ("@K", Codes.CfgCurrentFiscalYear));

            AuditService.Log(con, tx, actor, "YEAR_CLOSED", "FISCAL_YEAR", fiscalYear.ToString(),
                $"当期純利益 {netIncome:N0}円 / 繰越 {carry.Count}件 / 振替仕訳ID {transferId}");

            return (transferId, nextYear);
        });
    }

    /// <summary>会計年度と12+1期間を作成する (既存ならなにもしない)。</summary>
    public static void EnsureFiscalYear(SqlConnection con, SqlTransaction tx, int fiscalYear, DateTime startDate)
    {
        var exists = Database.Scalar(con, tx,
            "SELECT 1 FROM dbo.m_fiscal_year WHERE FiscalYear = @Y;", ("@Y", fiscalYear));
        if (exists is not null) return;

        var endDate = startDate.AddYears(1).AddDays(-1);

        Database.Execute(con, tx, @"
INSERT INTO dbo.m_fiscal_year (FiscalYear, StartDate, EndDate, Status)
VALUES (@Y, @Start, @End, @Open);",
            ("@Y", fiscalYear), ("@Start", startDate.Date), ("@End", endDate.Date), ("@Open", Codes.YearOpen));

        for (var p = 1; p <= 12; p++)
        {
            var ps = startDate.AddMonths(p - 1);
            var pe = new DateTime(ps.Year, ps.Month, DateTime.DaysInMonth(ps.Year, ps.Month));
            Database.Execute(con, tx, @"
INSERT INTO dbo.m_fiscal_period (FiscalYear, PeriodNo, StartDate, EndDate, Status)
VALUES (@Y, @P, @Start, @End, @Open);",
                ("@Y", fiscalYear), ("@P", p), ("@Start", ps.Date), ("@End", pe.Date), ("@Open", Codes.PeriodOpen));
        }

        Database.Execute(con, tx, @"
INSERT INTO dbo.m_fiscal_period (FiscalYear, PeriodNo, StartDate, EndDate, Status)
VALUES (@Y, 13, @End, @End, @Open);",
            ("@Y", fiscalYear), ("@End", endDate.Date), ("@Open", Codes.PeriodOpen));
    }

    /// <summary>会計年度を手動で追加する。</summary>
    public void CreateFiscalYear(User actor, int fiscalYear, DateTime startDate)
    {
        RequireAccounting(actor);
        _db.InTransaction((con, tx) =>
        {
            EnsureFiscalYear(con, tx, fiscalYear, startDate);
            AuditService.Log(con, tx, actor, "FISCAL_YEAR_CREATED", "FISCAL_YEAR", fiscalYear.ToString());
        });
    }

    /// <summary>期首残高を手入力で登録・更新する (開始残高の初期設定用)。</summary>
    public void SaveOpeningBalances(User actor, int fiscalYear, IEnumerable<OpeningBalance> balances)
    {
        RequireAccounting(actor);

        var list = balances.Where(b => b.DebitAmount != 0m || b.CreditAmount != 0m).ToList();
        var dr = list.Sum(b => b.DebitAmount);
        var cr = list.Sum(b => b.CreditAmount);
        if (dr != cr)
            throw new BusinessException($"期首残高の貸借が一致していません (借方 {dr:N0} 円 / 貸方 {cr:N0} 円)。");

        var year = _master.GetFiscalYear(fiscalYear)
            ?? throw new BusinessException($"{fiscalYear}年度が存在しません。");
        if (year.IsClosed)
            throw new BusinessException($"{fiscalYear}年度は決算確定済みのため変更できません。");

        _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, "DELETE FROM dbo.t_opening_balance WHERE FiscalYear = @Y;", ("@Y", fiscalYear));
            foreach (var b in list)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_balance (FiscalYear, AccountCode, DeptCode, DebitAmount, CreditAmount)
VALUES (@Y, @Acc, @Dept, @Dr, @Cr);",
                    ("@Y", fiscalYear), ("@Acc", b.AccountCode),
                    ("@Dept", string.IsNullOrWhiteSpace(b.DeptCode) ? Codes.DeptCommon : b.DeptCode),
                    ("@Dr", b.DebitAmount), ("@Cr", b.CreditAmount));
            }
            AuditService.Log(con, tx, actor, "OPENING_BALANCE_SAVED", "FISCAL_YEAR", fiscalYear.ToString(),
                $"{list.Count}件 / 借方 {dr:N0}円");
        });
    }

    public List<OpeningBalance> GetOpeningBalances(int fiscalYear)
    {
        return _db.Query(@"
SELECT o.FiscalYear, o.AccountCode, a.AccountName, o.DeptCode, o.DebitAmount, o.CreditAmount
FROM dbo.t_opening_balance o
INNER JOIN dbo.m_account a ON a.AccountCode = o.AccountCode
WHERE o.FiscalYear = @Y
ORDER BY a.DisplayOrder, o.AccountCode, o.DeptCode;", r => new OpeningBalance
        {
            FiscalYear = Database.GetInt(r, "FiscalYear"),
            AccountCode = Database.GetString(r, "AccountCode"),
            AccountName = Database.GetStringOrNull(r, "AccountName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DebitAmount = Database.GetDecimal(r, "DebitAmount"),
            CreditAmount = Database.GetDecimal(r, "CreditAmount"),
        }, ("@Y", fiscalYear));
    }

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("締め処理を実行する権限がありません。経理担当者に依頼してください。");
    }
}
