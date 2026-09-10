using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>経費精算から起票される仕訳のプレビュー。計上日を指定して確定する。</summary>
public sealed class JournalPreviewForm : Form
{
    private readonly Session _session;
    private readonly int _requestId;
    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.PrimaryDark, AutoSize = false, Width = 700, Height = 24 };
    private readonly Label _periodInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false, Width = 700, Height = 20 };

    public DateTime JournalDate => _date.Value.Date;

    public JournalPreviewForm(Session session, int requestId)
    {
        _session = session;
        _requestId = requestId;

        Text = "仕訳プレビュー";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(880, 520);
        MinimumSize = new Size(880, 520);
        Padding = new Padding(16, 12, 16, 12);

        var header = Ui.PageHeader("仕訳プレビュー", "計上日を確認して「起票する」を押すと、未転記の仕訳が作成されます。");

        var top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Ui.Surface };
        var cap = Ui.Caption("計上日");
        cap.Location = new Point(2, 12);
        top.Controls.Add(cap);
        _date.Location = new Point(56, 8);
        _date.ValueChanged += (_, _) => Refresh_();
        top.Controls.Add(_date);

        _periodInfo.Location = new Point(212, 12);
        top.Controls.Add(_periodInfo);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("DrCr", "貸借", 50),
            Ui.Col("Account", "勘定科目", 180),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 140),
            Ui.MoneyCol("Debit", "借方金額"),
            Ui.MoneyCol("Credit", "貸方金額"),
            Ui.Col("Description", "摘要", 240));
        card.Controls.Add(_grid);
        card.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 8, BackColor = Color.White });

        _summary.Dock = DockStyle.Bottom;
        card.Controls.Add(_summary);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 50, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };
        var ok = Ui.PrimaryButton("起票する", 110);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);

        AcceptButton = ok;
        CancelButton = cancel;

        InitDate();
        Refresh_();
    }

    private void InitDate()
    {
        try
        {
            var req = _session.Expense.Get(_requestId);
            _date.Value = (req?.CompletedAt ?? req?.RequestDate ?? DateTime.Today).Date;
        }
        catch
        {
            _date.Value = DateTime.Today;
        }
    }

    private void Refresh_()
    {
        _grid.Rows.Clear();

        try
        {
            var j = _session.ExpenseJournal.PreviewJournal(_requestId, _date.Value.Date);
            foreach (var l in j.Lines)
            {
                _grid.Rows.Add(
                    l.DrCrName, $"{l.AccountCode} {l.AccountName}", l.DeptCode, l.PartnerName ?? "",
                    l.IsDebit ? l.Amount : 0m, l.IsDebit ? 0m : l.Amount, l.Description ?? "");
            }

            _summary.Text = $"　借方合計 {j.TotalDebit:N0} 円      貸方合計 {j.TotalCredit:N0} 円" +
                            (j.IsBalanced ? "      貸借一致" : "      ※ 貸借不一致");
            _summary.ForeColor = j.IsBalanced ? Ui.PrimaryDark : Ui.Danger;
        }
        catch (Exception ex)
        {
            _summary.Text = "　" + ex.Message;
            _summary.ForeColor = Ui.Danger;
        }

        var period = _session.Master.FindPeriodByDate(_date.Value.Date);
        if (period is null)
        {
            _periodInfo.Text = "この日付を含む会計期間が登録されていません。";
            _periodInfo.ForeColor = Ui.Danger;
        }
        else
        {
            _periodInfo.Text = $"{period.DisplayName} : {(period.IsClosed ? "締め済み — この日付では起票できません" : "オープン")}";
            _periodInfo.ForeColor = period.IsClosed ? Ui.Danger : Ui.TextSub;
        }
    }
}
