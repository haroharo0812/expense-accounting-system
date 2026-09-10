using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// Microsoft アカウントを既存の利用者に紐づける画面。
///
/// Entra ID のサインインには成功したが、対応する利用者がまだ登録されていないときに出す。
/// ログインID とパスワードで本人であることを確かめてから紐づけるため、
/// 管理者を待たずに利用者自身で復旧できる。
/// </summary>
public sealed class EntraLinkForm : Form
{
    private readonly Session _session;
    private readonly EntraSignIn _signIn;

    private readonly TextBox _loginId = Ui.Text(240);
    private readonly TextBox _password = Ui.Text(240);
    private readonly Label _error = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Danger, AutoSize = false,
        Size = new Size(400, 40), Location = new Point(150, 176),
    };

    /// <summary>紐づけに成功したときの利用者。</summary>
    public Core.Models.User? LinkedUser { get; private set; }

    public EntraLinkForm(Session session, EntraSignIn signIn)
    {
        _session = session;
        _signIn = signIn;

        Text = "Microsoft アカウントの紐づけ";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(600, 300);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading("Microsoft アカウントの紐づけ");
        heading.Location = new Point(28, 24);
        Controls.Add(heading);

        var description = new Label
        {
            Text = $"サインインした {signIn.UserPrincipalName} は、まだこのシステムの利用者と"
                 + Environment.NewLine
                 + "結び付いていません。ログインID とパスワードを入力すると、その利用者に紐づけます。",
            Font = Ui.FontBase,
            ForeColor = Ui.TextSub,
            AutoSize = false,
            Size = new Size(544, 44),
            Location = new Point(28, 58),
        };
        Controls.Add(description);

        Add(Ui.Caption("ログインID"), 28, 116);
        _loginId.Location = new Point(150, 112);
        Controls.Add(_loginId);

        Add(Ui.Caption("パスワード"), 28, 152);
        _password.Location = new Point(150, 148);
        _password.UseSystemPasswordChar = true;
        Controls.Add(_password);

        Controls.Add(_error);

        var link = Ui.PrimaryButton("紐づけてログイン", 170);
        link.Location = new Point(150, 232);
        link.Click += (_, _) => TryLink();
        Controls.Add(link);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(334, 232);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = link;
        CancelButton = cancel;

        _loginId.Select();
    }

    private void Add(Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        Controls.Add(child);
    }

    private void TryLink()
    {
        _error.Text = "";

        try
        {
            var result = Ui.BusyResult(this,
                () => _session.Auth.LinkAndLogin(_loginId.Text, _password.Text, _signIn));

            if (!result.Success || result.User is null)
            {
                _error.Text = result.ErrorMessage ?? "紐づけできませんでした。";
                _password.Clear();
                _password.Select();
                return;
            }

            LinkedUser = result.User;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
