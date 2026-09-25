using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

public sealed class ExpenseListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _scope = Ui.Combo(140);
    private readonly ComboBox _status = Ui.Combo(140);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<ExpenseRequest> _rows = new();

    public ExpenseListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("経費申請一覧", "自分の申請の確認・編集と、申請状況の追跡を行います。");

        /*--- 検索条件 ---*/
        var filter = new Panel { Dock = DockStyle.Top, Height = 60, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("対象"), x, 14); x += 40;
        _scope.Items.AddRange(new object[] { "自分の申請", "部門の申請", "すべて" });
        _scope.SelectedIndex = 0;
        Add(filter, _scope, x, 10); x += 152;

        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[]
        {
            "すべて", "下書き", "承認待ち", "差戻し", "却下", "取下げ", "承認済", "仕訳起票済", "支払済",
        });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 152;

        Add(filter, Ui.Caption("申請日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・申請番号";
        Add(filter, _keyword, x, 10); x += 190;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        /*--- 一覧 ---*/
        var card = Ui.Card();
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("RequestDate", "申請日", 90),
            Ui.Col("Applicant", "申請者", 90),
            Ui.Col("Dept", "部門", 90),
            Ui.Col("Title", "件名", 240),
            Ui.Col("Method", "支払方法", 90),
            Ui.MoneyCol("TotalAmount", "税込金額"),
            Ui.Col("Status", "状態", 90),
            Ui.Col("Step", "現在の承認", 130),
            Ui.Col("JournalNo", "仕訳番号", 130));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenDetail(); };
        card.Controls.Add(_grid);

        /*--- 操作 ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("新規申請", 110);
        newBtn.Click += (_, _) => NewRequest();

        var editBtn = Ui.NormalButton("編集", 90);
        editBtn.Click += (_, _) => EditRequest();

        var detailBtn = Ui.NormalButton("詳細表示", 100);
        detailBtn.Click += (_, _) => OpenDetail();

        var copyBtn = Ui.NormalButton("複製して新規", 120);
        copyBtn.Click += (_, _) => CopyRequest();

        var cancelBtn = Ui.NormalButton("取下げ", 90);
        cancelBtn.Click += (_, _) => CancelRequest();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => DeleteRequest();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, detailBtn, copyBtn, cancelBtn, deleteBtn, csvBtn });
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session, _grid, ReportCatalog.ExpenseList,
            () => "経費申請一覧",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_scope.Text}　{_status.Text}"));

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 320, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.ReqDraft,
        2 => Codes.ReqPending,
        3 => Codes.ReqReturned,
        4 => Codes.ReqRejected,
        5 => Codes.ReqCanceled,
        6 => Codes.ReqApproved,
        7 => Codes.ReqJournalized,
        8 => Codes.ReqPaid,
        _ => null,
    };

    public override void ReloadData()
    {
        var user = Session.CurrentUser;

        var filter = new ExpenseFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            Keyword = _keyword.Text.Trim(),
        };

        switch (_scope.SelectedIndex)
        {
            case 0: filter.ApplicantUserId = user.UserId; break;
            case 1: filter.DeptCode = user.DeptCode; break;
        }

        _rows = Session.Expense.Search(filter);

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var step = r.Status == Codes.ReqPending ? $"第{r.CurrentStepNo}段階" : "";
            var i = _grid.Rows.Add(
                r.RequestNo, r.RequestDate.ToString("yyyy/MM/dd"), r.ApplicantName ?? "", r.DeptName ?? "",
                r.Title, r.PaymentMethodName, r.TotalAmount, r.StatusName, step, r.JournalNo ?? "");
            _grid.Rows[i].Tag = r.RequestId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = r.Status switch
            {
                Codes.ReqReturned => Ui.Warning,
                Codes.ReqRejected => Ui.Danger,
                Codes.ReqPaid => Ui.Accent,
                _ => Ui.TextMain,
            };
        }

        _summary.Text = $"{_rows.Count} 件   合計 {_rows.Sum(r => r.TotalAmount):N0} 円";
    }

    private ExpenseRequest? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の申請を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.RequestId == id);
    }

    private void NewRequest()
    {
        var user = Session.CurrentUser;
        var req = new ExpenseRequest
        {
            ApplicantUserId = user.UserId,
            ApplicantName = user.UserName,
            DeptCode = user.DeptCode,
            DeptName = user.DeptName,
            RequestDate = DateTime.Today,
        };

        using var f = new ExpenseEditForm(Session, req);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void EditRequest()
    {
        if (Selected() is not { } r) return;

        if (!r.IsEditable)
        {
            Ui.Warn(this, $"ステータスが「{r.StatusName}」の申請は編集できません。");
            return;
        }

        if (r.ApplicantUserId != Session.CurrentUser.UserId && !Session.CurrentUser.IsAdmin)
        {
            Ui.Warn(this, "他の利用者の申請は編集できません。");
            return;
        }

        Run(() =>
        {
            var full = Session.Expense.Get(r.RequestId);
            if (full is null) return;

            using var f = new ExpenseEditForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void CopyRequest()
    {
        if (Selected() is not { } r) return;

        Run(() =>
        {
            var src = Session.Expense.Get(r.RequestId);
            if (src is null) return;

            var user = Session.CurrentUser;
            var copy = new ExpenseRequest
            {
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
                Title = src.Title + " (複製)",
                PaymentMethod = src.PaymentMethod,
                PartnerCode = src.PartnerCode,
                Remarks = src.Remarks,
                Lines = src.Lines.Select(l =>
                {
                    var c = l.Clone();
                    c.LineId = 0;
                    c.RequestId = 0;
                    c.ReceiptFileName = null;
                    c.HasReceipt = false;
                    return c;
                }).ToList(),
            };

            using var f = new ExpenseEditForm(Session, copy);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenDetail()
    {
        if (Selected() is not { } r) return;

        Run(() =>
        {
            using var f = new ExpenseDetailForm(Session, r.RequestId);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void CancelRequest()
    {
        if (Selected() is not { } r) return;

        using var dlg = new CommentForm("申請の取下げ", $"{r.RequestNo} {r.Title}\n\n取下げの理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Expense.Cancel(Session.CurrentUser, r.RequestId, dlg.Comment)))
        {
            Ui.Info(this, "申請を取下げました。");
            ReloadData();
        }
    }

    private void DeleteRequest()
    {
        if (Selected() is not { } r) return;
        if (!Ui.Confirm(this, $"{r.RequestNo} {r.Title}\n\nこの下書きを削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Expense.Delete(Session.CurrentUser, r.RequestId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"経費申請一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
