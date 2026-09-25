namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 導入残高の登録を始める。
///
/// 基準日は「使い始める日の前日」。
/// 使い始める日そのものを入れると、初日の取引と残高が二重になる。
/// </summary>
public sealed class OpeningCreateForm : Form
{
    private readonly Session _session;

    private readonly TextBox _title = Ui.Text(360);
    private readonly TextBox _year = Ui.Text(100);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(480);

    public OpeningCreateForm(Session session)
    {
        _session = session;

        Text = "導入残高の登録";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(700, 380);
        MinimumSize = new Size(660, 360);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("導入残高の登録",
            "基準日は使い始める日の前日にしてください。その日の朝の残高を入れることになります。"));

        var today = DateTime.Today;
        _year.Text = today.Year.ToString();
        _year.TextAlign = HorizontalAlignment.Right;
        _date.Value = new DateTime(today.Year, today.Month, 1).AddDays(-1);
        _title.Text = $"{today.Year} 年度 導入残高";
    }

    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        var y = 16;
        Add(body, Ui.Caption("名称"), 16, y + 4);
        Add(body, _title, 120, y);
        y += 40;

        Add(body, Ui.Caption("年度"), 16, y + 4);
        Add(body, _year, 120, y);
        Add(body, Ui.Caption("基準日"), 280, y + 4);
        Add(body, _date, 340, y);
        y += 40;

        Add(body, Ui.Caption("備考"), 16, y + 4);
        Add(body, _remarks, 120, y);
        y += 44;

        Add(body, new Label
        {
            Text = "確定できる導入残高は、1 つの年度につき 1 本だけです。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
        }, 120, y);

        return body;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var ok = Ui.PrimaryButton("作成", 100);
        ok.Click += (_, _) => Create();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private void Create()
    {
        if (!int.TryParse(_year.Text, out var year))
        {
            Ui.Warn(this, "年度は数字で入力してください。");
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Opening.CreateBatch(
                _session.CurrentUser, year, _date.Value.Date, _title.Text.Trim(),
                _remarks.Text.Trim().Length == 0 ? null : _remarks.Text.Trim()));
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

/// <summary>
/// 理由を入力させる小さなダイアログ。
/// 取り消しのように、あとから「なぜそうしたか」を聞かれる操作で使う。
/// </summary>
public sealed class ReasonForm : Form
{
    private readonly TextBox _reason = Ui.Text(420);

    public string Reason => _reason.Text.Trim();

    public ReasonForm(string title, string label, string? note = null)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(640, note is null ? 240 : 300);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        var y = 16;
        if (note is not null)
        {
            var noteLabel = new Label
            {
                Text = note, Font = Ui.FontSub, ForeColor = Ui.Warning,
                AutoSize = false, Size = new Size(580, 46), Location = new Point(16, y),
            };
            body.Controls.Add(noteLabel);
            y += 56;
        }

        var caption = Ui.Caption(label);
        caption.Location = new Point(16, y + 4);
        _reason.Location = new Point(120, y);
        body.Controls.Add(caption);
        body.Controls.Add(_reason);

        var ok = Ui.PrimaryButton("実行", 100);
        ok.Enabled = false;
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        // 理由が空のまま押せると、記録に意味が無くなる
        _reason.TextChanged += (_, _) => ok.Enabled = _reason.Text.Trim().Length > 0;

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(body);
        Controls.Add(bottom);
        Controls.Add(Ui.PageHeader(title));
    }
}
