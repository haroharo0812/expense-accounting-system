using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 給与明細書。支給と控除を左右に並べ、差引支給額で締める。
/// 印刷は既定のプリンタへ 1 枚で出す。
/// </summary>
public sealed class PaySlipForm : Form
{
    private readonly Session _session;
    private readonly Payroll _payroll;
    private readonly PayrollDetail _detail;

    private readonly DataGridView _earnings = Ui.Grid();
    private readonly DataGridView _deductions = Ui.Grid();

    public PaySlipForm(Session session, Payroll payroll, PayrollDetail detail)
    {
        _session = session;
        _payroll = payroll;
        _detail = detail;

        Text = $"給与明細 - {payroll.PeriodText} {detail.EmployeeName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(860, 640);
        MinimumSize = new Size(760, 560);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("給与明細書",
            $"{session.Config.GetValueOrDefault(Codes.CfgCompanyName, "")} {payroll.PeriodText} (支給日 {payroll.PayDate:yyyy年M月d日})"));

        Load();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        void Add(Control c, int x, int y)
        {
            c.Location = new Point(x, y);
            top.Controls.Add(c);
        }

        Add(Ui.Caption("社員番号"), 16, 14);
        Add(Ui.Value(_detail.EmployeeNo ?? ""), 90, 14);
        Add(Ui.Caption("氏名"), 210, 14);
        Add(Ui.Value(_detail.EmployeeName ?? ""), 260, 14);
        Add(Ui.Caption("所属"), 430, 14);
        Add(Ui.Value(_detail.DeptName ?? ""), 480, 14);

        Add(Ui.Caption("勤務日数"), 16, 42);
        Add(Ui.Value($"{_detail.WorkDays:0.#} 日"), 90, 42);
        Add(Ui.Caption("時間外"), 210, 42);
        Add(Ui.Value($"{_detail.OvertimeHours:0.#} 時間"), 260, 42);
        Add(Ui.Caption("標準報酬月額"), 430, 42);
        Add(Ui.Value($"{_detail.InsuranceBase:N0} 円"), 520, 42);

        return top;
    }

    private Control BuildBody()
    {
        // 支給と控除を左右に半分ずつ並べる (SplitContainer は幅が確定するまで
        // SplitterDistance が効かないので、割合の決まった TableLayoutPanel を使う)
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Ui.Surface, ColumnCount = 2, RowCount = 1,
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var earnCard = Ui.Card("支給");
        earnCard.Dock = DockStyle.Fill;
        _earnings.Columns.AddRange(
            Ui.Col("Item", "項目", 200),
            Ui.MoneyCol("Amount", "金額", 140));
        earnCard.Controls.Add(_earnings);

        var dedCard = Ui.Card("控除");
        dedCard.Dock = DockStyle.Fill;
        _deductions.Columns.AddRange(
            Ui.Col("Item", "項目", 200),
            Ui.MoneyCol("Amount", "金額", 140));
        dedCard.Controls.Add(_deductions);

        split.Controls.Add(earnCard, 0, 0);
        split.Controls.Add(dedCard, 1, 0);
        return split;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 86, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var total = new Label
        {
            Font = Ui.FontBigNum, ForeColor = Ui.Primary, AutoSize = true,
            Text = $"差引支給額 {_detail.NetPay:N0} 円",
            Location = new Point(4, 4),
        };

        var breakdown = new Label
        {
            Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(6, 42),
            Text = $"支給合計 {_detail.TotalEarning:N0} 円 (うち課税 {_detail.TaxableEarning:N0} 円 / 非課税 {_detail.NonTaxableEarning:N0} 円) "
                 + $"− 控除合計 {_detail.TotalDeduction:N0} 円 (うち社会保険料 {_detail.SocialInsurance:N0} 円)",
        };

        var print = Ui.NormalButton("印刷", 90);
        print.Click += (_, _) => Print();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { print, close });

        bottom.Controls.Add(flow);
        bottom.Controls.Add(breakdown);
        bottom.Controls.Add(total);
        return bottom;
    }

    private new void Load()
    {
        foreach (var l in _detail.Earnings) _earnings.Rows.Add(l.PayItemName ?? l.PayItemCode, l.Amount);
        _earnings.Rows.Add("支給合計", _detail.TotalEarning);
        _earnings.Rows[^1].DefaultCellStyle.Font = Ui.FontBold;

        foreach (var l in _detail.Deductions) _deductions.Rows.Add(l.PayItemName ?? l.PayItemCode, l.Amount);
        _deductions.Rows.Add("控除合計", _detail.TotalDeduction);
        _deductions.Rows[^1].DefaultCellStyle.Font = Ui.FontBold;
    }

    private void Print()
    {
        try
        {
            var doc = new System.Drawing.Printing.PrintDocument();
            doc.PrintPage += (_, e) => Draw(e.Graphics!, e.MarginBounds);

            using var preview = new PrintPreviewDialog { Document = doc, Width = 900, Height = 700 };
            Ui.ApplyIcon(preview);
            preview.ShowDialog(this);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>1 枚に収まる形で明細を描く。</summary>
    private void Draw(Graphics g, Rectangle bounds)
    {
        using var title = new Font("Yu Gothic UI", 16f, FontStyle.Bold);
        using var head = new Font("Yu Gothic UI", 10f, FontStyle.Bold);
        using var body = new Font("Yu Gothic UI", 10f);
        var right = new StringFormat { Alignment = StringAlignment.Far };

        var y = (float)bounds.Top;
        var company = _session.Config.GetValueOrDefault(Codes.CfgCompanyName, "");

        g.DrawString("給 与 明 細 書", title, Brushes.Black, bounds.Left, y);
        y += 34;
        g.DrawString($"{company}   {_payroll.PeriodText}   支給日 {_payroll.PayDate:yyyy年M月d日}", body, Brushes.Black, bounds.Left, y);
        y += 26;
        g.DrawString($"社員番号 {_detail.EmployeeNo}   氏名 {_detail.EmployeeName}   所属 {_detail.DeptName}", body, Brushes.Black, bounds.Left, y);
        y += 22;
        g.DrawString($"勤務日数 {_detail.WorkDays:0.#} 日   時間外 {_detail.OvertimeHours:0.#} 時間   標準報酬月額 {_detail.InsuranceBase:N0} 円",
            body, Brushes.Black, bounds.Left, y);
        y += 30;

        var colWidth = bounds.Width / 2f - 20;
        var leftX = (float)bounds.Left;
        var rightX = bounds.Left + colWidth + 40;

        g.DrawString("支給", head, Brushes.Black, leftX, y);
        g.DrawString("控除", head, Brushes.Black, rightX, y);
        y += 20;

        var lineY = y;
        foreach (var l in _detail.Earnings)
        {
            g.DrawString(l.PayItemName, body, Brushes.Black, leftX, lineY);
            g.DrawString($"{l.Amount:N0}", body, Brushes.Black, new RectangleF(leftX, lineY, colWidth, 20), right);
            lineY += 20;
        }
        g.DrawLine(Pens.Black, leftX, lineY, leftX + colWidth, lineY);
        lineY += 4;
        g.DrawString("支給合計", head, Brushes.Black, leftX, lineY);
        g.DrawString($"{_detail.TotalEarning:N0}", head, Brushes.Black, new RectangleF(leftX, lineY, colWidth, 20), right);

        var dedY = y;
        foreach (var l in _detail.Deductions)
        {
            g.DrawString(l.PayItemName, body, Brushes.Black, rightX, dedY);
            g.DrawString($"{l.Amount:N0}", body, Brushes.Black, new RectangleF(rightX, dedY, colWidth, 20), right);
            dedY += 20;
        }
        g.DrawLine(Pens.Black, rightX, dedY, rightX + colWidth, dedY);
        dedY += 4;
        g.DrawString("控除合計", head, Brushes.Black, rightX, dedY);
        g.DrawString($"{_detail.TotalDeduction:N0}", head, Brushes.Black, new RectangleF(rightX, dedY, colWidth, 20), right);

        var bottomY = Math.Max(lineY, dedY) + 40;
        g.DrawString("差引支給額", title, Brushes.Black, leftX, bottomY);
        g.DrawString($"{_detail.NetPay:N0} 円", title, Brushes.Black,
            new RectangleF(leftX, bottomY, bounds.Width, 40), right);
    }
}
