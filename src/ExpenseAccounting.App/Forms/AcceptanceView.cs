using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 発注書の発行と、注文請書の受領管理。
///
/// EDI に対応できない外注先が相手でも、発注書を紙やメールで渡し、
/// 返ってきた請書を受け取った記録を残せるようにする。
/// 期限を過ぎているものは赤く出て、督促の対象になる。
/// </summary>
public sealed class AcceptanceView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _pending = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly CheckBox _overdueOnly = new() { Text = "期限切れだけ", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<OrderAcceptance> _rows = new();
    private List<(int OrderId, string OrderNo, string PartnerName, string Title, DateTime OrderDate, decimal Amount)> _orders = new();

    public AcceptanceView(Session session) : base(session)
    {
        var header = Ui.PageHeader("発注書・請書",
            "発注書を出した記録と、注文請書が返ってきたかを管理します。EDI に対応できない外注先向けの機能です。");

        _grid.Columns.AddRange(
            Ui.Col("OrderNo", "発注番号", 130),
            Ui.Col("Partner", "外注先", 200),
            Ui.Col("Title", "件名", 240),
            Ui.Col("OrderDate", "発注日", 100),
            Ui.MoneyCol("Amount", "発注額", 130),
            Ui.Col("Send", "送付方法", 110),
            Ui.Col("Sent", "送付日", 100),
            Ui.Col("Due", "返送期限", 170),
            Ui.Col("Status", "請書", 80),
            Ui.Col("Received", "受領日", 100),
            Ui.Col("Method", "受領方法", 90),
            Ui.MoneyCol("Accepted", "請書金額", 130),
            Ui.MoneyCol("Diff", "差額", 110),
            Ui.Col("Reminder", "督促", 60, rightAlign: true));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Receive(); };

        var card = Ui.Card("請書の受領状況");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        _pending.Columns.AddRange(
            Ui.Col("OrderNo", "発注番号", 130),
            Ui.Col("Partner", "外注先", 200),
            Ui.Col("Title", "件名", 300),
            Ui.Col("Date", "発注日", 100),
            Ui.MoneyCol("Amount", "発注額", 130));
        _pending.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Issue(); };

        var pendingCard = Ui.Card("発注書をまだ出していない発注");
        pendingCard.Dock = DockStyle.Bottom;
        pendingCard.Height = 210;
        pendingCard.Controls.Add(_pending);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(pendingCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l = Ui.Caption("請書");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);

        _status.Items.AddRange(new object[] { "すべて", "未受領", "受領済", "差戻し", "省略" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        _status.Location = new Point(40, 10);
        panel.Controls.Add(_status);

        _overdueOnly.CheckedChanged += (_, _) => ReloadData();
        _overdueOnly.Location = new Point(180, 14);
        panel.Controls.Add(_overdueOnly);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var issue = Ui.PrimaryButton("発注書を発行", 120);
        issue.Click += (_, _) => Issue();

        var print = Ui.NormalButton("発注書を印刷", 120);
        print.Click += (_, _) => PrintOrder();

        var receive = Ui.PrimaryButton("請書を受領", 110);
        receive.Click += (_, _) => Receive();

        var reject = Ui.NormalButton("差戻し", 90);
        reject.Click += (_, _) => Reject();

        var waive = Ui.NormalButton("省略", 90);
        waive.Click += (_, _) => Waive();

        var remind = Ui.NormalButton("督促", 90);
        remind.Click += (_, _) => Remind();

        var x = 0;
        foreach (var b in new[] { issue, print, receive, reject, waive, remind })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        _summary.Location = new Point(x + 12, 14);
        bottom.Controls.Add(_summary);
        // 狭い窓では集計をボタンの下の段へ回す (幅は集計の文字が収まる大きさ)
        _summary.AutoSize = false;
        _summary.Size = new Size(440, 22);
        G6Layout.WrapRow(bottom, new Control[] { _summary }, 0, 30);
        return bottom;
    }

    public override void ReloadData()
    {
        var filter = new AcceptanceFilter
        {
            Status = _status.SelectedIndex switch
            {
                1 => Codes.AccWaiting,
                2 => Codes.AccReceived,
                3 => Codes.AccRejected,
                4 => Codes.AccWaived,
                _ => null,
            },
            OverdueOnly = _overdueOnly.Checked,
        };

        _rows = Session.Acceptance.Search(filter);
        _grid.Rows.Clear();

        foreach (var a in _rows)
        {
            var i = Ui.AddRow(_grid, a.OrderNo, a.PartnerName ?? "", a.OrderTitle ?? "",
                a.OrderDate?.ToString("yyyy/MM/dd") ?? "", a.OrderAmount,
                a.SendMethodName, a.SentDate?.ToString("yyyy/MM/dd") ?? "",
                a.DueText, a.StatusName,
                a.ReceivedDate?.ToString("yyyy/MM/dd") ?? "", a.ReceiveMethodName,
                a.Status == Codes.AccReceived ? a.AcceptedAmount : (decimal?)null,
                a.Status == Codes.AccReceived && a.AmountDiff != 0 ? a.AmountDiff : (decimal?)null,
                a.ReminderCount == 0 ? "" : a.ReminderCount.ToString());

            _grid.Rows[i].Tag = a.AcceptanceId;

            if (a.IsOverdue)
            {
                _grid.Rows[i].Cells["Due"].Style.ForeColor = Ui.Danger;
                _grid.Rows[i].Cells["Due"].Style.Font = Ui.FontBold;
            }
            if (a.HasAmountGap) _grid.Rows[i].Cells["Diff"].Style.ForeColor = Ui.Danger;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = a.Status switch
            {
                Codes.AccReceived => Ui.Accent,
                Codes.AccRejected => Ui.Warning,
                Codes.AccWaived => Ui.TextSub,
                _ => Ui.TextMain,
            };
        }

        /*--- まだ発注書を出していないもの ---*/
        _orders = Session.Acceptance.ListOrdersWithoutAcceptance();
        _pending.Rows.Clear();
        foreach (var o in _orders)
        {
            var i = Ui.AddRow(_pending, o.OrderNo, o.PartnerName, o.Title,
                o.OrderDate.ToString("yyyy/MM/dd"), o.Amount);
            _pending.Rows[i].Tag = o.OrderId;
        }

        var overdue = _rows.Count(a => a.IsOverdue);
        var gap = _rows.Count(a => a.HasAmountGap);
        _summary.Text = $"{_rows.Count} 件 ／ 期限切れ {overdue} 件" +
                        (gap > 0 ? $" ／ 金額が違うもの {gap} 件" : "") +
                        $" ／ 発注書未発行 {_orders.Count} 件";
    }

    private OrderAcceptance? Selected() =>
        _grid.CurrentRow?.Tag is int id ? _rows.FirstOrDefault(a => a.AcceptanceId == id) : null;

    /// <summary>まだ発注書を出していない発注から、請書の管理を始める。</summary>
    private void Issue()
    {
        if (_pending.CurrentRow?.Tag is not int orderId)
        {
            Ui.Warn(this, "下の「発注書をまだ出していない発注」から 1 件選んでください。");
            return;
        }

        var order = _orders.FirstOrDefault(o => o.OrderId == orderId);
        using var f = new AcceptanceIssueForm(order.OrderNo, order.PartnerName, order.Amount);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Acceptance.Issue(
                Session.CurrentUser, orderId, f.SendMethod, f.SentDate, f.DueDate)))
        {
            ReloadData();
        }
    }

    /// <summary>発注書を印刷用の HTML にして、既定のブラウザーで開く。</summary>
    private void PrintOrder()
    {
        var orderId = Selected()?.PurchaseOrderId
                   ?? (_pending.CurrentRow?.Tag as int?);

        if (orderId is not { } id)
        {
            Ui.Warn(this, "発注を 1 件選んでください。");
            return;
        }

        try
        {
            var html = Session.Acceptance.BuildOrderSheetHtml(id);
            var path = Path.Combine(Path.GetTempPath(), $"注文書_{id}_{DateTime.Now:yyyyMMddHHmmss}.html");
            File.WriteAllText(path, html, System.Text.Encoding.UTF8);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
            {
                UseShellExecute = true,
            });

            Ui.Info(this, "発注書をブラウザーで開きました。" + Environment.NewLine +
                          "ブラウザーの印刷から、紙または PDF で出力してください。" + Environment.NewLine +
                          "下段が注文請書になっています。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Receive()
    {
        if (Selected() is not { } a) { Ui.Warn(this, "請書を選んでください。"); return; }
        if (a.Status == Codes.AccReceived) { Ui.Info(this, "既に受領済みです。"); return; }

        using var f = new AcceptanceReceiveForm(a);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Acceptance.Receive(
                Session.CurrentUser, a.AcceptanceId, f.ReceivedDate, f.ReceiveMethod,
                f.AcceptedAmount, null, f.Remarks)))
        {
            if (Math.Abs(f.AcceptedAmount - a.OrderAmount) >= 1m)
            {
                Ui.Warn(this,
                    $"請書の金額 ({f.AcceptedAmount:N0} 円) が発注額 ({a.OrderAmount:N0} 円) と違います。" +
                    Environment.NewLine + "外注先に確認し、必要なら発注を直してください。");
            }
            ReloadData();
        }
    }

    private void Reject()
    {
        if (Selected() is not { } a) { Ui.Warn(this, "請書を選んでください。"); return; }

        using var f = new CommentForm("請書の差戻し", "差戻しの理由を入力してください。", required: true, "差戻し");
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Acceptance.Reject(Session.CurrentUser, a.AcceptanceId, f.Comment)))
            ReloadData();
    }

    private void Waive()
    {
        if (Selected() is not { } a) { Ui.Warn(this, "請書を選んでください。"); return; }

        using var f = new CommentForm("請書の省略", "省略する理由を入力してください (少額・継続取引など)。", required: true, "省略");
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Acceptance.Waive(Session.CurrentUser, a.AcceptanceId, f.Comment)))
            ReloadData();
    }

    private void Remind()
    {
        if (Selected() is not { } a) { Ui.Warn(this, "請書を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{a.PartnerName} へ {a.OrderNo} の請書を督促した記録を残します。")) return;

        if (TryRun(() => Session.Acceptance.Remind(Session.CurrentUser, a.AcceptanceId)))
            ReloadData();
    }
}

/// <summary>発注書の発行。</summary>
public sealed class AcceptanceIssueForm : Form
{
    private readonly ComboBox _method = Ui.Combo(200);
    private readonly DateTimePicker _sent = Ui.DatePicker(150);
    private readonly DateTimePicker _due = Ui.DatePicker(150);

    private static readonly string[] Methods =
        { Codes.SendPrint, Codes.SendMail, Codes.SendEmail, Codes.SendFax, Codes.SendEdi };

    public string SendMethod => Methods[Math.Max(0, _method.SelectedIndex)];
    public DateTime SentDate => _sent.Value.Date;
    public DateTime DueDate => _due.Value.Date;

    public AcceptanceIssueForm(string orderNo, string partnerName, decimal amount)
    {
        Text = "発注書の発行";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 250);
        BackColor = Color.White;

        var info = new Label
        {
            Text = $"{orderNo}　{partnerName}　{amount:N0} 円",
            Font = Ui.FontBold, AutoSize = true, Location = new Point(24, 20),
        };
        Controls.Add(info);

        foreach (var m in Methods) _method.Items.Add(Codes.SendMethodName(m));
        _method.SelectedIndex = 0;
        _sent.Value = DateTime.Today;
        _due.Value = DateTime.Today.AddDays(14);

        var y = 60;
        void Row(string caption, Control c)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(150, y);
            Controls.Add(c);
            y += c.Height + 16;
        }

        Row("送付方法", _method);
        Row("送付日", _sent);
        Row("返送期限", _due);

        var ok = Ui.PrimaryButton("発行", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}

/// <summary>請書の受領。</summary>
public sealed class AcceptanceReceiveForm : Form
{
    private readonly ComboBox _method = Ui.Combo(200);
    private readonly DateTimePicker _date = Ui.DatePicker(150);
    private readonly NumericUpDown _amount = new() { Width = 180, Maximum = 999999999999m, ThousandsSeparator = true, Font = Ui.FontNumber };
    private readonly TextBox _remarks = Ui.Text(340);
    private readonly Label _diff = new() { Font = Ui.FontBase, AutoSize = true };

    private readonly decimal _orderAmount;

    private static readonly string[] Methods =
        { Codes.RecvPaper, Codes.RecvEmail, Codes.RecvFax, Codes.RecvSeal };

    public string ReceiveMethod => Methods[Math.Max(0, _method.SelectedIndex)];
    public DateTime ReceivedDate => _date.Value.Date;
    public decimal AcceptedAmount => _amount.Value;
    public string? Remarks => string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

    public AcceptanceReceiveForm(OrderAcceptance a)
    {
        _orderAmount = a.OrderAmount;

        Text = "請書の受領";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 300);
        BackColor = Color.White;

        var info = new Label
        {
            Text = $"{a.OrderNo}　{a.PartnerName}　発注額 {a.OrderAmount:N0} 円",
            Font = Ui.FontBold, AutoSize = true, Location = new Point(24, 20),
        };
        Controls.Add(info);

        foreach (var m in Methods) _method.Items.Add(Codes.ReceiveMethodName(m));
        _method.SelectedIndex = 0;
        _date.Value = DateTime.Today;
        _amount.Value = Math.Clamp(a.OrderAmount, 0, _amount.Maximum);
        _amount.ValueChanged += (_, _) => UpdateDiff();

        var y = 60;
        void Row(string caption, Control c)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(150, y);
            Controls.Add(c);
            y += c.Height + 16;
        }

        Row("受領日", _date);
        Row("受領方法", _method);
        Row("請書の金額", _amount);

        _diff.Location = new Point(150, y);
        Controls.Add(_diff);
        y += 26;

        Row("備考", _remarks);
        UpdateDiff();

        var ok = Ui.PrimaryButton("受領", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void UpdateDiff()
    {
        var diff = _amount.Value - _orderAmount;
        _diff.Text = diff == 0 ? "発注額と一致しています。" : $"発注額との差 : {diff:N0} 円";
        _diff.ForeColor = diff == 0 ? Ui.Accent : Ui.Danger;
    }
}
