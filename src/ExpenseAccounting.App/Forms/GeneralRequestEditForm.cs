using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>稟議・購買・出張などの汎用申請の作成・編集。入力項目は申請種別マスタから組み立てる。</summary>
public sealed class GeneralRequestEditForm : Form
{
    private readonly Session _session;
    private readonly GeneralRequest _request;
    private readonly RequestType _type;
    private readonly List<Department> _departments;

    private readonly Label _requestNo = Ui.Value("(新規)");
    private readonly Label _statusLabel = Ui.Value("");
    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly TextBox _title = Ui.Text(430);
    private readonly ComboBox _dept = Ui.Combo(200);
    private readonly NumericUpDown _amount = Ui.Money(150);
    private readonly Label _amountCaption = Ui.Caption("金額");
    private readonly TextBox _body = new()
    {
        Multiline = true, ScrollBars = ScrollBars.Vertical,
        Font = Ui.FontBase, BorderStyle = BorderStyle.FixedSingle, Height = 70,
    };
    private readonly TextBox _remarks = Ui.Text(600);

    private readonly Panel _fields = new() { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
    private readonly Dictionary<int, Control> _fieldControls = new();

    private readonly EvidencePanel _evidence;
    // C# 版の不具合を修正: 長い警告が右で切れていたので、折り返して表示する一覧にする
    private readonly WrapListBox _issues = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontSub, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false,
    };

    public GeneralRequestEditForm(Session session, GeneralRequest request, RequestType type)
    {
        _session = session;
        _request = request;
        _type = type;
        _departments = session.Master.ListDepartments();
        _evidence = new EvidencePanel(session, EvidenceSource.GeneralRequest);

        Text = request.RequestId == 0
            ? $"{type.TypeName} - 新規作成"
            : $"{type.TypeName} - {request.RequestNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1080, 720);
        ClientSize = new Size(1160, 780);
        Padding = new Padding(16, 12, 16, 12);

        BuildLayout();
        LoadValues();
        Validate_(showMessage: false);
    }

    /*================================================================
     * レイアウト
     *==============================================================*/

    private void BuildLayout()
    {
        var header = Ui.PageHeader(_type.TypeName, _type.Description);

        /*--- 共通ヘッダ ---*/
        // C# 版の不具合を修正: 高さ 178 では本文の入力欄 (高さ 70) の下が切れていた
        var top = new Panel { Dock = DockStyle.Top, Height = 194, BackColor = Color.White, Padding = new Padding(16, 12, 16, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("申請番号"), 16, y + 4);
        _requestNo.Font = Ui.FontBold;
        Add(top, _requestNo, 110, y + 4);
        Add(top, Ui.Caption("状態"), 280, y + 4);
        _statusLabel.Font = Ui.FontBold;
        Add(top, _statusLabel, 330, y + 4);
        Add(top, Ui.Caption("申請日"), 460, y + 4);
        Add(top, _date, 520, y);
        y += 34;

        Add(top, Ui.Caption("件名"), 16, y + 4);
        Add(top, _title, 110, y);
        Add(top, Ui.Caption("申請部門"), 560, y + 4);
        Add(top, _dept, 630, y);
        y += 34;

        Add(top, _amountCaption, 16, y + 4);
        Add(top, _amount, 110, y);
        y += 34;

        Add(top, Ui.Caption(_type.BodyCaption), 16, y + 4);
        _body.Width = 700;
        Add(top, _body, 110, y);

        /*--- 入力項目と証憑 ---*/
        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var fieldCard = Ui.Card("入力項目");
        fieldCard.Dock = DockStyle.Fill;
        fieldCard.Controls.Add(_fields);

        var side = new Panel { Dock = DockStyle.Right, Width = 470, BackColor = Ui.Surface, Padding = new Padding(10, 0, 0, 0) };

        var evidenceCard = Ui.Card("証憑・添付資料");
        evidenceCard.Dock = DockStyle.Fill;
        evidenceCard.Controls.Add(_evidence);

        var issueCard = Ui.Card("入力チェック");
        issueCard.Dock = DockStyle.Bottom;
        issueCard.Height = 170;
        issueCard.Margin = new Padding(0, 10, 0, 0);
        issueCard.Controls.Add(_issues);

        side.Controls.Add(evidenceCard);
        side.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Ui.Surface });
        side.Controls.Add(issueCard);

        center.Controls.Add(fieldCard);
        center.Controls.Add(side);

        /*--- 操作 ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var check = Ui.NormalButton("入力チェック", 110);
        check.Click += (_, _) => Validate_(showMessage: true);

        var save = Ui.NormalButton("下書き保存", 110);
        save.Click += (_, _) => Save(submit: false);

        var submit = Ui.PrimaryButton("申請する", 120);
        submit.Click += (_, _) => Save(submit: true);

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { check, save, submit, close });
        bottom.Controls.Add(flow);

        /*--- 備考 ---*/
        var remarkPanel = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = Ui.Surface };
        Add(remarkPanel, Ui.Caption("備考"), 0, 8);
        Add(remarkPanel, _remarks, 44, 4);

        Controls.Add(center);
        Controls.Add(remarkPanel);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /// <summary>
    /// 入力項目の幅。C# 版の不具合を修正: 430 では画面が最小の大きさのとき入力項目の枠から右にはみ出していた。
    /// </summary>
    private const int FieldWidth = 360;

    /// <summary>申請種別の定義から入力項目を組み立てる。</summary>
    private void BuildFields()
    {
        _fields.Controls.Clear();
        _fieldControls.Clear();

        var y = 8;
        foreach (var f in _type.Fields.OrderBy(x => x.DisplayOrder))
        {
            var caption = new Label
            {
                Text = f.FieldName + (f.IsRequired ? " *" : ""),
                Font = f.IsRequired ? Ui.FontBold : Ui.FontBase,
                ForeColor = f.IsRequired ? Ui.PrimaryDark : Ui.TextSub,
                AutoSize = true,
                Location = new Point(12, y + 5),
            };
            _fields.Controls.Add(caption);

            Control input = f.FieldType switch
            {
                FieldTypes.Multiline => new TextBox
                {
                    Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 76, Width = FieldWidth,
                    Font = Ui.FontBase, BorderStyle = BorderStyle.FixedSingle,
                },
                FieldTypes.Date => Ui.DatePicker(150),
                FieldTypes.Number => new NumericUpDown
                {
                    Width = 150, Font = Ui.FontBase, DecimalPlaces = 1,
                    Maximum = 999_999_999m, Minimum = 0m, TextAlign = HorizontalAlignment.Right,
                },
                FieldTypes.Amount => Ui.Money(150),
                FieldTypes.Choice => BuildChoice(f),
                _ => Ui.Text(FieldWidth),
            };

            input.Location = new Point(160, y);
            _fields.Controls.Add(input);
            _fieldControls[f.FieldNo] = input;

            var h = input.Height;

            if (!string.IsNullOrWhiteSpace(f.HintText))
            {
                _fields.Controls.Add(new Label
                {
                    Text = f.HintText,
                    Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
                    Width = FieldWidth, Height = 18, Location = new Point(162, y + h + 1),
                });
                h += 20;
            }

            y += h + 12;
        }

        if (_type.Fields.Count == 0)
        {
            _fields.Controls.Add(new Label
            {
                Text = "この申請種別に追加の入力項目はありません。",
                Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(12, 12),
            });
        }
    }

    private static ComboBox BuildChoice(RequestField f)
    {
        var c = Ui.Combo(240);
        c.Items.Add("");
        foreach (var choice in f.ChoiceList) c.Items.Add(choice);
        c.SelectedIndex = 0;
        return c;
    }

    /*================================================================
     * 値の読み書き
     *==============================================================*/

    private void LoadValues()
    {
        BuildFields();

        _dept.DisplayMember = nameof(Department.DeptName);
        foreach (var d in _departments) _dept.Items.Add(d);

        _requestNo.Text = string.IsNullOrEmpty(_request.RequestNo) ? "(保存時に採番)" : _request.RequestNo;
        _statusLabel.Text = _request.StatusName;
        _statusLabel.ForeColor = _request.Status == Codes.ReqReturned ? Ui.Warning : Ui.TextMain;
        _date.Value = _request.RequestDate == default ? DateTime.Today : _request.RequestDate;
        _title.Text = _request.Title;
        _body.Text = _request.Body ?? "";
        _remarks.Text = _request.Remarks ?? "";
        _amount.Value = Math.Min(_amount.Maximum, Math.Max(0m, _request.Amount));

        _amountCaption.Text = _type.AmountCaption;
        _amountCaption.Visible = _type.HasAmount;
        _amount.Visible = _type.HasAmount;

        var idx = _departments.FindIndex(d => d.DeptCode == _request.DeptCode);
        _dept.SelectedIndex = idx >= 0 ? idx : 0;

        foreach (var f in _type.Fields)
        {
            if (!_fieldControls.TryGetValue(f.FieldNo, out var c)) continue;
            _request.Values.TryGetValue(f.FieldNo, out var value);
            SetControlValue(c, f, value);
        }

        _evidence.Bind(_request.RequestId);
        _evidence.ReadOnlyMode = !_request.IsEditable && _request.RequestId != 0;
    }

    private static void SetControlValue(Control c, RequestField f, string? value)
    {
        switch (c)
        {
            case DateTimePicker dp:
                if (DateTime.TryParse(value, out var d)) dp.Value = d;
                break;
            case NumericUpDown n:
                if (decimal.TryParse((value ?? "").Replace(",", ""), out var v))
                    n.Value = Math.Clamp(v, n.Minimum, n.Maximum);
                break;
            case ComboBox cb:
                cb.SelectedItem = value ?? "";
                if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
                break;
            default:
                c.Text = value ?? "";
                break;
        }
    }

    private static string? GetControlValue(Control c) => c switch
    {
        DateTimePicker dp => dp.Value.ToString("yyyy/MM/dd"),
        NumericUpDown n => n.Value.ToString("0.##"),
        ComboBox cb => cb.SelectedItem?.ToString(),
        _ => c.Text,
    };

    private void ApplyToModel()
    {
        _request.RequestDate = _date.Value.Date;
        _request.Title = _title.Text.Trim();
        _request.DeptCode = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;
        _request.DeptName = (_dept.SelectedItem as Department)?.DeptName;
        _request.Amount = _type.HasAmount ? _amount.Value : 0m;
        _request.Body = string.IsNullOrWhiteSpace(_body.Text) ? null : _body.Text.Trim();
        _request.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

        _request.Values.Clear();
        foreach (var (fieldNo, c) in _fieldControls)
            _request.Values[fieldNo] = GetControlValue(c);
    }

    /*================================================================
     * 検証と保存
     *==============================================================*/

    private List<ValidationIssue> Validate_(bool showMessage)
    {
        ApplyToModel();

        List<ValidationIssue> issues;
        try
        {
            issues = _session.General.Validate(_request, _type);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return new List<ValidationIssue>();
        }

        _issues.Items.Clear();
        foreach (var i in issues.OrderByDescending(i => i.IsError)) _issues.Items.Add(i.ToString());
        if (issues.Count == 0) _issues.Items.Add("問題は見つかりませんでした。");

        if (showMessage)
        {
            var errors = issues.Count(i => i.IsError);
            if (errors == 0) Ui.Info(this, "入力内容に問題はありません。");
            else Ui.Warn(this, $"エラーが {errors} 件あります。修正しないと申請できません。");
        }

        return issues;
    }

    private void Save(bool submit)
    {
        ApplyToModel();

        if (string.IsNullOrWhiteSpace(_request.Title))
        {
            Ui.Warn(this, "件名を入力してください。");
            _title.Focus();
            return;
        }

        if (submit)
        {
            var issues = Validate_(showMessage: false);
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
                  string.Join("\n", warns.Select(w => $"・{w.Target} : {w.Message}"))
                : $"この内容で申請しますか?\n\n{_type.TypeName}\n件名 : {_request.Title}" +
                  (_type.HasAmount ? $"\n{_type.AmountCaption} : {_request.Amount:N0} 円" : "");

            if (!Ui.Confirm(this, message, "申請の確認")) return;
        }

        try
        {
            Ui.Busy(this, () =>
            {
                var id = _session.General.Save(_session.CurrentUser, _request);
                _evidence.CommitPending(id);
                if (submit) _session.General.Submit(_session.CurrentUser, id);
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
