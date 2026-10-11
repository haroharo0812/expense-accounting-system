using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>承認済みで仕訳未起票の経費申請を一覧し、まとめて起票する画面。</summary>
public sealed class JournalizeView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DateTimePicker _journalDate = Ui.DatePicker(140);
    private readonly CheckBox _postImmediately = new()
    {
        Text = "起票と同時に転記する", Font = Ui.FontBase, AutoSize = true, Checked = false,
    };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _periodInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<ExpenseRequest> _rows = new();

    public JournalizeView(Session session) : base(session)
    {
        var header = Ui.PageHeader("経費の仕訳起票",
            "承認が完了した経費申請から会計仕訳を作成します。作成された仕訳は未転記のため、内容を確認してから転記してください。");

        var top = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var cap = Ui.Caption("計上日");
        cap.Location = new Point(14, 18);
        top.Controls.Add(cap);
        _journalDate.Location = new Point(70, 14);
        _journalDate.Value = DateTime.Today;
        _journalDate.ValueChanged += (_, _) => UpdatePeriodInfo();
        top.Controls.Add(_journalDate);

        _periodInfo.Location = new Point(226, 18);
        top.Controls.Add(_periodInfo);

        _postImmediately.Location = new Point(500, 17);
        top.Controls.Add(_postImmediately);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;

        _grid.MultiSelect = true;
        _grid.Columns.AddRange(
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("CompletedAt", "承認完了", 110),
            Ui.Col("Applicant", "申請者", 100),
            Ui.Col("Dept", "部門", 100),
            Ui.Col("Title", "件名", 260),
            Ui.Col("Method", "支払方法", 90),
            Ui.MoneyCol("TotalAmount", "税込金額"),
            Ui.MoneyCol("TotalNet", "費用計上額"),
            Ui.MoneyCol("TotalTax", "控除対象税", 100));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Preview(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var previewBtn = Ui.NormalButton("仕訳プレビュー", 130);
        previewBtn.Click += (_, _) => Preview();

        var journalizeBtn = Ui.PrimaryButton("選択分を起票", 130);
        journalizeBtn.Click += (_, _) => Journalize(selectedOnly: true);

        var allBtn = Ui.NormalButton("すべて起票", 110);
        allBtn.Click += (_, _) => Journalize(selectedOnly: false);

        var detailBtn = Ui.NormalButton("申請の詳細", 110);
        detailBtn.Click += (_, _) => OpenDetail();

        var refreshBtn = Ui.NormalButton("再読込", 90);
        refreshBtn.Click += (_, _) => ReloadData();

        // 幅が足りないときはボタンを折り返し、集計欄の幅を 300 → 240 にする
        // (今までは最小の窓でボタンが集計欄に重なっていた)
        var flow = new FlowLayoutPanel { BackColor = Ui.Surface };
        G1bLayoutFit.WrapButtons(bottom, flow, 48, 10);
        flow.Controls.AddRange(new Control[] { previewBtn, journalizeBtn, allBtn, detailBtn, refreshBtn });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 240, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);

        UpdatePeriodInfo();
    }

    private void UpdatePeriodInfo()
    {
        var period = Session.Master.FindPeriodByDate(_journalDate.Value.Date);
        if (period is null)
        {
            _periodInfo.Text = "この日付を含む会計期間が登録されていません。";
            _periodInfo.ForeColor = Ui.Danger;
        }
        else
        {
            _periodInfo.Text = $"{period.DisplayName} : {(period.IsClosed ? "締め済み — 起票できません" : "オープン")}";
            _periodInfo.ForeColor = period.IsClosed ? Ui.Danger : Ui.TextSub;
        }
    }

    public override void ReloadData()
    {
        _rows = Session.Expense.Search(new ExpenseFilter { ApprovedOnly = true });

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var i = _grid.Rows.Add(
                r.RequestNo,
                r.CompletedAt?.ToString("yyyy/MM/dd") ?? "",
                r.ApplicantName ?? "", r.DeptName ?? "", r.Title, r.PaymentMethodName,
                r.TotalAmount, r.TotalNet, r.TotalTax);
            _grid.Rows[i].Tag = r.RequestId;
        }

        _summary.Text = _rows.Count == 0
            ? "起票待ちの申請はありません。"
            : $"{_rows.Count} 件   合計 {_rows.Sum(r => r.TotalAmount):N0} 円";

        UpdatePeriodInfo();
    }

    private void Preview()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の申請を選択してください。");
            return;
        }

        Run(() =>
        {
            using var f = new JournalPreviewForm(Session, id);
            if (f.ShowDialog(this) != DialogResult.OK) return;

            var journalId = Session.ExpenseJournal.Journalize(Session.CurrentUser, id, f.JournalDate);
            if (_postImmediately.Checked) Session.Journal.Post(Session.CurrentUser, journalId);

            Ui.Info(this, _postImmediately.Checked ? "起票して転記しました。" : "起票しました。");
            ReloadData();
        });
    }

    private void OpenDetail()
    {
        if (_grid.CurrentRow?.Tag is not int id)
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

    private void Journalize(bool selectedOnly)
    {
        List<int> ids;

        if (selectedOnly)
        {
            ids = _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<int>().ToList();
            if (ids.Count == 0)
            {
                Ui.Warn(this, "起票する申請を選択してください。(Ctrl キーで複数選択できます)");
                return;
            }
        }
        else
        {
            ids = _rows.Select(r => r.RequestId).ToList();
            if (ids.Count == 0) { Ui.Warn(this, "起票待ちの申請がありません。"); return; }
        }

        var targets = _rows.Where(r => ids.Contains(r.RequestId)).ToList();
        var total = targets.Sum(t => t.TotalAmount);

        if (!Ui.Confirm(this,
            $"{targets.Count} 件 (合計 {total:N0} 円) の仕訳を起票します。\n\n" +
            $"計上日 : {_journalDate.Value:yyyy/MM/dd}\n" +
            $"転記   : {(_postImmediately.Checked ? "起票と同時に行う" : "行わない (未転記で作成)")}",
            "仕訳起票の確認")) return;

        var posted = 0;
        (List<int> JournalIds, List<string> Errors) result = (new(), new());

        Ui.Busy(this, () =>
        {
            result = Session.ExpenseJournal.JournalizeMany(Session.CurrentUser, ids, _journalDate.Value.Date);

            if (_postImmediately.Checked && result.JournalIds.Count > 0)
            {
                var (ok, errs) = Session.Journal.PostMany(Session.CurrentUser, result.JournalIds);
                posted = ok.Count;
                result.Errors.AddRange(errs);
            }
        });

        ReloadData();

        var message = $"{result.JournalIds.Count} 件の仕訳を起票しました。";
        if (_postImmediately.Checked) message += $"\nうち {posted} 件を転記しました。";

        if (result.Errors.Count > 0)
            Ui.Warn(this, message + "\n\n次の申請は処理できませんでした。\n" + string.Join("\n", result.Errors));
        else
            Ui.Info(this, message);
    }
}
