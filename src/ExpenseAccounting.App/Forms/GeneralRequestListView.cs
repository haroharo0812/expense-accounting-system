using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>稟議・購買・出張などの汎用申請の一覧。</summary>
public sealed class GeneralRequestListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _scope = Ui.Combo(140);
    private readonly ComboBox _type = Ui.Combo(160);
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(170);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<GeneralRequest> _rows = new();
    private List<RequestType> _types = new();

    public GeneralRequestListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("申請一覧 (稟議など)",
            "稟議・購買・出張・押印・休暇などの申請を確認します。種別ごとに入力項目と承認ルートが決まっています。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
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

        Add(filter, Ui.Caption("種別"), x, 14); x += 40;
        Add(filter, _type, x, 10); x += 172;

        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "下書き", "承認待ち", "差戻し", "却下", "取下げ", "承認済" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("申請日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・本文";
        Add(filter, _keyword, x, 10); x += 180;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("Type", "種別", 130),
            Ui.Col("RequestDate", "申請日", 90),
            Ui.Col("Applicant", "申請者", 100),
            Ui.Col("Dept", "部門", 100),
            Ui.Col("Title", "件名", 300),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Status", "状態", 90),
            Ui.Col("Step", "現在の承認", 120));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenDetail(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("新規申請", 110);
        newBtn.Click += (_, _) => NewRequest();

        var editBtn = Ui.NormalButton("編集", 90);
        editBtn.Click += (_, _) => EditRequest();

        var detailBtn = Ui.NormalButton("詳細表示", 100);
        detailBtn.Click += (_, _) => OpenDetail();

        var cancelBtn = Ui.NormalButton("取下げ", 90);
        cancelBtn.Click += (_, _) => CancelRequest();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => DeleteRequest();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, detailBtn, cancelBtn, deleteBtn, csvBtn });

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
        _ => null,
    };

    public override void ReloadData()
    {
        if (_type.Items.Count == 0)
        {
            _types = Session.General.ListTypes(activeOnly: false);
            _type.Items.Add("すべて");
            foreach (var t in _types) _type.Items.Add(t);
            _type.SelectedIndex = 0;
        }

        var user = Session.CurrentUser;
        var filter = new GeneralRequestFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            RequestTypeCode = (_type.SelectedItem as RequestType)?.RequestTypeCode,
            Keyword = _keyword.Text.Trim(),
        };

        switch (_scope.SelectedIndex)
        {
            case 0: filter.ApplicantUserId = user.UserId; break;
            case 1: filter.DeptCode = user.DeptCode; break;
        }

        _rows = Session.General.Search(filter);

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var step = r.Status == Codes.ReqPending ? $"第{r.CurrentStepNo}段階" : "";
            var i = _grid.Rows.Add(
                r.RequestNo, r.TypeName ?? "", r.RequestDate.ToString("yyyy/MM/dd"),
                r.ApplicantName ?? "", r.DeptName ?? "", r.Title, r.Amount, r.StatusName, step);
            _grid.Rows[i].Tag = r.RequestId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = r.Status switch
            {
                Codes.ReqReturned => Ui.Warning,
                Codes.ReqRejected => Ui.Danger,
                Codes.ReqApproved => Ui.Accent,
                _ => Ui.TextMain,
            };
        }

        _summary.Text = $"{_rows.Count} 件   合計 {_rows.Sum(r => r.Amount):N0} 円";
    }

    private GeneralRequest? Selected()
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
        Run(() =>
        {
            using var picker = new RequestTypePickerForm(Session);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedType is null) return;

            var user = Session.CurrentUser;
            var req = new GeneralRequest
            {
                RequestTypeCode = picker.SelectedType.RequestTypeCode,
                TypeName = picker.SelectedType.TypeName,
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
            };

            using var f = new GeneralRequestEditForm(Session, req, picker.SelectedType);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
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
            var full = Session.General.Get(r.RequestId);
            var type = Session.General.GetType(r.RequestTypeCode);
            if (full is null || type is null) return;

            using var f = new GeneralRequestEditForm(Session, full, type);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenDetail()
    {
        if (Selected() is not { } r) return;

        Run(() =>
        {
            using var f = new GeneralRequestDetailForm(Session, r.RequestId);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void CancelRequest()
    {
        if (Selected() is not { } r) return;

        using var dlg = new CommentForm("申請の取下げ",
            $"{r.RequestNo} {r.Title}\n\n取下げの理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.General.Cancel(Session.CurrentUser, r.RequestId, dlg.Comment)))
        {
            Ui.Info(this, "申請を取下げました。");
            ReloadData();
        }
    }

    private void DeleteRequest()
    {
        if (Selected() is not { } r) return;
        if (!Ui.Confirm(this, $"{r.RequestNo} {r.Title}\n\nこの下書きを削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.General.Delete(Session.CurrentUser, r.RequestId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"申請一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
