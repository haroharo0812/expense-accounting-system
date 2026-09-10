using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>自分が承認すべき申請 (経費精算・稟議など) の一覧。</summary>
public sealed class ApprovalInboxView : ViewBase
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };

    private readonly DataGridView _expenseGrid = Ui.Grid();
    private readonly DataGridView _generalGrid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly TabPage _expensePage = new("経費精算") { BackColor = Ui.Surface, Padding = new Padding(10) };
    private readonly TabPage _generalPage = new("稟議・その他の申請") { BackColor = Ui.Surface, Padding = new Padding(10) };

    private List<ApprovalInboxItem> _expenseItems = new();
    private List<ApprovalInboxItem> _generalItems = new();

    public ApprovalInboxView(Session session) : base(session)
    {
        var header = Ui.PageHeader("承認待ち",
            "自分が承認すべき申請の一覧です。行をダブルクリックすると内容を確認できます。");

        BuildGrid(_expenseGrid);
        BuildGrid(_generalGrid);
        _expenseGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenExpense(); };
        _generalGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenGeneral(); };

        var expenseCard = Ui.Card();
        expenseCard.Dock = DockStyle.Fill;
        expenseCard.Controls.Add(_expenseGrid);
        _expensePage.Controls.Add(expenseCard);

        var generalCard = Ui.Card();
        generalCard.Dock = DockStyle.Fill;
        generalCard.Controls.Add(_generalGrid);
        _generalPage.Controls.Add(generalCard);

        _tabs.TabPages.Add(_expensePage);
        _tabs.TabPages.Add(_generalPage);
        _tabs.SelectedIndexChanged += (_, _) => UpdateSummary();

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var detail = Ui.PrimaryButton("内容を確認して承認", 160);
        detail.Click += (_, _) => OpenCurrent();

        var bulk = Ui.NormalButton("まとめて承認", 120);
        bulk.Click += (_, _) => BulkApprove();

        var refresh = Ui.NormalButton("再読込", 90);
        refresh.Click += (_, _) => ReloadData();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { detail, bulk, refresh });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 360, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(_tabs);
        Controls.Add(bottom);
        Controls.Add(header);
    }

    private static void BuildGrid(DataGridView g)
    {
        g.MultiSelect = true;
        g.Columns.AddRange(
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("RequestDate", "申請日", 90),
            Ui.Col("Applicant", "申請者", 100),
            Ui.Col("Dept", "部門", 100),
            Ui.Col("Title", "件名", 300),
            Ui.MoneyCol("TotalAmount", "金額", 120),
            Ui.Col("StepName", "承認ステップ", 130),
            Ui.Col("SubmittedAt", "申請日時", 130),
            Ui.Col("Elapsed", "経過日数", 80, rightAlign: true));
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        var user = Session.CurrentUser;

        _expenseItems = Session.Expense.GetApprovalInbox(user);
        _generalItems = Session.General.GetApprovalInbox(user);

        Fill(_expenseGrid, _expenseItems);
        Fill(_generalGrid, _generalItems);

        _expensePage.Text = _expenseItems.Count == 0 ? "経費精算" : $"経費精算 ({_expenseItems.Count})";
        _generalPage.Text = _generalItems.Count == 0 ? "稟議・その他の申請" : $"稟議・その他の申請 ({_generalItems.Count})";

        UpdateSummary();
    }

    private static void Fill(DataGridView grid, List<ApprovalInboxItem> items)
    {
        grid.Rows.Clear();
        foreach (var a in items)
        {
            var i = grid.Rows.Add(
                a.RequestNo, a.RequestDate.ToString("yyyy/MM/dd"), a.ApplicantName, a.DeptName,
                a.Title, a.TotalAmount, a.StepName,
                a.SubmittedAt?.ToString("yyyy/MM/dd HH:mm") ?? "", a.ElapsedDays + " 日");
            grid.Rows[i].Tag = a.RequestId;

            if (a.ElapsedDays >= 5) grid.Rows[i].Cells["Elapsed"].Style.ForeColor = Ui.Danger;
        }
    }

    private bool IsExpenseTab => _tabs.SelectedTab == _expensePage;
    private DataGridView CurrentGrid => IsExpenseTab ? _expenseGrid : _generalGrid;
    private List<ApprovalInboxItem> CurrentItems => IsExpenseTab ? _expenseItems : _generalItems;

    private void UpdateSummary()
    {
        var items = CurrentItems;
        var total = _expenseItems.Count + _generalItems.Count;

        _summary.Text = total == 0
            ? "承認待ちの申請はありません。"
            : $"表示中 {items.Count} 件 (合計 {items.Sum(a => a.TotalAmount):N0} 円)   全体 {total} 件";
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void OpenCurrent()
    {
        if (IsExpenseTab) OpenExpense();
        else OpenGeneral();
    }

    private void OpenExpense()
    {
        if (_expenseGrid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の申請を選択してください。");
            return;
        }

        Run(() =>
        {
            using var f = new ExpenseDetailForm(Session, id);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void OpenGeneral()
    {
        if (_generalGrid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の申請を選択してください。");
            return;
        }

        Run(() =>
        {
            using var f = new GeneralRequestDetailForm(Session, id);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void BulkApprove()
    {
        var grid = CurrentGrid;
        var items = CurrentItems;
        var isExpense = IsExpenseTab;

        var ids = grid.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Tag)
            .OfType<int>()
            .ToList();

        if (ids.Count == 0)
        {
            Ui.Warn(this, "承認する申請を選択してください。(Ctrl キーで複数選択できます)");
            return;
        }

        var targets = items.Where(i => ids.Contains(i.RequestId)).ToList();
        var total = targets.Sum(t => t.TotalAmount);

        var list = string.Join("\n", targets.Take(10).Select(t => $"・{t.RequestNo} {t.Title} {t.TotalAmount:N0}円"));
        if (targets.Count > 10) list += $"\n… 他 {targets.Count - 10} 件";

        using var dlg = new CommentForm("まとめて承認",
            $"次の {targets.Count} 件 (合計 {total:N0} 円) を承認します。\n\n{list}",
            required: false, okText: "承認する");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var ok = 0;
        var errors = new List<string>();

        Ui.Busy(this, () =>
        {
            foreach (var id in ids)
            {
                try
                {
                    if (isExpense) Session.Expense.Approve(Session.CurrentUser, id, dlg.Comment);
                    else Session.General.Approve(Session.CurrentUser, id, dlg.Comment);
                    ok++;
                }
                catch (Exception ex)
                {
                    var item = items.FirstOrDefault(i => i.RequestId == id);
                    errors.Add($"{item?.RequestNo ?? id.ToString()} : {ex.Message}");
                }
            }
        });

        ReloadData();

        if (errors.Count == 0)
            Ui.Info(this, $"{ok} 件を承認しました。");
        else
            Ui.Warn(this, $"{ok} 件を承認しました。\n\n次の申請は承認できませんでした。\n" + string.Join("\n", errors));
    }
}
