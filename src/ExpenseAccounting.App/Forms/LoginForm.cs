using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class LoginForm : Form
{
    private readonly Session _session;

    /// <summary>
    /// 会社の選択。業務データは会社ごとに別のデータベースにあるため、
    /// ここで選んだ会社の接続に切り替えてから認証する。
    /// </summary>
    private readonly ComboBox _company = Ui.Combo(240);
    private List<Company> _companies = new();

    private readonly TextBox _loginId = Ui.Text(240);
    private readonly TextBox _password = Ui.Text(240);
    private readonly Label _error = new()
    {
        Font = Ui.FontSub,
        ForeColor = Ui.Danger,
        AutoSize = false,
        Width = 280,
        Height = 56,
        TextAlign = ContentAlignment.TopLeft,
    };

    public LoginForm(Session session)
    {
        _session = session;

        Text = "ログイン - ワークフロー型基幹システム";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(720, 460);
        BackColor = Color.White;

        /*--- 左側のブランドパネル ---*/
        var brand = new Panel
        {
            Dock = DockStyle.Left,
            Width = 300,
            BackColor = Ui.Primary,
        };
        brand.Paint += (s, e) =>
        {
            using var brush = new SolidBrush(Color.White);
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            e.Graphics.DrawString("ワークフロー型", new Font("Yu Gothic UI", 15f, FontStyle.Bold), brush, 28, 96);
            e.Graphics.DrawString("基幹システム", new Font("Yu Gothic UI", 15f, FontStyle.Bold), brush, 28, 124);

            using var sub = new SolidBrush(Color.FromArgb(180, 210, 235));
            e.Graphics.DrawString("Workflow-driven Core Business System", Ui.FontSub, sub, 28, 168);
            e.Graphics.DrawString("申請 → 承認 → 購買・販売 → 会計", Ui.FontSub, sub, 28, 186);

            using var pen = new Pen(Color.FromArgb(90, 255, 255, 255), 2);
            e.Graphics.DrawLine(pen, 28, 84, 120, 84);
        };
        Controls.Add(brand);

        /*--- 右側の入力 ---*/
        var y = 70;

        var title = Ui.Heading("ログイン");
        title.Location = new Point(340, y);
        Controls.Add(title);
        y += 46;

        var l0 = Ui.Caption("会社");
        l0.Location = new Point(342, y);
        Controls.Add(l0);
        y += 20;
        _company.Location = new Point(340, y);
        _company.DropDownStyle = ComboBoxStyle.DropDownList;
        Controls.Add(_company);
        y += 40;

        var l1 = Ui.Caption("ログインID");
        l1.Location = new Point(342, y);
        Controls.Add(l1);
        y += 20;
        _loginId.Location = new Point(340, y);
        Controls.Add(_loginId);
        y += 40;

        var l2 = Ui.Caption("パスワード");
        l2.Location = new Point(342, y);
        Controls.Add(l2);
        y += 20;
        _password.Location = new Point(340, y);
        _password.UseSystemPasswordChar = true;
        Controls.Add(_password);
        y += 40;

        _error.Location = new Point(340, y);
        Controls.Add(_error);
        y += 56;

        var login = Ui.PrimaryButton("ログイン", 240);
        login.Location = new Point(340, y);
        login.Click += (_, _) => TryLogin();
        Controls.Add(login);

        /*--- Entra ID サインイン (設定されている場合のみ表示) ---*/
        if (_session.Entra.IsConfigured)
        {
            _entraButton = Ui.NormalButton("Microsoft アカウントでサインイン", 240);
            _entraButton.Location = new Point(340, y + 38);
            _entraButton.Click += async (_, _) => await TryEntraLoginAsync();
            Controls.Add(_entraButton);

            if (!_session.Entra.AllowPasswordLogin)
            {
                login.Enabled = false;
                _loginId.Enabled = false;
                _password.Enabled = false;
                _error.Text = "このシステムは Microsoft アカウントでのサインインのみ有効です。";
                _error.ForeColor = Ui.TextSub;
                ActiveControl = _entraButton;
            }

            ClientSize = new Size(720, 508);
            y += 38;
        }
        else if (_session.Entra.IsEnabledButIncomplete)
        {
            // 有効にしたのに設定が足りない場合、黙って隠さず理由を出す
            var hint = new Label
            {
                Text = "Entra ID サインインは設定が未完了です。\n" + _session.Entra.ConfigurationProblem,
                Font = Ui.FontSub,
                ForeColor = Ui.Warning,
                AutoSize = false,
                Width = 300,
                Height = 34,
                Location = new Point(340, y + 40),
            };
            Controls.Add(hint);

            ClientSize = new Size(720, 500);
            y += 30;
        }

        var cancel = new LinkLabel
        {
            Text = "終了",
            Font = Ui.FontSub,
            AutoSize = true,
            Location = new Point(340, y + 42),
            LinkColor = Ui.TextSub,
        };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        var settings = new LinkLabel
        {
            Text = "接続設定",
            Font = Ui.FontSub,
            AutoSize = true,
            Location = new Point(530, y + 42),
            LinkColor = Ui.TextSub,
        };
        settings.Click += (_, _) =>
        {
            using var f = new ConnectionSettingsForm(_session.Settings, null);
            if (f.ShowDialog(this) == DialogResult.OK)
                Ui.Info(this, "接続設定を保存しました。アプリケーションを再起動してください。");
        };
        Controls.Add(settings);

        AcceptButton = login;
        LoadCompanies();
        ActiveControl = _companies.Count > 1 ? _company : _loginId;
    }

    /// <summary>
    /// 統制データベースから会社の一覧を読む。
    /// 読めない場合は、いま繋がっているデータベースを 1 社として扱い、
    /// グループ会社を使わない従来どおりの動きにする。
    /// </summary>
    private void LoadCompanies()
    {
        try
        {
            _companies = _session.Companies.ListCompanies();
        }
        catch (Exception ex)
        {
            _companies = new List<Company>();
            _error.Text = "会社の一覧を読めませんでした。単独のデータベースとして開きます。"
                        + Environment.NewLine + ex.Message;
            _error.ForeColor = Ui.Warning;
        }

        _company.Items.Clear();
        foreach (var c in _companies)
            _company.Items.Add(c.CompanyName + (c.IsParent ? "  (親会社)" : ""));

        if (_companies.Count == 0)
        {
            _company.Items.Add("(既定のデータベース)");
            _company.SelectedIndex = 0;
            _company.Enabled = false;
            return;
        }

        var defaultCode = _session.Settings.DefaultCompanyCode;
        var index = _companies.FindIndex(c =>
            string.Equals(c.CompanyCode, defaultCode, StringComparison.OrdinalIgnoreCase));

        _company.SelectedIndex = index >= 0 ? index : 0;
        _company.Enabled = _companies.Count > 1;
    }

    /// <summary>選ばれている会社。単独運用のときは null。</summary>
    private Company? SelectedCompany =>
        _companies.Count > 0 && _company.SelectedIndex >= 0 && _company.SelectedIndex < _companies.Count
            ? _companies[_company.SelectedIndex]
            : null;

    /// <summary>
    /// 認証の前に、選ばれた会社のデータベースへ接続を切り替える。
    /// 切り替えに失敗したら、その理由を画面に出して認証へ進まない。
    /// </summary>
    private bool SwitchToSelectedCompany()
    {
        if (SelectedCompany is not { } company) return true;

        if (_session.CurrentCompany?.CompanyCode == company.CompanyCode) return true;

        var error = _session.Companies.TestCompany(company);
        if (error is not null)
        {
            _error.Text = $"{company.CompanyName} のデータベースに接続できません。"
                        + Environment.NewLine + error;
            _error.ForeColor = Ui.Danger;
            return false;
        }

        _session.SwitchCompany(company);
        return true;
    }

    private Button? _entraButton;

    /// <summary>Entra ID でサインインし、対応する利用者に突き合わせる。</summary>
    private async Task TryEntraLoginAsync()
    {
        _error.Text = "";
        _error.ForeColor = Ui.Danger;

        if (_entraButton is not null)
        {
            _entraButton.Enabled = false;
            _entraButton.Text = "サインインしています...";
        }

        try
        {
            if (!SwitchToSelectedCompany()) return;

            var signIn = await _session.Entra.SignInAsync();
            var result = _session.Auth.LoginWithEntra(signIn, _session.Entra.AutoLinkByEmail);

            // 対応する利用者がいない場合は、その場で紐づけられるようにする
            if (result.NeedsLink)
            {
                _error.Text = result.ErrorMessage;

                using var link = new EntraLinkForm(_session, signIn);
                if (link.ShowDialog(this) == DialogResult.OK && link.LinkedUser is { } user)
                {
                    _error.Text = "";
                    _session.SetUser(user);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                return;
            }

            LoginResultHandler(result);
        }
        catch (Core.Services.BusinessException ex)
        {
            _error.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _error.Text = "サインインに失敗しました : " + ex.Message;
        }
        finally
        {
            if (_entraButton is not null && !IsDisposed)
            {
                _entraButton.Enabled = true;
                _entraButton.Text = "Microsoft アカウントでサインイン";
            }
        }
    }

    private void TryLogin()
    {
        _error.Text = "";

        try
        {
            if (!SwitchToSelectedCompany()) return;

            LoginResultHandler(_session.Auth.Login(_loginId.Text, _password.Text));
        }
        catch (Exception ex)
        {
            _error.Text = "接続エラー : " + ex.Message;
        }
    }

    private void LoginResultHandler(Core.Services.LoginResult result)
    {
        if (!result.Success || result.User is null)
        {
            _error.Text = result.ErrorMessage;
            _password.Clear();
            _password.Focus();
            return;
        }

        _session.SetUser(result.User);
        DialogResult = DialogResult.OK;
        Close();
    }
}
