using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 証書の登録 — 受取と振出。
///
/// 上半分に券面の内容、下半分に消し込む請求書 / 債務を出す。
/// 消し込む額は一覧の中で直接入れる。
/// 受取と振出で聞く項目がわずかに違うだけなので、1 つの画面にしている。
/// </summary>
public sealed class NoteEditForm : Form
{
    private readonly Session _session;
    private readonly string _kind;
    private readonly bool _isReceive;

    private readonly ComboBox _instrument = Ui.Combo(180);
    private readonly ComboBox _partner = Ui.Combo(260);
    private readonly TextBox _draftNo = Ui.Text(160);
    private readonly DateTimePicker _issueDate = Ui.DatePicker();
    private readonly DateTimePicker _dueDate = Ui.DatePicker();
    private readonly NumericUpDown _amount = Ui.Money(150);
    private readonly TextBox _drawer = Ui.Text(200);
    private readonly TextBox _bank = Ui.Text(160);
    private readonly TextBox _branch = Ui.Text(140);
    private readonly TextBox _remarks = Ui.Text(520);

    private readonly DataGridView _targets = Ui.Grid();
    private readonly Label _pickedTotal = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
    };

    private List<Partner> _partners = new();
    private List<NoteTarget> _targetRows = new();

    public NoteEditForm(Session session, string kind)
    {
        _session = session;
        _kind = kind;
        _isReceive = kind == Codes.NoteReceivable;

        Text = _isReceive ? "受取の登録" : "振出の登録";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(940, 620);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Ui.ApplyIcon(this);

        BuildHeader();
        BuildTargets();
        BuildButtons();

        Load += (_, _) => LoadLists();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private void BuildHeader()
    {
        var card = Ui.Card("券面の内容");
        card.SetBounds(14, 12, 910, 190);

        int x = 14, y = 44;

        Add(card, Ui.Caption("種類"), x, y + 4);
        _instrument.Items.AddRange(new object[] { "手形", "でんさい (電子記録債権)", "ファクタリング", "小切手" });
        _instrument.SelectedIndex = 0;
        Add(card, _instrument, x + 90, y);

        Add(card, Ui.Caption(_isReceive ? "振出人 (得意先)" : "受取人 (仕入先)"), x + 300, y + 4);
        Add(card, _partner, x + 420, y);

        y += 38;
        Add(card, Ui.Caption("手形番号"), x, y + 4);
        _draftNo.PlaceholderText = "券面の番号・記録番号";
        Add(card, _draftNo, x + 90, y);

        Add(card, Ui.Caption(_isReceive ? "受取日" : "振出日"), x + 300, y + 4);
        _issueDate.Value = DateTime.Today;
        Add(card, _issueDate, x + 420, y);

        Add(card, Ui.Caption("支払期日"), x + 570, y + 4);
        _dueDate.Value = DateTime.Today.AddMonths(3);
        Add(card, _dueDate, x + 650, y);

        y += 38;
        Add(card, Ui.Caption("金額"), x, y + 4);
        Add(card, _amount, x + 90, y);

        if (_isReceive)
        {
            Add(card, Ui.Caption("振出人名"), x + 300, y + 4);
            Add(card, _drawer, x + 420, y);

            y += 38;
            Add(card, Ui.Caption("支払場所"), x, y + 4);
            _bank.PlaceholderText = "銀行名";
            Add(card, _bank, x + 90, y);
            _branch.PlaceholderText = "支店名";
            Add(card, _branch, x + 260, y);

            Add(card, Ui.Caption("備考"), x + 420, y + 4);
            Add(card, _remarks, x + 470, y);
            _remarks.Width = 400;
        }
        else
        {
            y += 38;
            Add(card, Ui.Caption("備考"), x, y + 4);
            Add(card, _remarks, x + 90, y);
        }

        Controls.Add(card);
    }

    private void BuildTargets()
    {
        var card = Ui.Card(_isReceive ? "消し込む請求書" : "消し込む債務");
        card.SetBounds(14, 212, 910, 340);

        _targets.Columns.AddRange(
            Ui.Col("No", "伝票番号", 150),
            Ui.Col("Partner", "取引先", 190),
            Ui.Col("DueDate", "期日", 100),
            Ui.MoneyCol("Amount", "金額"),
            Ui.MoneyCol("Outstanding", "残額"),
            Ui.MoneyCol("Applied", "充当額"));

        /* 充当額だけ直接入力できるようにする */
        foreach (DataGridViewColumn c in _targets.Columns) c.ReadOnly = true;
        _targets.Columns["Applied"]!.ReadOnly = false;
        _targets.ReadOnly = false;
        _targets.EditMode = DataGridViewEditMode.EditOnEnter;

        _targets.CellEndEdit += (_, _) => UpdateTotal();
        _targets.Dock = DockStyle.Fill;

        card.Controls.Add(_targets);

        /* C# 版の不具合を修正: (16, 316) に置いていたため、表の 2 行目に重なっていた。
           表の下 (登録ボタンの段の左) に置く。 */
        _pickedTotal.Location = new Point(16, 578);
        Controls.Add(card);
        Controls.Add(_pickedTotal);
        _pickedTotal.BringToFront();
    }

    private void BuildButtons()
    {
        var ok = Ui.PrimaryButton("登録", 110);
        ok.Location = new Point(694, 570);
        ok.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("やめる", 110);
        cancel.Location = new Point(812, 570);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Controls.Add(ok);
        Controls.Add(cancel);
        CancelButton = cancel;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadLists()
    {
        try
        {
            _partners = _session.Master.ListPartners();
            _partner.Items.Clear();
            foreach (var p in _partners) _partner.Items.Add($"{p.PartnerCode} {p.PartnerName}");
            if (_partners.Count > 0) _partner.SelectedIndex = 0;

            _partner.SelectedIndexChanged += (_, _) => LoadTargets();
            LoadTargets();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void LoadTargets()
    {
        try
        {
            var code = _partner.SelectedIndex >= 0
                ? _partners[_partner.SelectedIndex].PartnerCode : null;

            _targetRows = _isReceive
                ? _session.Notes.OpenInvoices(code)
                : _session.Notes.OpenPayables(code);

            _targets.Rows.Clear();
            foreach (var t in _targetRows)
            {
                Ui.AddRow(_targets, t.TargetNo, t.PartnerName, t.DueDate.ToString("yyyy-MM-dd"),
                          t.Amount, t.Outstanding, null);
            }

            UpdateTotal();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void UpdateTotal()
    {
        var total = Picked().Sum(a => a.AppliedAmount);
        var face = _amount.Value;

        _pickedTotal.Text = $"充当の合計 {total:N0} 円 / 券面 {face:N0} 円";
        _pickedTotal.ForeColor = total > face ? Ui.Danger : Ui.TextSub;
    }

    /// <summary>一覧に入れた充当額を拾う。</summary>
    private List<NoteApplication> Picked()
    {
        var list = new List<NoteApplication>();

        for (var i = 0; i < _targets.Rows.Count && i < _targetRows.Count; i++)
        {
            var v = _targets.Rows[i].Cells["Applied"].Value;
            if (v is null || !decimal.TryParse(v.ToString(), out var amount) || amount <= 0m) continue;

            list.Add(new NoteApplication
            {
                TargetType = _targetRows[i].TargetType,
                TargetId = _targetRows[i].TargetId,
                AppliedAmount = amount,
            });
        }

        return list;
    }

    /*================================================================
     * 登録
     *==============================================================*/

    private void Save()
    {
        if (_partner.SelectedIndex < 0)
        {
            Ui.Warn(this, "取引先を選んでください。");
            return;
        }

        var note = new Note
        {
            NoteKind = _kind,
            InstrumentType = _instrument.SelectedIndex switch
            {
                1 => Codes.InstDensai,
                2 => Codes.InstFactoring,
                3 => Codes.InstCheck,
                _ => Codes.InstBill,
            },
            PartnerCode = _partners[_partner.SelectedIndex].PartnerCode,
            DraftNo = Trim(_draftNo.Text),
            IssueDate = _issueDate.Value.Date,
            DueDate = _dueDate.Value.Date,
            Amount = _amount.Value,
            DrawerName = Trim(_drawer.Text),
            PayerBankName = Trim(_bank.Text),
            PayerBranchName = Trim(_branch.Text),
            Remarks = Trim(_remarks.Text),
        };

        var apps = Picked();

        try
        {
            Ui.Busy(this, () =>
            {
                if (_isReceive) _session.Notes.Receive(_session.CurrentUser, note, apps);
                else _session.Notes.Issue(_session.CurrentUser, note, apps);
            });

            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private static string? Trim(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
