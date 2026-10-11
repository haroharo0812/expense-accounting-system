using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>経費申請の作成・編集。</summary>
public sealed class ExpenseEditForm : Form
{
    private readonly Session _session;
    private readonly ExpenseRequest _request;
    private readonly List<Department> _departments;
    private readonly List<Partner> _partners;

    private readonly Label _requestNo = Ui.Value("(新規)");
    private readonly Label _statusLabel = Ui.Value("");
    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly TextBox _title = Ui.Text(430);
    private readonly ComboBox _dept = Ui.Combo(200);
    private readonly ComboBox _method = Ui.Combo(160);
    private readonly NumericUpDown _advance = Ui.Money(140);
    private readonly ComboBox _cardPartner = Ui.Combo(240);
    private readonly TextBox _remarks = Ui.Text(600);
    private readonly Label _advanceCaption = Ui.Caption("仮払金額");
    private readonly Label _cardCaption = Ui.Caption("カード会社");

    private readonly DataGridView _lines = Ui.Grid();
    private readonly Label _totals = new()
    {
        Dock = DockStyle.Bottom, Height = 56, Font = Ui.FontBase,
        ForeColor = Ui.PrimaryDark, BackColor = Ui.PrimaryLight,
        Padding = new Padding(12, 8, 12, 8), TextAlign = ContentAlignment.MiddleLeft,
    };
    // C# 版の不具合を修正: 長い警告が右で切れていたので、折り返して表示する一覧にする
    private readonly WrapListBox _issues = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontSub, BorderStyle = BorderStyle.FixedSingle,
        IntegralHeight = false,
    };
    private readonly EvidencePanel _evidence;
    private readonly TabControl _sideTabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };

    public ExpenseEditForm(Session session, ExpenseRequest request)
    {
        _session = session;
        _request = request;

        _departments = session.Master.ListDepartments();
        _partners = session.Master.ListPartners();
        _evidence = new EvidencePanel(session, EvidenceSource.ExpenseRequest);

        Text = request.RequestId == 0 ? "経費申請の作成" : $"経費申請の編集 - {request.RequestNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1020, 720);
        ClientSize = new Size(1080, 760);

        BuildLayout();
        LoadValues();
        RefreshLines();
    }

    /*================================================================
     * 画面構築
     *==============================================================*/

    private void BuildLayout()
    {
        var header = Ui.PageHeader("経費申請", "明細を追加して申請してください。申請すると承認ルートに従って回付されます。");
        header.Padding = new Padding(16, 8, 16, 0);
        header.Height = 56;

        /*--- ヘッダ入力 ---*/
        var top = new Panel { Dock = DockStyle.Top, Height = 176, BackColor = Color.White, Padding = new Padding(16, 12, 16, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 14;
        AddTo(top, Ui.Caption("申請番号"), 16, y + 4);
        _requestNo.Font = Ui.FontBold;
        AddTo(top, _requestNo, 110, y + 4);
        AddTo(top, Ui.Caption("状態"), 280, y + 4);
        _statusLabel.Font = Ui.FontBold;
        AddTo(top, _statusLabel, 330, y + 4);
        AddTo(top, Ui.Caption("申請日"), 460, y + 4);
        AddTo(top, _date, 520, y);
        y += 34;

        AddTo(top, Ui.Caption("件名"), 16, y + 4);
        AddTo(top, _title, 110, y);
        AddTo(top, Ui.Caption("負担部門"), 560, y + 4);
        AddTo(top, _dept, 630, y);
        y += 34;

        AddTo(top, Ui.Caption("支払方法"), 16, y + 4);
        AddTo(top, _method, 110, y);
        AddTo(top, _advanceCaption, 290, y + 4);
        AddTo(top, _advance, 360, y);
        AddTo(top, _cardCaption, 520, y + 4);
        AddTo(top, _cardPartner, 600, y);
        y += 34;

        AddTo(top, Ui.Caption("備考"), 16, y + 4);
        AddTo(top, _remarks, 110, y);

        /*--- 明細 ---*/
        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var lineCard = Ui.Card("経費明細");
        lineCard.Dock = DockStyle.Fill;

        _lines.Columns.AddRange(
            Ui.Col("LineNo", "No", 40, rightAlign: true),
            Ui.Col("ExpenseDate", "発生日", 90),
            Ui.Col("Category", "費目", 130),
            Ui.Col("Account", "勘定科目", 130),
            Ui.Col("Dept", "部門", 90),
            Ui.Col("Partner", "取引先", 130),
            Ui.Col("Description", "摘要", 220),
            Ui.MoneyCol("Amount", "税込金額"),
            Ui.Col("Tax", "税区分", 110),
            Ui.MoneyCol("TaxAmount", "消費税", 90),
            Ui.Col("Receipt", "領収書", 60),
            Ui.Col("Invoice", "適格", 50));
        _lines.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditLine(); };

        var lineButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 42, BackColor = Color.White,
            WrapContents = false, Padding = new Padding(0, 8, 0, 0),
        };
        var addBtn = Ui.PrimaryButton("明細を追加", 110);
        addBtn.Click += (_, _) => AddLine();
        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => EditLine();
        var copyBtn = Ui.NormalButton("複製", 80);
        copyBtn.Click += (_, _) => CopyLine();
        var delBtn = Ui.NormalButton("削除", 80);
        delBtn.Click += (_, _) => DeleteLine();
        var upBtn = Ui.NormalButton("↑", 40);
        upBtn.Click += (_, _) => MoveLine(-1);
        var downBtn = Ui.NormalButton("↓", 40);
        downBtn.Click += (_, _) => MoveLine(1);
        lineButtons.Controls.AddRange(new Control[] { addBtn, editBtn, copyBtn, delBtn, upBtn, downBtn });

        lineCard.Controls.Add(_lines);
        lineCard.Controls.Add(_totals);
        lineCard.Controls.Add(lineButtons);

        /*--- 右ペイン : 入力チェックと証憑 ---*/
        var issuePage = new TabPage("入力チェック") { BackColor = Color.White, Padding = new Padding(8) };
        issuePage.Controls.Add(_issues);

        var evidencePage = new TabPage("証憑の添付") { BackColor = Color.White, Padding = new Padding(8) };
        evidencePage.Controls.Add(_evidence);

        _sideTabs.TabPages.Add(issuePage);
        _sideTabs.TabPages.Add(evidencePage);

        var sidePanel = new Panel { Dock = DockStyle.Right, Width = 470, BackColor = Ui.Surface, Padding = new Padding(10, 0, 0, 0) };
        sidePanel.Controls.Add(_sideTabs);

        center.Controls.Add(lineCard);
        center.Controls.Add(sidePanel);

        /*--- 操作ボタン ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var check = Ui.NormalButton("入力チェック", 110);
        check.Click += (_, _) => RunValidation(showMessage: true);

        var save = Ui.NormalButton("下書き保存", 110);
        save.Click += (_, _) => Save(submit: false);

        var submit = Ui.PrimaryButton("申請する", 120);
        submit.Click += (_, _) => Save(submit: true);

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true, WrapContents = false, BackColor = Ui.Surface,
        };
        flow.Controls.AddRange(new Control[] { check, save, submit, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(center);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);
        Padding = new Padding(16, 12, 16, 12);

        _method.SelectedIndexChanged += (_, _) => UpdateMethodFields();
    }

    private static void AddTo(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private void LoadValues()
    {
        _dept.DisplayMember = nameof(Department.DeptName);
        foreach (var d in _departments) _dept.Items.Add(d);

        _cardPartner.Items.Add("(指定なし)");
        foreach (var p in _partners) _cardPartner.Items.Add(p);

        _method.Items.AddRange(new object[] { "立替精算", "仮払精算", "法人カード" });

        _evidence.Bind(_request.RequestId);
        _evidence.ReadOnlyMode = _request.RequestId != 0 && !_request.IsEditable;

        _requestNo.Text = string.IsNullOrEmpty(_request.RequestNo) ? "(保存時に採番)" : _request.RequestNo;
        _statusLabel.Text = _request.StatusName;
        _statusLabel.ForeColor = _request.Status == Codes.ReqReturned ? Ui.Warning : Ui.TextMain;
        _date.Value = _request.RequestDate == default ? DateTime.Today : _request.RequestDate;
        _title.Text = _request.Title;
        _remarks.Text = _request.Remarks ?? "";
        _advance.Value = Math.Min(_advance.Maximum, Math.Max(0, _request.AdvanceAmount));

        var deptIdx = _departments.FindIndex(d => d.DeptCode == _request.DeptCode);
        _dept.SelectedIndex = deptIdx >= 0 ? deptIdx : 0;

        _method.SelectedIndex = _request.PaymentMethod switch
        {
            Codes.PayAdvance => 1,
            Codes.PayCard => 2,
            _ => 0,
        };

        if (!string.IsNullOrEmpty(_request.PartnerCode))
        {
            var idx = _partners.FindIndex(p => p.PartnerCode == _request.PartnerCode);
            _cardPartner.SelectedIndex = idx >= 0 ? idx + 1 : 0;
        }
        else
        {
            _cardPartner.SelectedIndex = 0;
        }

        UpdateMethodFields();
    }

    private string SelectedMethod => _method.SelectedIndex switch
    {
        1 => Codes.PayAdvance,
        2 => Codes.PayCard,
        _ => Codes.PayReimburse,
    };

    private void UpdateMethodFields()
    {
        var m = SelectedMethod;
        var isAdvance = m == Codes.PayAdvance;
        var isCard = m == Codes.PayCard;

        _advanceCaption.Visible = isAdvance;
        _advance.Visible = isAdvance;
        _cardCaption.Visible = isCard;
        _cardPartner.Visible = isCard;

        if (!isAdvance) _advance.Value = 0;
        if (!isCard) _cardPartner.SelectedIndex = 0;
    }

    /*================================================================
     * 明細操作
     *==============================================================*/

    private string CurrentDeptCode =>
        (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;

    private void AddLine()
    {
        var line = new ExpenseLine { ExpenseDate = DateTime.Today, DeptCode = CurrentDeptCode };
        using var f = new ExpenseLineForm(_session, line, CurrentDeptCode);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        _request.Lines.Add(f.Result);
        RefreshLines();
    }

    private void EditLine()
    {
        var idx = SelectedIndex();
        if (idx < 0) return;

        using var f = new ExpenseLineForm(_session, _request.Lines[idx], CurrentDeptCode);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        _request.Lines[idx] = f.Result;
        RefreshLines(idx);
    }

    private void CopyLine()
    {
        var idx = SelectedIndex();
        if (idx < 0) return;

        var copy = _request.Lines[idx].Clone();
        copy.LineId = 0;
        _request.Lines.Insert(idx + 1, copy);
        RefreshLines(idx + 1);
    }

    private void DeleteLine()
    {
        var idx = SelectedIndex();
        if (idx < 0) return;
        if (!Ui.Confirm(this, $"明細 {idx + 1} を削除しますか?")) return;

        _request.Lines.RemoveAt(idx);
        RefreshLines(Math.Min(idx, _request.Lines.Count - 1));
    }

    private void MoveLine(int delta)
    {
        var idx = SelectedIndex();
        if (idx < 0) return;

        var target = idx + delta;
        if (target < 0 || target >= _request.Lines.Count) return;

        (_request.Lines[idx], _request.Lines[target]) = (_request.Lines[target], _request.Lines[idx]);
        RefreshLines(target);
    }

    private int SelectedIndex()
    {
        if (_lines.CurrentRow is null)
        {
            Ui.Warn(this, "明細を選択してください。");
            return -1;
        }
        return _lines.CurrentRow.Index;
    }

    private void RefreshLines(int selectIndex = -1)
    {
        try
        {
            _session.Expense.Recalculate(_request);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }

        _lines.Rows.Clear();
        var no = 1;
        foreach (var l in _request.Lines)
        {
            l.LineNo = no++;
            var i = _lines.Rows.Add(
                l.LineNo,
                l.ExpenseDate.ToString("yyyy/MM/dd"),
                l.CategoryName ?? l.CategoryCode,
                $"{l.AccountCode} {l.AccountName}",
                l.DeptName ?? l.DeptCode,
                l.PartnerName ?? "",
                l.Description,
                l.Amount,
                l.TaxName ?? l.TaxCode,
                l.TaxAmount,
                l.HasReceipt ? "あり" : "なし",
                l.HasInvoiceReg ? "○" : "−");

            if (!l.HasReceipt) _lines.Rows[i].Cells["Receipt"].Style.ForeColor = Ui.Warning;
            if (l.NonDeductibleTax > 0) _lines.Rows[i].Cells["Invoice"].Style.ForeColor = Ui.Warning;
        }

        if (selectIndex >= 0 && selectIndex < _lines.Rows.Count)
            _lines.CurrentCell = _lines.Rows[selectIndex].Cells[0];

        var nonDeductible = _request.Lines.Sum(l => l.NonDeductibleTax);
        // C# 版の不具合を修正: 1 行に並べていたため、画面が最小の大きさのとき右端で切れていた。
        // 件数・合計 / 消費税 / 仮払 の行に分け、行数に合わせて高さを変える。
        _totals.Text =
            $"件数 {_request.Lines.Count} 件    税込合計 {_request.TotalAmount:N0} 円    " +
            $"費用計上額 {_request.TotalNet:N0} 円\r\n" +
            $"控除対象消費税 {_request.TotalTax:N0} 円" +
            (nonDeductible > 0 ? $"    控除対象外消費税 {nonDeductible:N0} 円 (費用算入)" : "");

        if (SelectedMethod == Codes.PayAdvance && _advance.Value > 0)
        {
            var diff = _request.TotalAmount - _advance.Value;
            _totals.Text += diff >= 0
                ? $"\r\n仮払 {_advance.Value:N0} 円 → 追加支給 {diff:N0} 円"
                : $"\r\n仮払 {_advance.Value:N0} 円 → 返金 {-diff:N0} 円";
        }
        _totals.Height = _totals.Text.Split("\r\n").Length > 2 ? 76 : 56;

        RunValidation(showMessage: false);
    }

    /*================================================================
     * 検証と保存
     *==============================================================*/

    private List<ValidationIssue> RunValidation(bool showMessage)
    {
        ApplyHeaderToModel();

        List<ValidationIssue> issues;
        try
        {
            issues = _session.Expense.Validate(_request);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return new List<ValidationIssue>();
        }

        _issues.Items.Clear();
        foreach (var i in issues.OrderByDescending(i => i.IsError))
            _issues.Items.Add(i.ToString());

        if (issues.Count == 0)
            _issues.Items.Add("問題は見つかりませんでした。");

        if (showMessage)
        {
            var errors = issues.Count(i => i.IsError);
            var warns = issues.Count - errors;
            if (errors == 0 && warns == 0) Ui.Info(this, "入力内容に問題はありません。");
            else if (errors == 0) Ui.Info(this, $"警告が {warns} 件あります。内容を確認のうえ申請してください。");
            else Ui.Warn(this, $"エラーが {errors} 件あります。修正しないと申請できません。");
        }

        return issues;
    }

    private void ApplyHeaderToModel()
    {
        _request.RequestDate = _date.Value.Date;
        _request.Title = _title.Text.Trim();
        _request.DeptCode = CurrentDeptCode;
        _request.PaymentMethod = SelectedMethod;
        _request.AdvanceAmount = SelectedMethod == Codes.PayAdvance ? _advance.Value : 0m;
        _request.PartnerCode = SelectedMethod == Codes.PayCard
            ? (_cardPartner.SelectedItem as Partner)?.PartnerCode
            : null;
        _request.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();
    }

    private void Save(bool submit)
    {
        ApplyHeaderToModel();

        if (string.IsNullOrWhiteSpace(_request.Title))
        {
            Ui.Warn(this, "件名を入力してください。");
            _title.Focus();
            return;
        }

        if (submit)
        {
            var issues = RunValidation(showMessage: false);
            var errors = issues.Where(i => i.IsError).ToList();
            if (errors.Count > 0)
            {
                Ui.Warn(this, "次の内容を修正してください。\n\n" +
                    string.Join("\n", errors.Select(e => $"・{e.Target} : {e.Message}")));
                return;
            }

            var warns = issues.Where(i => !i.IsError).ToList();
            var message = warns.Count > 0
                ? "次の警告があります。このまま申請しますか?\n\n" +
                  string.Join("\n", warns.Select(w => $"・{w.Target} : {w.Message}")) +
                  $"\n\n合計 {_request.TotalAmount:N0} 円"
                : $"この内容で申請しますか?\n\n件名 : {_request.Title}\n合計 : {_request.TotalAmount:N0} 円";

            if (!Ui.Confirm(this, message, "申請の確認")) return;
        }

        try
        {
            Ui.Busy(this, () =>
            {
                var id = _session.Expense.Save(_session.CurrentUser, _request);
                _evidence.CommitPending(id);
                if (submit) _session.Expense.Submit(_session.CurrentUser, id);
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this, submit
            ? $"申請しました。\n申請番号 : {_request.RequestNo}"
            : $"下書きを保存しました。\n申請番号 : {_request.RequestNo}");

        DialogResult = DialogResult.OK;
        Close();
    }
}
