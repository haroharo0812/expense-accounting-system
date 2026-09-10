using ExpenseAccounting.Core.Data;
using ExpenseAccounting.App.Forms;

namespace ExpenseAccounting.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        Application.ThreadException += (_, e) =>
        {
            LogFatal(e.Exception);
            Ui.ShowException(null, e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                LogFatal(ex);
                Ui.ShowException(null, ex);
            }
        };

        AppSettings settings;
        try
        {
            settings = AppSettings.Load();
        }
        catch (Exception ex)
        {
            Ui.Error(null, ex.Message, "設定エラー");
            return;
        }

        var session = new Session(settings);

        // 接続確認 : 失敗したら設定画面を出す
        var error = session.Db.TestConnection();
        while (error is not null)
        {
            using var cfg = new ConnectionSettingsForm(settings, error);
            if (cfg.ShowDialog() != DialogResult.OK) return;

            settings = cfg.Settings;
            session = new Session(settings);
            error = session.Db.TestConnection();
        }

        try
        {
            Application.Run(new ShellContext(session));
        }
        catch (Exception ex)
        {
            LogFatal(ex);
            Ui.ShowException(null, ex);
        }
    }

    /// <summary>起動時など、画面に出せない段階の例外をファイルに残す。</summary>
    internal static void LogFatal(Exception ex)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "error.log");
            File.AppendAllText(path,
                $"---- {DateTime.Now:yyyy/MM/dd HH:mm:ss} ----{Environment.NewLine}{ex}{Environment.NewLine}");
        }
        catch
        {
            /* ログ出力の失敗は無視 */
        }
    }
}

/// <summary>
/// ログイン画面とメイン画面のライフサイクルを管理する。
///
/// どちらの画面を閉じてもアプリケーション全体が終了する。
/// ログアウトのときだけ、メイン画面を閉じてログイン画面に戻す。
/// </summary>
internal sealed class ShellContext : ApplicationContext
{
    private readonly Session _session;

    private LoginForm? _login;
    private MainForm? _main;

    /// <summary>ログアウトなど、意図した画面遷移の途中かどうか。</summary>
    private bool _switching;

    public ShellContext(Session session)
    {
        _session = session;
        ShowLogin();
    }

    private void ShowLogin()
    {
        _switching = false;

        var login = new LoginForm(_session);
        _login = login;

        login.FormClosed += (_, _) =>
        {
            _login = null;

            if (login.DialogResult == DialogResult.OK) ShowMain();
            else Shutdown();   // ログイン画面を閉じたらアプリを終了する
        };

        login.Show();
    }

    private void ShowMain()
    {
        _switching = false;

        var main = new MainForm(_session);
        _main = main;

        main.LogoutRequested += () =>
        {
            // ログアウト : メイン画面を閉じてログイン画面に戻す
            _switching = true;
            main.Close();
        };

        main.FormClosed += (_, _) =>
        {
            _main = null;

            if (_switching) ShowLogin();
            else Shutdown();   // メイン画面を閉じたらアプリを終了する
        };

        main.Show();
    }

    /// <summary>開いている画面をすべて閉じてアプリケーションを終了する。</summary>
    private void Shutdown()
    {
        try
        {
            _login?.Close();
            _main?.Close();
        }
        catch
        {
            /* 終了処理中の例外は無視する */
        }

        _login = null;
        _main = null;

        ExitThread();
    }
}
