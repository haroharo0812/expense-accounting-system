namespace ExpenseAccounting.App.Forms;

/// <summary>コメント入力の汎用ダイアログ。承認・差戻し・取消の理由入力に使う。</summary>
public sealed class CommentForm : Form
{
    private readonly TextBox _text = new()
    {
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
        Font = Ui.FontBase,
        Width = 460,
        Height = 120,
        BorderStyle = BorderStyle.FixedSingle,
    };
    private readonly bool _required;

    public string Comment => _text.Text.Trim();

    public CommentForm(string title, string message, bool required, string okText = "OK")
    {
        _required = required;

        Text = title;
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(500, 280);

        var head = Ui.Heading(title);
        head.Location = new Point(20, 16);
        Controls.Add(head);

        var msg = new Label
        {
            Text = message,
            Font = Ui.FontBase,
            ForeColor = Ui.TextMain,
            AutoSize = false,
            Width = 460,
            Height = 56,
            Location = new Point(20, 52),
        };
        Controls.Add(msg);

        var cap = Ui.Caption(required ? "コメント (必須)" : "コメント (任意)");
        cap.Location = new Point(20, 112);
        Controls.Add(cap);

        _text.Location = new Point(20, 132);
        Controls.Add(_text);

        var ok = Ui.PrimaryButton(okText, 110);
        ok.Location = new Point(258, 268 - 40);
        ok.Click += (_, _) => Apply();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(378, 268 - 40);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = null;
        CancelButton = cancel;
        ActiveControl = _text;
    }

    private void Apply()
    {
        if (_required && string.IsNullOrWhiteSpace(_text.Text))
        {
            Ui.Warn(this, "コメントを入力してください。");
            _text.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
