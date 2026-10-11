using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 予算入力。左に年度・部門ごとの予算、右に勘定科目 × 12 か月の明細を出す。
/// 確定すると編集できなくなり、予実対比の基準になる。
/// </summary>
public sealed class BudgetView : ViewBase
{
    private readonly DataGridView _budgets = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };

    private List<Budget> _rows = new();
    private Budget? _current;

    public BudgetView(Session session) : base(session)
    {
        _status.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        _summary.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        var header = Ui.PageHeader("予算入力",
            "年度と部門ごとに、勘定科目 × 月の予算を入力します。確定すると予実対比の基準になります。");

        var listCard = Ui.Card("予算");
        listCard.Dock = DockStyle.Left;
        listCard.Width = 420;

        _budgets.Columns.AddRange(
            Ui.Col("Year", "年度", 60, rightAlign: true),
            Ui.Col("Dept", "部門", 110),
            Ui.MoneyCol("Revenue", "収益", 110),
            Ui.MoneyCol("Expense", "費用", 110),
            Ui.Col("Status", "状態", 70));
        _budgets.SelectionChanged += (_, _) => LoadLines();
        listCard.Controls.Add(_budgets);

        var lineCard = Ui.Card("明細 (勘定科目 × 月)");
        lineCard.Dock = DockStyle.Fill;

        var cols = new List<DataGridViewTextBoxColumn>
        {
            Ui.Col("Account", "勘定科目", 150),
            Ui.Col("Behavior", "費用の性質", 90),
            Ui.MoneyCol("Total", "年間合計", 120),
        };

        for (var i = 1; i <= 12; i++) cols.Add(Ui.MoneyCol($"M{i:00}", $"{i}月目", 95));
        cols.Add(Ui.Col("Remarks", "備考", 200));

        _lines.Columns.AddRange(cols.ToArray());
        lineCard.Controls.Add(_lines);

        Controls.Add(lineCard);
        Controls.Add(listCard);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var label = Ui.Caption("年度");
        label.Location = new Point(0, 14);
        panel.Controls.Add(label);

        _year.Location = new Point(40, 10);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_year);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("予算を作成", 110);
        newBtn.Click += (_, _) => Edit(new Budget
        {
            FiscalYear = (int)(_year.SelectedItem ?? DateTime.Today.Year),
        });

        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => Edit();

        var copy = Ui.NormalButton("複製して作成", 120);
        copy.Click += (_, _) => Copy();

        var fix = Ui.NormalButton("確定", 80);
        fix.Click += (_, _) => Fix();

        var unfix = Ui.NormalButton("確定解除", 100);
        unfix.Click += (_, _) => Unfix();

        var del = Ui.NormalButton("削除", 80);
        del.Click += (_, _) => Delete();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, edit, copy, fix, unfix, del, csv });

        var right = new Panel { Dock = DockStyle.Right, Width = 500, BackColor = Ui.Surface };
        _status.Location = new Point(0, 2);
        _summary.Location = new Point(0, 22);
        right.Controls.Add(_status);
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        _bottom = bottom;
        _buttons = flow;
        _right = right;
        return bottom;
    }

    private Panel? _bottom;
    private Control? _buttons;
    private Panel? _right;

    /// <summary>
    /// 狭い画面では、状態と合計の説明をボタンの下の段へ回す
    /// (C# 版の不具合を修正: 右側に固定で置いていて、狭いとボタンと重なっていた)。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_bottom is not null && _right is not null && _buttons is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var content = Math.Max(_status.Width, _summary.Width);
            RowWrap.Stack(_bottom, _right, 500, content, _buttons, 48, 42, width);
        }
        base.OnLayout(e);
    }

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            foreach (var y in Session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y))
                _year.Items.Add(y);

            if (_year.Items.Count == 0) _year.Items.Add(DateTime.Today.Year);
            _year.SelectedIndex = 0;
        }

        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        _rows = Ui.BusyResult(this, () => Session.Budgets.ListBudgets(year));

        // 収益・費用の内訳を出すため明細まで読む (年度あたり数件なので負荷にならない)
        for (var i = 0; i < _rows.Count; i++)
            _rows[i] = Session.Budgets.Get(_rows[i].BudgetId) ?? _rows[i];

        _budgets.Rows.Clear();
        foreach (var b in _rows)
        {
            var i = _budgets.Rows.Add(b.FiscalYear, b.DeptName ?? b.DeptCode,
                b.RevenueTotal, b.ExpenseTotal, b.StatusName);

            _budgets.Rows[i].Tag = b.BudgetId;
            if (b.IsFixed) _budgets.Rows[i].DefaultCellStyle.ForeColor = Ui.Accent;
        }

        LoadLines();
    }

    private void LoadLines()
    {
        _lines.Rows.Clear();
        _current = null;

        if (_budgets.CurrentRow?.Tag is not int id)
        {
            _status.Text = "";
            _summary.Text = _rows.Count == 0 ? "この年度の予算はまだありません。「予算を作成」から始めます。" : "";
            return;
        }

        _current = _rows.FirstOrDefault(b => b.BudgetId == id);
        if (_current is null) return;

        foreach (var l in _current.Lines)
        {
            var values = new List<object>
            {
                $"{l.AccountCode} {l.AccountName}", l.CostBehaviorName, l.TotalAmount,
            };

            foreach (var m in l.Months) values.Add(m);
            values.Add(l.Remarks ?? "");

            var i = _lines.Rows.Add(values.ToArray());
            if (l.IsRevenue) _lines.Rows[i].DefaultCellStyle.ForeColor = Ui.Primary;
        }

        _status.Text = $"{_current.Title} : {_current.StatusName}";
        _summary.Text = $"収益 {_current.RevenueTotal:N0} 円 − 費用 {_current.ExpenseTotal:N0} 円 "
            + $"= 予算利益 {_current.ProfitTotal:N0} 円 ({_current.Lines.Count} 科目)";
    }

    private void Edit()
    {
        if (_current is null)
        {
            Ui.Warn(this, "編集する予算を選んでください。");
            return;
        }

        Edit(Session.Budgets.Get(_current.BudgetId) ?? _current);
    }

    private void Edit(Budget budget)
    {
        if (!BudgetService.CanEdit(Session.CurrentUser))
        {
            Ui.Warn(this, "予算の登録・変更は部門長・経理・役員・システム管理者だけが行えます。");
            return;
        }

        using var form = new BudgetEditForm(Session, budget);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Copy()
    {
        if (_current is null)
        {
            Ui.Warn(this, "複製元の予算を選んでください。");
            return;
        }

        using var form = new BudgetCopyForm(Session, _current);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        // 複製先の年度に切り替えて見せる
        if (_year.Items.Cast<object>().Any(y => (int)y == form.NewFiscalYear))
            _year.SelectedItem = form.NewFiscalYear;

        ReloadData();
    }

    private void Fix()
    {
        if (_current is null)
        {
            Ui.Warn(this, "確定する予算を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{_current.Title} を確定します。確定すると編集できなくなります。よろしいですか?")) return;

        try
        {
            var id = _current.BudgetId;
            Ui.Busy(this, () => Session.Budgets.Fix(Session.CurrentUser, id));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Unfix()
    {
        if (_current is null)
        {
            Ui.Warn(this, "確定を解除する予算を選んでください。");
            return;
        }

        var reason = Prompt.Show(this, "確定の解除", "解除する理由を入力してください。");
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            var id = _current.BudgetId;
            Ui.Busy(this, () => Session.Budgets.Unfix(Session.CurrentUser, id, reason));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Delete()
    {
        if (_current is null)
        {
            Ui.Warn(this, "削除する予算を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{_current.Title} を削除します。よろしいですか?")) return;

        try
        {
            var id = _current.BudgetId;
            Ui.Busy(this, () => Session.Budgets.Delete(Session.CurrentUser, id));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Export()
    {
        if (_lines.Rows.Count == 0)
        {
            Ui.Warn(this, "出力する明細がありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"予算_{_current?.FiscalYear}_{_current?.DeptCode}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_lines, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}

/// <summary>1 行の文字列を受け取る小さな入力ダイアログ。</summary>
internal static class Prompt
{
    public static string? Show(IWin32Window owner, string title, string message)
    {
        using var form = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Size = new Size(480, 190),
            BackColor = Ui.Surface,
            Font = Ui.FontBase,
        };
        Ui.ApplyIcon(form);

        var label = new Label { Text = message, AutoSize = true, Font = Ui.FontBase, Location = new Point(16, 18) };
        var text = Ui.Text(430);
        text.Location = new Point(16, 46);

        var ok = Ui.PrimaryButton("OK", 100);
        ok.Location = new Point(240, 96);
        ok.DialogResult = DialogResult.OK;

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(350, 96);
        cancel.DialogResult = DialogResult.Cancel;

        form.Controls.AddRange(new Control[] { label, text, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        return form.ShowDialog(owner) == DialogResult.OK ? text.Text.Trim() : null;
    }
}
