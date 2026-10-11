using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 証書に対する操作 — 決済・割引・裏書譲渡・ファクタリング・不渡・期日の延期。
///
/// やることごとに聞く項目が違うだけで流れは同じなので、1 つの画面にまとめ、
/// 必要な入力だけを出す。
/// </summary>
public sealed class NoteActionForm : Form
{
    public enum Mode { Settle, Discount, Endorse, Factor, Dishonor, Jump }

    private readonly Session _session;
    private readonly Note _note;
    private readonly Mode _mode;

    private readonly DateTimePicker _eventDate = Ui.DatePicker();
    private readonly ComboBox _bank = Ui.Combo(220);
    private readonly NumericUpDown _fee = Ui.Money(150);
    private readonly ComboBox _counter = Ui.Combo(260);
    private readonly ComboBox _payable = Ui.Combo(320);
    private readonly DateTimePicker _newDueDate = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(420);

    private List<Account> _bankAccounts = new();
    private List<Partner> _partners = new();
    private List<NoteTarget> _payables = new();

    public NoteActionForm(Session session, Note note, Mode mode)
    {
        _session = session;
        _note = note;
        _mode = mode;

        Text = mode switch
        {
            Mode.Settle => "決済",
            Mode.Discount => "割引",
            Mode.Endorse => "裏書譲渡",
            Mode.Factor => "ファクタリング (債権譲渡)",
            Mode.Dishonor => "不渡",
            Mode.Jump => "期日の延期",
            _ => "操作",
        };

        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(620, 330);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Ui.ApplyIcon(this);

        Build();
        Load += (_, _) => LoadLists();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private void Build()
    {
        var head = Ui.Card();
        head.SetBounds(14, 12, 590, 66);

        var title = new Label
        {
            Text = $"{_note.NoteNo}　{_note.KindName}{_note.InstrumentName}　" +
                   $"{_note.PartnerName}　{_note.Amount:N0} 円　期日 {_note.DueDate:yyyy-MM-dd}",
            Font = Ui.FontBold,
            ForeColor = Ui.PrimaryDark,
            AutoSize = true,
            Location = new Point(14, 22),
        };
        head.Controls.Add(title);
        Controls.Add(head);

        var card = Ui.Card("入力");
        card.SetBounds(14, 88, 590, 190);

        int x = 14, y = 44;

        Add(card, Ui.Caption("日付"), x, y + 4);
        _eventDate.Value = _mode == Mode.Settle ? _note.DueDate : DateTime.Today;
        Add(card, _eventDate, x + 110, y);
        y += 36;

        if (_mode is Mode.Settle or Mode.Discount or Mode.Factor)
        {
            Add(card, Ui.Caption("入出金の口座"), x, y + 4);
            Add(card, _bank, x + 110, y);
            y += 36;
        }

        if (_mode is Mode.Discount or Mode.Factor)
        {
            Add(card, Ui.Caption(_mode == Mode.Discount ? "割引料" : "手数料"), x, y + 4);
            Add(card, _fee, x + 110, y);
            y += 36;
        }

        if (_mode is Mode.Endorse or Mode.Factor)
        {
            Add(card, Ui.Caption(_mode == Mode.Endorse ? "裏書の相手先" : "譲渡先"), x, y + 4);
            Add(card, _counter, x + 110, y);
            y += 36;
        }

        if (_mode == Mode.Endorse)
        {
            Add(card, Ui.Caption("消し込む債務"), x, y + 4);
            Add(card, _payable, x + 110, y);
            y += 36;
        }

        if (_mode == Mode.Jump)
        {
            Add(card, Ui.Caption("新しい期日"), x, y + 4);
            _newDueDate.Value = _note.DueDate.AddMonths(1);
            Add(card, _newDueDate, x + 110, y);
            y += 36;
        }

        Add(card, Ui.Caption("備考"), x, y + 4);
        Add(card, _remarks, x + 110, y);

        /* C# 版の不具合を修正: カードの高さが 190 で固定のため、項目が 5 つになるファクタリングでは
           備考がカードの下で切れていた。項目の数に合わせて伸ばし、ボタンと画面も下げる。 */
        var cardHeight = Math.Max(190, y + 26 + 14);
        card.Height = cardHeight;
        var buttonY = 88 + cardHeight + 10;
        ClientSize = new Size(620, buttonY + 42);

        Controls.Add(card);

        var ok = Ui.PrimaryButton("実行", 110);
        ok.Location = new Point(374, buttonY);
        ok.Click += (_, _) => Execute();

        var cancel = Ui.NormalButton("やめる", 110);
        cancel.Location = new Point(492, buttonY);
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
            /* 入出金に使う口座 (現金・普通預金・当座預金) */
            _bankAccounts = _session.Master.ListAccounts()
                .Where(a => a.AccountCode is "1110" or "1120" or "1130")
                .ToList();

            _bank.Items.Clear();
            foreach (var a in _bankAccounts) _bank.Items.Add($"{a.AccountCode} {a.AccountName}");
            if (_bankAccounts.Count > 0) _bank.SelectedIndex = 0;

            if (_mode is Mode.Endorse or Mode.Factor)
            {
                _partners = _session.Master.ListPartners();
                _counter.Items.Clear();
                foreach (var p in _partners) _counter.Items.Add($"{p.PartnerCode} {p.PartnerName}");
                if (_partners.Count > 0) _counter.SelectedIndex = 0;

                if (_mode == Mode.Endorse)
                {
                    _counter.SelectedIndexChanged += (_, _) => LoadPayables();
                    LoadPayables();
                }
            }
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void LoadPayables()
    {
        try
        {
            var code = _counter.SelectedIndex >= 0 ? _partners[_counter.SelectedIndex].PartnerCode : null;
            _payables = _session.Notes.OpenPayables(code);

            _payable.Items.Clear();
            _payable.Items.Add("消し込まない");
            foreach (var p in _payables)
                _payable.Items.Add($"{p.TargetNo} {p.DueDate:yyyy-MM-dd} {p.Outstanding:N0}円");
            _payable.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /*================================================================
     * 実行
     *==============================================================*/

    private void Execute()
    {
        var bank = _bank.SelectedIndex >= 0 ? _bankAccounts[_bank.SelectedIndex].AccountCode : null;
        var counter = _counter.SelectedIndex >= 0 && _partners.Count > 0
            ? _partners[_counter.SelectedIndex].PartnerCode : null;
        var payableId = _mode == Mode.Endorse && _payable.SelectedIndex > 0
            ? _payables[_payable.SelectedIndex - 1].TargetId
            : (int?)null;
        var remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();
        var user = _session.CurrentUser;
        var date = _eventDate.Value.Date;

        try
        {
            Ui.Busy(this, () =>
            {
                switch (_mode)
                {
                    case Mode.Settle:
                        _session.Notes.Settle(user, _note.NoteId, date, bank, remarks);
                        break;
                    case Mode.Discount:
                        _session.Notes.Discount(user, _note.NoteId, date, bank, _fee.Value, remarks);
                        break;
                    case Mode.Endorse:
                        _session.Notes.Endorse(user, _note.NoteId, date, counter ?? "", payableId, remarks);
                        break;
                    case Mode.Factor:
                        _session.Notes.Factor(user, _note.NoteId, date, bank, _fee.Value, counter, remarks);
                        break;
                    case Mode.Dishonor:
                        _session.Notes.Dishonor(user, _note.NoteId, date, remarks);
                        break;
                    case Mode.Jump:
                        _session.Notes.Jump(user, _note.NoteId, date, _newDueDate.Value.Date, remarks);
                        break;
                }
            });

            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
