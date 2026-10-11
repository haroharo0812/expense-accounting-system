using ExpenseAccounting.App;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Tests;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// 画面のテスト補助。複製 DB (KIKAN_CS_TESTDB) につないだ Session で画面を実際に開き、
/// 例外・エラーメッセージが出ないことを確かめ、PNG に撮る (実行フォルダの ui-shots\名前.png)。
///
/// <code>
/// var s = UiHarness.Session("admin");
/// Assert.Empty(UiHarness.OpenView(s, () => new ExpenseListView(s), "経費申請一覧"));
/// Assert.Empty(UiHarness.OpenView(s, () => new ExpenseListView(s), "経費申請一覧_最小", UiHarness.MinViewWidth, UiHarness.MinViewHeight));
/// Assert.Empty(UiHarness.OpenDialog(() => new ExpenseEditForm(s, req), f => { ... }, "経費申請の作成"));
/// </code>
/// メッセージ画面 (Ui.Info / Warn / ShowException …) は出さずに Ui.TestMessages に記録する。
/// WinForms は STA のスレッドで動かす必要があるため、すべて <see cref="OnSta{T}"/> の中で行う。
/// </summary>
public static class UiHarness
{
    /// <summary>メイン画面が最小 (1180×720) のときの中の画面の大きさ。</summary>
    public const int MinViewWidth = 890;
    public const int MinViewHeight = 610;

    public static string ShotsDir { get; } = Path.Combine(AppContext.BaseDirectory, "ui-shots");

    static UiHarness()
    {
        Ui.TestMode = true;
        Directory.CreateDirectory(ShotsDir);
    }

    /// <summary>STA のスレッドで実行して結果を返す。例外はそのまま投げる。</summary>
    public static T OnSta<T>(Func<T> body)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                result = body();
            }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new AggregateException(error.Message, error);
        return result;
    }

    public static void OnSta(Action body) => OnSta<object?>(() => { body(); return null; });

    /// <summary>複製 DB で、指定の利用者が親会社にログインした状態の Session。</summary>
    public static Session Session(string loginId)
    {
        if (TestDatabases.CopyName is null)
            throw new InvalidOperationException("画面のテストは本番 DB では動かさない。環境変数 KIKAN_CS_TESTDB を指定すること。");
        Ui.TestMode = true;
        var settings = AppSettings.Load();
        var s = new Session(settings);
        var parent = s.Companies.ListCompanies().FirstOrDefault(c => c.IsParent);
        if (parent is not null) s.SwitchCompany(parent);
        var user = s.Master.ListUsers(false).First(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
        s.SetUser(user);
        return s;
    }

    /// <summary>
    /// メイン画面と同じように画面を開き、ReloadData まで実行して撮影する。
    /// 戻り値は、その間に出たエラー (例外・エラーメッセージ)。空なら成功。
    /// </summary>
    public static List<string> OpenView(Session session, Func<ViewBase> create, string shotName,
        int width = 1440, int height = 860)
    {
        return OnSta(() =>
        {
            lock (Ui.TestMessages) Ui.TestMessages.Clear();
            var errors = new List<string>();
            using var host = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, 0),
                ClientSize = new Size(width, height),
                ShowInTaskbar = false,
                BackColor = Ui.Surface,
                Font = Ui.FontBase,
            };
            try
            {
                var view = create();
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();
                Shoot(host, shotName);
            }
            catch (Exception ex)
            {
                errors.Add("例外: " + ex);
            }
            finally
            {
                host.Close();
            }
            Collect(errors);
            return errors;
        });
    }

    /// <summary>ダイアログを (モードレスで) 開き、操作 (act) してから撮影して閉じる。</summary>
    public static List<string> OpenDialog(Func<Form> create, Action<Form>? act, string shotName)
    {
        return OnSta(() =>
        {
            lock (Ui.TestMessages) Ui.TestMessages.Clear();
            var errors = new List<string>();
            Form? form = null;
            try
            {
                form = create();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, 0);
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                act?.Invoke(form);
                Application.DoEvents();
                if (!form.IsDisposed) Shoot(form, shotName);
            }
            catch (Exception ex)
            {
                errors.Add("例外: " + ex);
            }
            finally
            {
                if (form is not null && !form.IsDisposed) form.Close();
                form?.Dispose();
            }
            Collect(errors);
            return errors;
        });
    }

    /// <summary>画面を PNG に撮る。</summary>
    public static string Shoot(Control c, string name)
    {
        var safe = string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var path = Path.Combine(ShotsDir, safe + ".png");
        using var bmp = new Bitmap(Math.Max(1, c.Width), Math.Max(1, c.Height));
        c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        return path;
    }

    /// <summary>記録したメッセージ (業務メッセージも含む)。</summary>
    public static List<string> Messages()
    {
        lock (Ui.TestMessages) return Ui.TestMessages.ToList();
    }

    private static void Collect(List<string> errors)
    {
        lock (Ui.TestMessages)
            errors.AddRange(Ui.TestMessages.Where(m => m.StartsWith("EXCEPTION|") || m.StartsWith("ERROR|")));
    }
}
