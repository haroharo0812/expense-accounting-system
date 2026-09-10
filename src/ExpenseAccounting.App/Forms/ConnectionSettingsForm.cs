using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.App.Forms;

/// <summary>接続文字列の設定。起動時に接続できなかった場合に表示する。</summary>
public sealed class ConnectionSettingsForm : Form
{
    private readonly TextBox _server = Ui.Text(300);
    private readonly TextBox _database = Ui.Text(300);
    private readonly CheckBox _integrated = new() { Text = "Windows 認証を使用する", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly TextBox _userId = Ui.Text(300);
    private readonly TextBox _password = Ui.Text(300);
    private readonly Label _status = new() { Font = Ui.FontBase, AutoSize = false, Width = 470, Height = 40, ForeColor = Ui.Danger };

    public AppSettings Settings { get; private set; }

    public ConnectionSettingsForm(AppSettings settings, string? error)
    {
        Settings = settings;

        Text = "データベース接続設定";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 400);

        _password.UseSystemPasswordChar = true;

        var b = new SqlConnectionStringBuilder(settings.ConnectionString);
        _server.Text = b.DataSource;
        _database.Text = string.IsNullOrWhiteSpace(b.InitialCatalog) ? "ExpenseAccountingDb" : b.InitialCatalog;
        _integrated.Checked = b.IntegratedSecurity;
        _userId.Text = b.UserID;

        var y = 16;

        var title = Ui.Heading("データベースに接続できません");
        title.Location = new Point(20, y);
        Controls.Add(title);
        y += 34;

        var desc = new Label
        {
            Text = "SQL Server の場所を指定してください。\n"
                 + "未インストールの場合は db\\install-sqlexpress.cmd を管理者として実行してください。",
            Font = Ui.FontSub,
            ForeColor = Ui.TextSub,
            AutoSize = false,
            Width = 480,
            Height = 36,
            Location = new Point(20, y),
        };
        Controls.Add(desc);
        y += 44;

        AddRow("サーバー", _server, ref y);
        AddRow("データベース", _database, ref y);

        _integrated.Location = new Point(140, y);
        Controls.Add(_integrated);
        y += 30;

        AddRow("ログインID", _userId, ref y);
        AddRow("パスワード", _password, ref y);

        _status.Location = new Point(20, y);
        _status.Text = error is null ? "" : "前回のエラー : " + error;
        _status.ForeColor = Ui.Danger;
        Controls.Add(_status);
        y += 48;

        var test = Ui.NormalButton("接続テスト", 110);
        test.Location = new Point(150, y);
        test.Click += (_, _) => TestConnection();
        Controls.Add(test);

        var ok = Ui.PrimaryButton("保存して続行", 120);
        ok.Location = new Point(270, y);
        ok.Click += (_, _) => SaveAndClose();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("終了", 80);
        cancel.Location = new Point(400, y);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        _integrated.CheckedChanged += (_, _) => UpdateAuthEnabled();
        UpdateAuthEnabled();

        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void AddRow(string caption, Control input, ref int y)
    {
        var lbl = Ui.Caption(caption);
        lbl.Location = new Point(20, y + 4);
        Controls.Add(lbl);
        input.Location = new Point(140, y);
        Controls.Add(input);
        y += 32;
    }

    private void UpdateAuthEnabled()
    {
        _userId.Enabled = !_integrated.Checked;
        _password.Enabled = !_integrated.Checked;
    }

    private string BuildConnectionString()
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = _server.Text.Trim(),
            InitialCatalog = _database.Text.Trim(),
            IntegratedSecurity = _integrated.Checked,
            TrustServerCertificate = true,
            Encrypt = false,
            ConnectTimeout = 15,
        };
        if (!_integrated.Checked)
        {
            b.UserID = _userId.Text.Trim();
            b.Password = _password.Text;
        }
        return b.ConnectionString;
    }

    private void TestConnection()
    {
        Ui.Busy(this, () =>
        {
            var err = new Database(BuildConnectionString()).TestConnection();
            if (err is null)
            {
                _status.ForeColor = Ui.Accent;
                _status.Text = "接続に成功しました。";
            }
            else
            {
                _status.ForeColor = Ui.Danger;
                _status.Text = err;
            }
        });
    }

    private void SaveAndClose()
    {
        var cs = BuildConnectionString();
        var err = new Database(cs).TestConnection();
        if (err is not null)
        {
            _status.ForeColor = Ui.Danger;
            _status.Text = err;
            if (!Ui.Confirm(this, "接続できませんでしたが、この内容で保存しますか?")) return;
        }

        Settings.ConnectionString = cs;
        try
        {
            Settings.Save();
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
