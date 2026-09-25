namespace ExpenseAccounting.Web.Pages;

/// <summary>ダッシュボード (WinForms 版 DashboardView)。</summary>
[Feature(Codes.Features.Dashboard)]
public sealed class DashboardModel : KikanPageModel
{
    public sealed record Tile(string Caption, string Value, string? Sub, string Color, string? Href);

    public List<Tile> Tiles { get; } = new();
    public GridModel Recent { get; } = new("recent") { Selectable = false };
    public GridModel Approval { get; } = new("approval") { Selectable = false };

    public void OnGet()
    {
        var user = Me;
        var s = S.Report.GetDashboard(user);

        const string danger = "var(--danger)", accent = "var(--accent)", primary = "var(--primary)",
                     warning = "var(--warning)", sub = "var(--text-sub)";

        Tiles.Add(new("承認待ち (自分の対応)", s.TotalApprovalWaitingCount.ToString("N0"),
            $"経費 {s.ApprovalWaitingCount} / 稟議等 {s.GeneralApprovalWaitingCount}",
            s.TotalApprovalWaitingCount > 0 ? danger : accent, Nav(Codes.Features.Approval)));
        Tiles.Add(new("自分の経費申請 (承認中)", s.MyPendingCount.ToString("N0"), "件 が承認中", primary, Nav(Codes.Features.ExpenseList)));
        Tiles.Add(new("自分の稟議等 (承認中)", s.MyGeneralPendingCount.ToString("N0"), "件 が承認中", primary, Nav(Codes.Features.GeneralList)));
        Tiles.Add(new("差戻し", s.MyReturnedCount.ToString("N0"), "件 要修正", s.MyReturnedCount > 0 ? warning : sub, Nav(Codes.Features.ExpenseList)));
        Tiles.Add(new("下書き", (s.MyDraftCount + s.MyGeneralDraftCount).ToString("N0"), "件 未提出", sub, Nav(Codes.Features.ExpenseList)));

        if (user.IsAccountingStaff)
        {
            Tiles.Add(new("仕訳未起票 (承認済)", s.UnjournalizedCount.ToString("N0"), $"{GridModel.Yen(s.UnjournalizedAmount)} 円",
                s.UnjournalizedCount > 0 ? warning : accent, Nav(Codes.Features.AccJournalize)));
            Tiles.Add(new("未転記の仕訳", s.UnpostedJournalCount.ToString("N0"), "件",
                s.UnpostedJournalCount > 0 ? warning : accent, Nav(Codes.Features.AccJournal)));
            Tiles.Add(new("未払残高", GridModel.Yen(s.OpenPayableAmount), $"{s.OpenPayableCount} 件", primary, Nav(Codes.Features.AccPayable)));
            Tiles.Add(new("支払期日超過", s.OverduePayableCount.ToString("N0"), "件",
                s.OverduePayableCount > 0 ? danger : accent, Nav(Codes.Features.AccPayable)));
        }

        Tiles.Add(new("今月の経費申請", GridModel.Yen(s.MonthExpenseAmount), s.CurrentPeriodLabel, accent, null));

        /*--- 自分の申請 ---*/
        Recent.Col("RequestNo", "申請番号", 130).Date("RequestDate", "申請日")
              .Col("Title", "件名", 200).Money("TotalAmount", "金額").Col("Status", "状態", 90);

        foreach (var r in S.Expense.Search(new ExpenseFilter { ApplicantUserId = user.UserId }).Take(30))
        {
            var row = Recent.Add(r.RequestId, r.RequestNo, r.RequestDate, r.Title, r.TotalAmount, r.StatusName);
            row.Href = $"/Expense/Detail?id={r.RequestId}&returnUrl=%2FDashboard";
            if (r.Status == Codes.ReqReturned) row.RowClass = "text-warning";
            if (r.Status == Codes.ReqRejected) row.RowClass = "text-danger";
        }

        /*--- 承認待ち (経費精算と汎用申請をあわせて表示) ---*/
        Approval.Col("Kind", "区分", 70).Col("RequestNo", "申請番号", 130).Col("ApplicantName", "申請者", 90)
                .Col("Title", "件名", 180).Money("TotalAmount", "金額").Col("StepName", "ステップ", 100)
                .Col("Elapsed", "経過", 60, rightAlign: true);

        void AddInbox(IEnumerable<ApprovalInboxItem> items, string kind, string detailPath)
        {
            foreach (var a in items)
            {
                var row = Approval.Add($"{kind}:{a.RequestId}", kind, a.RequestNo, a.ApplicantName, a.Title, a.TotalAmount,
                    a.StepName, a.ElapsedDays + "日");
                row.Href = $"{detailPath}?id={a.RequestId}&returnUrl=%2FDashboard";
                if (a.ElapsedDays >= 5) row.RowClass = "text-danger";
            }
        }

        AddInbox(S.Expense.GetApprovalInbox(user), "経費", "/Expense/Detail");
        AddInbox(S.General.GetApprovalInbox(user), "稟議等", "/General/Detail");
    }

    /// <summary>見えている機能だけリンクにする (見えない機能のタイルは押せない)。</summary>
    private string? Nav(string key) => S.CanSee(key) ? FeatureRoutes.PathOf(key) : null;
}
