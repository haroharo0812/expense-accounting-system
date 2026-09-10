namespace ExpenseAccounting.App.Forms;

public sealed class ChangePasswordForm : Form
{
    private readonly Session _session;
    private readonly TextBox _current = Ui.Text(240);
    private readonly TextBox _new = Ui.Text(240);
    private readonly TextBox _confirm = Ui.Text(240);
    private readonly Label _message = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Danger, AutoSize = false,
        Width = 300, Height = 40,
    };

    public ChangePasswordForm(Session session)
    {
        _session = session;

        Text = "パスワード変更";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(420, 330);

        foreach (var t in new[] { _current, _new, _confirm }) t.UseSystemPasswordChar = true;

        var y = 20;
        var title = Ui.Heading("パスワード変更");
        title.Location = new Point(20, y);
        Controls.Add(title);
        y += 40;

        var hint = new Label
        {
            Text = "8文字以上で、英大文字・英小文字・数字・記号のうち\n3種類以上を含めてください。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
            Width = 380, Height = 36, Location = new Point(20, y),
        };
        Controls.Add(hint);
        y += 44;

        AddRow("現在のパスワード", _current, ref y);
        AddRow("新しいパスワード", _new, ref y);
        AddRow("確認のため再入力", _confirm, ref y);

        _message.Location = new Point(20, y);
        Controls.Add(_message);
        y += 46;

        var ok = Ui.PrimaryButton("変更する", 110);
        ok.Location = new Point(180, y);
        ok.Click += (_, _) => Apply();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(300, y);
        cancel.Click += (_, _) => Close();
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void AddRow(string caption, Control input, ref int y)
    {
        var l = Ui.Caption(caption);
        l.Location = new Point(20, y + 4);
        Controls.Add(l);
        input.Location = new Point(160, y);
        Controls.Add(input);
        y += 34;
    }

    private void Apply()
    {
        _message.ForeColor = Ui.Danger;

        if (_new.Text != _confirm.Text)
        {
            _message.Text = "新しいパスワードが一致しません。";
            return;
        }

        try
        {
            var error = _session.Auth.ChangePassword(_session.CurrentUser, _current.Text, _new.Text);
            if (error is not null)
            {
                _message.Text = error;
                return;
            }

            Ui.Info(this, "パスワードを変更しました。");
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
