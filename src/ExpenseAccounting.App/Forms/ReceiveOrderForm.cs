using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 検収の確認画面。検収日を計上日として起票される仕訳をその場で確認し、
/// 転記まで行うかを選んでから実行する。
/// </summary>
public sealed class ReceiveOrderForm : Form
{
    private readonly Session _session;
    private readonly PurchaseOrder _order;

    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly TextBox _note = new()
    {
        Width = 560, Height = 56, Multiline = true, Font = Ui.FontBase, BorderStyle = BorderStyle.FixedSingle,
    };
    private readonly CheckBox _post = new()
    {
        Text = "検収と同時に仕訳を転記する", AutoSize = true, Font = Ui.FontBase, Checked = true,
    };
    private readonly DataGridView _preview = Ui.Grid();
    private readonly Label _dueDate = new() { Font = Ui.FontBase, ForeColor = Ui.TextMain, AutoSize = true };
    private readonly Label _balance = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    public ReceiveOrderForm(Session session, PurchaseOrder order)
    {
        _session = session;
        _order = order;

        Text = $"検収 - {order.OrderNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(880, 620);

        // Dock=Fill の領域を最初に登録する
        BuildPreview();
        BuildBottom();
        BuildTop();

        _date.Value = DateTime.Today < order.OrderDate ? order.OrderDate : DateTime.Today;
        _date.ValueChanged += (_, _) => RefreshPreview();
        RefreshPreview();
    }

    private void BuildTop()
    {
        var card = Ui.Card("検収の内容");
        card.Dock = DockStyle.Top;
        card.Height = 224;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        Put(Ui.Value($"{_order.OrderNo}   {_order.Title}"), 16, 44);
        Put(Ui.Caption($"発注先 {_order.PartnerName}   発注日 {_order.OrderDate:yyyy/MM/dd}   税込 {_order.Amount:N0} 円"), 16, 68);

        Put(Ui.Caption("検収日 *"), 16, 104);
        Put(_date, 90, 100);
        Put(Ui.Caption("(この日付で費用を計上します)"), 240, 104);

        Put(_dueDate, 16, 134);

        Put(Ui.Caption("検収メモ"), 16, 164);
        Put(_note, 90, 160);

        Controls.Add(card);
    }

    private void BuildPreview()
    {
        var card = Ui.Card("起票される仕訳");
        card.Dock = DockStyle.Fill;

        _preview.Columns.AddRange(
            Ui.Col("DrCr", "貸借", 60),
            Ui.Col("Account", "勘定科目", 180),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 130),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Description", "摘要", 250));
        card.Controls.Add(_preview);

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 32, BackColor = Color.White };
        _balance.Location = new Point(2, 8);
        bar.Controls.Add(_balance);
        card.Controls.Add(bar);

        Controls.Add(card);
    }

    private void BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var ok = Ui.PrimaryButton("検収する", 130);
        ok.Click += (_, _) => Execute();

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flowRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flowRight.Controls.AddRange(new Control[] { ok, cancel });

        var flowLeft = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface, Padding = new Padding(0, 6, 0, 0) };
        flowLeft.Controls.Add(_post);

        bottom.Controls.Add(flowRight);
        bottom.Controls.Add(flowLeft);
        Controls.Add(bottom);
    }

    private void RefreshPreview()
    {
        _preview.Rows.Clear();

        var partner = _session.Master.GetPartner(_order.PartnerCode);
        var due = partner?.CalculateDueDate(_date.Value.Date)
            ?? new DateTime(_date.Value.Year, _date.Value.Month, 1).AddMonths(2).AddDays(-1);
        _dueDate.Text = $"支払期日 {due:yyyy/MM/dd}"
            + (partner is { HasPaymentTerms: true } ? $"   ({partner.PaymentTermsText})" : "   (支払条件が未設定のため翌月末)");

        try
        {
            var journal = _session.Order.PreviewReceiptJournal(_order.PurchaseOrderId, _date.Value.Date);
            var accounts = _session.Master.ListAccounts(activeOnly: false, includeSummary: true)
                .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

            foreach (var l in journal.Lines)
            {
                var name = accounts.TryGetValue(l.AccountCode, out var a) ? a.AccountName : l.AccountCode;
                _preview.Rows.Add(
                    l.DrCr == Codes.Debit ? "借方" : "貸方",
                    $"{l.AccountCode} {name}",
                    l.DeptCode,
                    l.PartnerCode ?? "",
                    l.Amount,
                    l.Description ?? "");
            }

            var dr = journal.Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
            var cr = journal.Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
            _balance.Text = $"借方合計 {dr:N0} 円   貸方合計 {cr:N0} 円" + (dr == cr ? "   貸借一致" : "   ※ 貸借不一致");
            _balance.ForeColor = dr == cr ? Ui.PrimaryDark : Ui.Danger;
        }
        catch (Exception ex)
        {
            _balance.Text = ex.Message;
            _balance.ForeColor = Ui.Danger;
        }
    }

    private void Execute()
    {
        if (!Ui.Confirm(this,
            $"{_order.OrderNo} を検収日 {_date.Value:yyyy/MM/dd} で検収します。\n\n"
            + "費用の仕訳と取引先への債務が作成されます。よろしいですか?"))
        {
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Order.Receive(
                _session.CurrentUser, _order.PurchaseOrderId, _date.Value.Date,
                string.IsNullOrWhiteSpace(_note.Text) ? null : _note.Text.Trim(), _post.Checked));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
