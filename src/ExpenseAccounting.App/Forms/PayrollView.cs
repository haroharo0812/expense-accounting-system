using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 給与計算。左に年月ごとの給与、右に社員ごとの計算結果を出す。
///
///   年月を作る → 計算する → 勤務日数と時間外時間を直して再計算する → 確定する
///
/// 確定すると金額が固定され、給与仕訳が起票される。
/// </summary>
public sealed class PayrollView : ViewBase
{
    private readonly DataGridView _payrolls = Ui.Grid();
    private readonly DataGridView _details = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };

    private List<Payroll> _rows = new();
    private Payroll? _current;

    public PayrollView(Session session) : base(session)
    {
        var header = Ui.PageHeader("給与計算",
            "月ごとに給与を計算します。勤務日数と時間外時間を入れて再計算し、確定すると給与仕訳が起票されます。");

        var listCard = Ui.Card("対象年月");
        listCard.Dock = DockStyle.Left;
        listCard.Width = 420;

        _payrolls.Columns.AddRange(
            Ui.Col("Period", "対象", 110),
            Ui.Col("PayDate", "支給日", 96),
            Ui.Col("Count", "人数", 56, rightAlign: true),
            Ui.MoneyCol("Net", "差引支給額", 120),
            Ui.Col("Status", "状態", 70));
        _payrolls.SelectionChanged += (_, _) => LoadDetails();
        listCard.Controls.Add(_payrolls);

        var detailCard = Ui.Card("社員ごとの計算結果");
        detailCard.Dock = DockStyle.Fill;

        _details.Columns.AddRange(
            Ui.Col("No", "社員番号", 90),
            Ui.Col("Name", "氏名", 120),
            Ui.Col("Dept", "所属", 100),
            Ui.Col("Days", "勤務日数", 84, rightAlign: true),
            Ui.Col("Hours", "時間外", 72, rightAlign: true),
            Ui.MoneyCol("Earning", "支給合計", 110),
            Ui.MoneyCol("Base", "標準報酬", 110),
            Ui.MoneyCol("Health", "健康保険", 100),
            Ui.MoneyCol("Pension", "厚生年金", 100),
            Ui.MoneyCol("EmpIns", "雇用保険", 90),
            Ui.MoneyCol("Tax", "源泉所得税", 105),
            Ui.MoneyCol("ResTax", "住民税", 95),
            Ui.MoneyCol("Deduction", "控除合計", 110),
            Ui.MoneyCol("Net", "差引支給額", 115));

        _details.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ShowSlip(); };
        detailCard.Controls.Add(_details);

        Controls.Add(detailCard);
        Controls.Add(listCard);
        Controls.Add(BuildBottom());
        Controls.Add(header);
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("対象年月を作成", 130);
        newBtn.Click += (_, _) => CreatePayroll();

        var calc = Ui.NormalButton("計算", 80);
        calc.Click += (_, _) => Calculate();

        var input = Ui.NormalButton("勤怠を入力", 110);
        input.Click += (_, _) => EditInput();

        var slip = Ui.NormalButton("給与明細", 100);
        slip.Click += (_, _) => ShowSlip();

        var fix = Ui.NormalButton("確定して仕訳", 130);
        fix.Click += (_, _) => Fix();

        var del = Ui.NormalButton("削除", 80);
        del.Click += (_, _) => Delete();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, calc, input, slip, fix, del, csv });

        var right = new Panel { Dock = DockStyle.Right, Width = 520, BackColor = Ui.Surface };
        _status.Location = new Point(0, 2);
        _summary.Location = new Point(0, 22);
        right.Controls.Add(_status);
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 520, 48, 42);
        return bottom;
    }

    public override void ReloadData()
    {
        _rows = Ui.BusyResult(this, () => Session.Payroll.ListPayrolls());

        _payrolls.Rows.Clear();
        foreach (var p in _rows)
        {
            var i = _payrolls.Rows.Add(
                p.PeriodText, p.PayDate.ToString("yyyy/MM/dd"), p.EmployeeCount, p.TotalNet, p.StatusName);
            _payrolls.Rows[i].Tag = p.PayrollId;

            if (p.IsFixed) _payrolls.Rows[i].DefaultCellStyle.ForeColor = Ui.Accent;
        }

        LoadDetails();
    }

    private void LoadDetails()
    {
        _details.Rows.Clear();
        _current = null;

        if (_payrolls.CurrentRow?.Tag is not int id)
        {
            _status.Text = "";
            _summary.Text = _rows.Count == 0 ? "給与計算がまだありません。「対象年月を作成」から始めます。" : "";
            return;
        }

        _current = Session.Payroll.Get(id);
        if (_current is null) return;

        foreach (var d in _current.Details)
        {
            var i = _details.Rows.Add(
                d.EmployeeNo ?? "", d.EmployeeName ?? "", d.DeptName ?? "", d.WorkDays, d.OvertimeHours,
                d.TotalEarning, d.InsuranceBase, d.HealthInsurance, d.PensionInsurance,
                d.EmploymentInsurance, d.IncomeTax, d.ResidentTax, d.TotalDeduction, d.NetPay);

            _details.Rows[i].Tag = d.PayrollDetailId;
        }

        _status.Text = $"{_current.PeriodText} : {_current.StatusName}"
            + (_current.JournalNo is null ? "" : $" / 仕訳 {_current.JournalNo}");

        _summary.Text = $"支給計 {_current.TotalEarning:N0} 円 − 控除計 {_current.TotalDeduction:N0} 円 "
            + $"= 差引支給額 {_current.TotalNet:N0} 円 ({_current.EmployeeCount} 名)";
    }

    private void CreatePayroll()
    {
        using var form = new PayrollCreateForm(Session);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        ReloadData();
        SelectPayroll(form.CreatedPayrollId);
        Calculate();
    }

    private void SelectPayroll(int payrollId)
    {
        foreach (DataGridViewRow row in _payrolls.Rows)
        {
            if (row.Tag is int id && id == payrollId)
            {
                row.Selected = true;
                _payrolls.CurrentCell = row.Cells[0];
                return;
            }
        }
    }

    private void Calculate()
    {
        if (_current is null)
        {
            Ui.Warn(this, "対象年月を選んでください。");
            return;
        }

        if (_current.IsFixed)
        {
            Ui.Warn(this, "確定済みの給与は再計算できません。");
            return;
        }

        try
        {
            var id = _current.PayrollId;
            Ui.Busy(this, () => Session.Payroll.Calculate(Session.CurrentUser, id));
            ReloadData();
            SelectPayroll(id);
            Ui.Info(this, "計算しました。勤務日数と時間外時間を入れる場合は「勤怠を入力」から直して、もう一度計算してください。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void EditInput()
    {
        if (_current is null || _details.CurrentRow?.Tag is not int detailId)
        {
            Ui.Warn(this, "勤怠を入力する社員を選んでください。");
            return;
        }

        if (_current.IsFixed)
        {
            Ui.Warn(this, "確定済みの給与は変更できません。");
            return;
        }

        var detail = _current.Details.FirstOrDefault(d => d.PayrollDetailId == detailId);
        if (detail is null) return;

        using var form = new PayrollInputForm(Session, _current, detail);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        var id = _current.PayrollId;
        Ui.Busy(this, () => Session.Payroll.Calculate(Session.CurrentUser, id));
        ReloadData();
        SelectPayroll(id);
    }

    private void ShowSlip()
    {
        if (_details.CurrentRow?.Tag is not int detailId)
        {
            Ui.Warn(this, "給与明細を見る社員を選んでください。");
            return;
        }

        var detail = Session.Payroll.GetDetail(detailId);
        if (detail is null || _current is null) return;

        using var form = new PaySlipForm(Session, _current, detail);
        form.ShowDialog(this);
    }

    private void Fix()
    {
        if (_current is null)
        {
            Ui.Warn(this, "対象年月を選んでください。");
            return;
        }

        if (_current.IsFixed)
        {
            Ui.Warn(this, "この給与は既に確定しています。");
            return;
        }

        if (_current.Details.Count == 0)
        {
            Ui.Warn(this, "先に計算を実行してください。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{_current.PeriodText} を確定します。\n\n"
            + $"支給計 {_current.TotalEarning:N0} 円 / 控除計 {_current.TotalDeduction:N0} 円 / "
            + $"差引支給額 {_current.TotalNet:N0} 円\n\n"
            + "確定すると金額は変更できなくなり、給与仕訳が起票されます。よろしいですか?"))
        {
            return;
        }

        try
        {
            var id = _current.PayrollId;
            var journalId = Ui.BusyResult(this, () => Session.Payroll.Fix(Session.CurrentUser, id));
            ReloadData();
            SelectPayroll(id);
            Ui.Info(this, $"確定しました。給与仕訳 (仕訳ID {journalId}) を起票しています。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Delete()
    {
        if (_current is null)
        {
            Ui.Warn(this, "削除する対象年月を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{_current.PeriodText} を削除します。よろしいですか?")) return;

        try
        {
            var id = _current.PayrollId;
            Ui.Busy(this, () => Session.Payroll.Delete(Session.CurrentUser, id));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Export()
    {
        if (_details.Rows.Count == 0)
        {
            Ui.Warn(this, "出力する明細がありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"給与_{_current?.PeriodYm ?? DateTime.Today.ToString("yyyyMM")}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_details, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}

/// <summary>対象年月と支給日を決めて給与計算を作る。</summary>
public sealed class PayrollCreateForm : Form
{
    private readonly Session _session;
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _month = Ui.Combo(80);
    private readonly DateTimePicker _payDate = Ui.DatePicker();
    private readonly TextBox _title = Ui.Text(300);

    public int CreatedPayrollId { get; private set; }

    public PayrollCreateForm(Session session)
    {
        _session = session;

        Text = "対象年月の作成";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        // 560×280 では「名称」の行が窓の外に出ていた (C# 版の不具合を修正)。収まる高さにする
        Size = new Size(560, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        var card = Ui.Card("対象");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var y = 16;

        void Row(params Control[] items)
        {
            var x = 12;
            foreach (var c in items)
            {
                c.Location = new Point(x, c is Label ? y + 4 : y);
                panel.Controls.Add(c);
                x += c.Width + 10;
            }
            y += 36;
        }

        for (var i = DateTime.Today.Year - 2; i <= DateTime.Today.Year + 1; i++) _year.Items.Add(i);
        _year.SelectedItem = DateTime.Today.Year;

        for (var m = 1; m <= 12; m++) _month.Items.Add(m);
        _month.SelectedItem = DateTime.Today.Month;

        _payDate.Value = NextPayDate();
        _year.SelectedIndexChanged += (_, _) => _payDate.Value = NextPayDate();
        _month.SelectedIndexChanged += (_, _) => _payDate.Value = NextPayDate();

        Row(Ui.Caption("対象年月"), _year, Ui.Value("年"), _month, Ui.Value("月"));
        Row(Ui.Caption("支給日"), _payDate);
        Row(Ui.Caption("名称"), _title);

        card.Controls.Add(panel);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };
        var ok = Ui.PrimaryButton("作成", 110);
        ok.Click += (_, _) => Create();
        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(Ui.PageHeader("給与計算の作成", "対象年月ごとに 1 件だけ作れます。"));
    }

    /// <summary>翌月 25 日を既定の支給日にする。</summary>
    private DateTime NextPayDate()
    {
        var y = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        var m = (int)(_month.SelectedItem ?? DateTime.Today.Month);
        return new DateTime(y, m, 1).AddMonths(1).AddDays(24);
    }

    private void Create()
    {
        try
        {
            var y = (int)_year.SelectedItem!;
            var m = (int)_month.SelectedItem!;
            var ym = $"{y:0000}{m:00}";

            CreatedPayrollId = Ui.BusyResult(this, () => _session.Payroll.Create(
                _session.CurrentUser, ym, _payDate.Value.Date,
                string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text.Trim()));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}

/// <summary>勤務日数・時間外時間・その他控除を入れる。金額は再計算で反映する。</summary>
public sealed class PayrollInputForm : Form
{
    private readonly Session _session;
    private readonly Payroll _payroll;
    private readonly PayrollDetail _detail;

    private readonly NumericUpDown _days = new()
    {
        Width = 90, Font = Ui.FontBase, DecimalPlaces = 1, Maximum = 31, TextAlign = HorizontalAlignment.Right,
    };
    private readonly NumericUpDown _hours = new()
    {
        Width = 90, Font = Ui.FontBase, DecimalPlaces = 1, Maximum = 300, TextAlign = HorizontalAlignment.Right,
    };
    private readonly NumericUpDown _other = Ui.Money();
    private readonly TextBox _remarks = Ui.Text(320);

    public PayrollInputForm(Session session, Payroll payroll, PayrollDetail detail)
    {
        _session = session;
        _payroll = payroll;
        _detail = detail;

        Text = $"勤怠の入力 - {detail.EmployeeName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        // 560×290 では「備考」の行が窓の外に出ていた (C# 版の不具合を修正)。収まる高さにする
        Size = new Size(560, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        var card = Ui.Card($"{payroll.PeriodText} / {detail.EmployeeNo} {detail.EmployeeName}");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var y = 16;

        void Row(params Control[] items)
        {
            var x = 12;
            foreach (var c in items)
            {
                c.Location = new Point(x, c is Label ? y + 4 : y);
                panel.Controls.Add(c);
                x += c.Width + 10;
            }
            y += 36;
        }

        _days.Value = detail.WorkDays;
        _hours.Value = detail.OvertimeHours;
        _other.Value = detail.Deductions.FirstOrDefault(l => l.PayItemCode == "OTHERDED")?.Amount ?? 0m;
        _remarks.Text = detail.Remarks ?? "";

        Row(Ui.Caption("勤務日数"), _days, Ui.Value("日"), Ui.Caption("時間外"), _hours, Ui.Value("時間"));
        Row(Ui.Caption("その他控除"), _other, Ui.Value("円"));
        Row(Ui.Caption("備考"), _remarks);

        card.Controls.Add(panel);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };
        var ok = Ui.PrimaryButton("保存して再計算", 140);
        ok.Click += (_, _) => Save();
        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(Ui.PageHeader("勤怠の入力", "保存すると、この年月の給与を計算し直します。"));
    }

    private void Save()
    {
        try
        {
            Ui.Busy(this, () => _session.Payroll.SaveInput(
                _session.CurrentUser, _payroll.PayrollId, _detail.EmployeeId,
                _days.Value, _hours.Value, _other.Value, _remarks.Text.Trim()));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
