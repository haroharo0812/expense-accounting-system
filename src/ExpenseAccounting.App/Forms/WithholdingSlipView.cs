using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 源泉徴収票。その年に確定した給与を社員ごとに集計して作る。
/// 年末調整の各種控除 (生命保険料控除・住宅借入金等特別控除など) は扱わないため、
/// 所得控除は社会保険料・基礎控除・扶養控除だけで組み立てている。
/// </summary>
public sealed class WithholdingSlipView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<WithholdingSlip> _rows = new();

    public WithholdingSlipView(Session session) : base(session)
    {
        var header = Ui.PageHeader("源泉徴収票",
            "その年に確定した給与を集計して作ります。年末調整の控除は含みません (制約事項を参照)。");

        var card = Ui.Card("源泉徴収票");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("No", "社員番号", 90),
            Ui.Col("Name", "氏名", 130),
            Ui.Col("Position", "役職", 100),
            Ui.MoneyCol("Payment", "支払金額", 130),
            Ui.MoneyCol("EmpDed", "給与所得控除額", 140),
            Ui.MoneyCol("After", "給与所得控除後", 140),
            Ui.MoneyCol("Social", "社会保険料等", 130),
            Ui.MoneyCol("DedTotal", "所得控除の合計", 140),
            Ui.MoneyCol("Tax", "源泉徴収税額", 130),
            Ui.Col("Dep", "扶養", 60, rightAlign: true),
            Ui.Col("Spouse", "配偶者", 78),
            Ui.Col("Status", "状態", 70));

        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ShowSlip(); };
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var label = Ui.Caption("対象年");
        label.Location = new Point(0, 14);
        panel.Controls.Add(label);

        for (var y = DateTime.Today.Year - 3; y <= DateTime.Today.Year; y++) _year.Items.Add(y);
        _year.SelectedItem = DateTime.Today.Year;
        _year.Location = new Point(56, 10);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_year);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var create = Ui.PrimaryButton("集計して作成", 130);
        create.Click += (_, _) => Create();

        var view = Ui.NormalButton("表示・印刷", 110);
        view.Click += (_, _) => ShowSlip();

        var fix = Ui.NormalButton("確定", 80);
        fix.Click += (_, _) => Fix();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { create, view, fix, csv });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 560, 48, 36);
        return bottom;
    }

    public override void ReloadData()
    {
        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        _rows = Ui.BusyResult(this, () => Session.Payroll.ListSlips(year));

        _grid.Rows.Clear();
        foreach (var s in _rows)
        {
            var i = _grid.Rows.Add(
                s.EmployeeNo ?? "", s.EmployeeName ?? "", s.PositionName ?? "",
                s.PaymentAmount, s.EmploymentDeduction, s.IncomeAfterDeduction,
                s.SocialInsurance, s.DeductionTotal, s.WithholdingTax,
                s.DependentCount, s.HasSpouse ? "有" : "無", s.StatusName);

            _grid.Rows[i].Tag = s.SlipId;
        }

        _summary.Text = _rows.Count == 0
            ? $"{year}年の源泉徴収票はまだありません。「集計して作成」を押します。"
            : $"{_rows.Count} 名 / 支払金額 {_rows.Sum(s => s.PaymentAmount):N0} 円 / 源泉徴収税額 {_rows.Sum(s => s.WithholdingTax):N0} 円";
    }

    private WithholdingSlip? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id) return null;
        return _rows.FirstOrDefault(s => s.SlipId == id);
    }

    private void Create()
    {
        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);

        if (!Ui.Confirm(this, $"{year}年に確定した給与を集計して源泉徴収票を作ります。よろしいですか?")) return;

        try
        {
            var created = Ui.BusyResult(this, () => Session.Payroll.CreateWithholdingSlips(Session.CurrentUser, year));
            ReloadData();
            Ui.Info(this, created == 0
                ? "新しく作る対象がありませんでした (すべて確定済みです)。"
                : $"{created} 名分を作成しました。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void ShowSlip()
    {
        if (Selected() is not { } s)
        {
            Ui.Warn(this, "表示する源泉徴収票を選んでください。");
            return;
        }

        using var form = new WithholdingSlipForm(Session, s);
        form.ShowDialog(this);
    }

    private void Fix()
    {
        if (Selected() is not { } s)
        {
            Ui.Warn(this, "確定する源泉徴収票を選んでください。");
            return;
        }

        if (s.Status == Codes.SlipFixed)
        {
            Ui.Warn(this, "この源泉徴収票は既に確定しています。");
            return;
        }

        if (!Ui.Confirm(this, $"{s.EmployeeName} の源泉徴収票を確定します。以後、集計し直しの対象から外れます。よろしいですか?")) return;

        try
        {
            Ui.Busy(this, () => Session.Payroll.FixSlip(Session.CurrentUser, s.SlipId));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Export()
    {
        if (_rows.Count == 0)
        {
            Ui.Warn(this, "出力する源泉徴収票がありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"源泉徴収票_{_year.SelectedItem}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_grid, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}

/// <summary>源泉徴収票 1 枚の表示と印刷。</summary>
public sealed class WithholdingSlipForm : Form
{
    private readonly Session _session;
    private readonly WithholdingSlip _slip;

    public WithholdingSlipForm(Session session, WithholdingSlip slip)
    {
        _session = session;
        _slip = slip;

        Text = $"源泉徴収票 - {slip.TargetYear}年 {slip.EmployeeName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(760, 560);
        MinimumSize = new Size(700, 500);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader($"{slip.TargetYear}年分 給与所得の源泉徴収票",
            session.Config.GetValueOrDefault(Codes.CfgCompanyName, "")));
    }

    private Control BuildBody()
    {
        var card = Ui.Card("内容");
        card.Dock = DockStyle.Fill;

        var grid = Ui.Grid();
        grid.Columns.AddRange(
            Ui.Col("Item", "項目", 260),
            Ui.MoneyCol("Amount", "金額", 160),
            Ui.Col("Note", "説明", 300));

        grid.Rows.Add("支払金額", _slip.PaymentAmount, "課税対象の支給の年間合計");
        grid.Rows.Add("給与所得控除額", _slip.EmploymentDeduction, "支払金額から自動で求めた額");
        grid.Rows.Add("給与所得控除後の金額", _slip.IncomeAfterDeduction, "支払金額 − 給与所得控除額");
        grid.Rows.Add("社会保険料等の金額", _slip.SocialInsurance, "健康保険・厚生年金・雇用保険の本人負担分");
        grid.Rows.Add("所得控除の額の合計額", _slip.DeductionTotal, "社会保険料 + 基礎控除 + 扶養控除");
        grid.Rows.Add("課税される所得金額", _slip.TaxableIncome, "給与所得控除後 − 所得控除の合計");
        grid.Rows.Add("源泉徴収税額", _slip.WithholdingTax, "毎月徴収した源泉所得税の合計");

        grid.Rows[^1].DefaultCellStyle.Font = Ui.FontBold;

        card.Controls.Add(grid);

        var info = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = Color.White };
        void Add(Control c, int x, int y)
        {
            c.Location = new Point(x, y);
            info.Controls.Add(c);
        }

        Add(Ui.Caption("氏名"), 12, 10);
        Add(Ui.Value($"{_slip.EmployeeName}  ({_slip.EmployeeKana})"), 70, 10);
        Add(Ui.Caption("役職"), 380, 10);
        Add(Ui.Value(_slip.PositionName ?? ""), 430, 10);
        Add(Ui.Caption("住所"), 12, 34);
        Add(Ui.Value(_slip.Address ?? ""), 70, 34);
        Add(Ui.Caption("控除対象扶養親族"), 380, 34);
        Add(Ui.Value($"{_slip.DependentCount} 人 / 配偶者 {(_slip.HasSpouse ? "有" : "無")}"), 500, 34);

        card.Controls.Add(info);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var print = Ui.NormalButton("印刷", 90);
        print.Click += (_, _) => Print();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { print, close });
        bottom.Controls.Add(flow);
        return bottom;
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

    private void Draw(Graphics g, Rectangle bounds)
    {
        using var title = new Font("Yu Gothic UI", 15f, FontStyle.Bold);
        using var head = new Font("Yu Gothic UI", 10f, FontStyle.Bold);
        using var body = new Font("Yu Gothic UI", 10f);
        var right = new StringFormat { Alignment = StringAlignment.Far };

        var y = (float)bounds.Top;
        g.DrawString($"{_slip.TargetYear}年分  給与所得の源泉徴収票", title, Brushes.Black, bounds.Left, y);
        y += 34;

        g.DrawString($"支払を受ける者   {_slip.EmployeeName}   ({_slip.EmployeeKana})", body, Brushes.Black, bounds.Left, y);
        y += 20;
        g.DrawString($"住所   {_slip.Address}", body, Brushes.Black, bounds.Left, y);
        y += 20;
        g.DrawString($"支払者   {_session.Config.GetValueOrDefault(Codes.CfgCompanyName, "")}", body, Brushes.Black, bounds.Left, y);
        y += 30;

        void Line(string label, decimal amount, Font font)
        {
            g.DrawString(label, font, Brushes.Black, bounds.Left, y);
            g.DrawString($"{amount:N0} 円", font, Brushes.Black, new RectangleF(bounds.Left, y, bounds.Width, 22), right);
            y += 24;
        }

        Line("支払金額", _slip.PaymentAmount, body);
        Line("給与所得控除額", _slip.EmploymentDeduction, body);
        Line("給与所得控除後の金額", _slip.IncomeAfterDeduction, body);
        Line("社会保険料等の金額", _slip.SocialInsurance, body);
        Line("所得控除の額の合計額", _slip.DeductionTotal, body);
        Line("課税される所得金額", _slip.TaxableIncome, body);

        g.DrawLine(Pens.Black, bounds.Left, y, bounds.Right, y);
        y += 6;
        Line("源泉徴収税額", _slip.WithholdingTax, head);

        y += 20;
        g.DrawString($"控除対象扶養親族の数 {_slip.DependentCount} 人   控除対象配偶者 {(_slip.HasSpouse ? "有" : "無")}",
            body, Brushes.Black, bounds.Left, y);
    }
}
