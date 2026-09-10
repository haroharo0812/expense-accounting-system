using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 請求書の発行確認。起票される売上・売掛金の仕訳を確認してから発行する。
/// </summary>
public sealed class IssueInvoiceForm : Form
{
    private readonly Session _session;
    private readonly Invoice _invoice;

    private readonly CheckBox _post = new()
    {
        Text = "発行と同時に仕訳を転記する", AutoSize = true, Font = Ui.FontBase, Checked = true,
    };
    private readonly DataGridView _preview = Ui.Grid();
    private readonly Label _balance = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    public IssueInvoiceForm(Session session, Invoice invoice)
    {
        _session = session;
        _invoice = invoice;

        Text = $"請求書の発行 - {invoice.InvoiceNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(880, 560);

        BuildPreview();
        BuildBottom();
        BuildTop();

        RefreshPreview();
    }

    private void BuildTop()
    {
        var card = Ui.Card("発行する請求書");
        card.Dock = DockStyle.Top;
        card.Height = 148;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        Put(Ui.Value($"{_invoice.InvoiceNo}   {_invoice.Title}"), 16, 44);
        Put(Ui.Caption($"得意先 {_invoice.PartnerName}   請求日 {_invoice.InvoiceDate:yyyy/MM/dd}   入金期日 {_invoice.DueDate:yyyy/MM/dd}"), 16, 68);
        Put(Ui.Caption($"請求金額 (税込) {_invoice.Amount:N0} 円   税抜 {_invoice.NetAmount:N0} 円   消費税 {_invoice.TaxAmount:N0} 円"), 16, 92);

        var note = new Label
        {
            Text = "発行すると売上と売掛金が計上され、入金業務の消込対象になります。",
            Font = Ui.FontSub,
            ForeColor = Ui.TextSub,
            AutoSize = true,
            Location = new Point(16, 116),
        };
        card.Controls.Add(note);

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

        var ok = Ui.PrimaryButton("発行する", 130);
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

        try
        {
            var journal = _session.Invoice.PreviewSalesJournal(_invoice.InvoiceId);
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
            $"{_invoice.InvoiceNo} を発行します。\n\n売上と売掛金が計上されます。よろしいですか?"))
        {
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Invoice.Issue(_session.CurrentUser, _invoice.InvoiceId, _post.Checked));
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
