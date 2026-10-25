// 機能説明書用: テストで撮っていない画面 (ダイアログ) を DrawToBitmap で撮る。データは読むだけ。
using System.Reflection;
using ExpenseAccounting.App;
using ExpenseAccounting.App.Controls;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

internal static class P
{
    static string Out = "";

    [STAThread]
    static void Main(string[] args)
    {
        Out = args[0];
        Directory.CreateDirectory(Out);
        ApplicationConfiguration.Initialize();
        Ui.TestMode = true;
        Ui.TestConfirmAnswer = false;   // 確認には「いいえ」と答える (書き込みをしない)
        var settings = AppSettings.Load();
        var s0 = new Session(settings);
        Shot("W_ログイン", () => new LoginForm(s0));
        Shot("W_接続設定", () => new ConnectionSettingsForm(settings, null));

        var s = new Session(settings);
        var parent = s.Companies.ListCompanies().FirstOrDefault(c => c.IsParent);
        if (parent is not null) s.SwitchCompany(parent);
        s.SetUser(s.Master.ListUsers(false).First(u => u.LoginId == "admin"));

        Shot("W_メイン画面", () => new MainForm(s) { WindowState = FormWindowState.Normal, Size = new Size(1440, 900) });
        Shot("W_パスワード変更", () => new ChangePasswordForm(s));
        Shot("W_Entra紐づけ", () => new EntraLinkForm(s, new EntraSignIn { ObjectId = "00000000-0000-0000-0000-000000000000", UserPrincipalName = "user@example.com", DisplayName = "(例) 利用者" }));
        Shot("W_コメント入力", () => new CommentForm("請書の差戻し", "差戻しの理由を入力してください。", required: true, "差戻し"));
        Shot("W_理由入力", () => new ReasonForm("確定の取消", "取消の理由", "期首残高は消しますが、在庫への反映は戻しません。"));
        Shot("W_パスワード初期化", () => new PasswordInputForm("山田 一郎 (yamada) のパスワードを初期化します。"));
        Try("W_人員手配の編集", () => new AssignmentEditForm(s, s.Assignments.Get(FirstId(s, "SELECT MAX(AssignmentId) FROM t_assignment"))!));
        Try("W_EDI実行ログ詳細", () => new EdiJobDetailForm(s, FirstId(s, "SELECT MAX(JobLogId) FROM t_edi_job_log")));
        Try("W_在庫の入庫", () => new InventoryReceiveForm(s));
        Try("W_工程の完了", () =>
        {
            var lotId = FirstId(s, "SELECT TOP 1 l.LotId FROM t_lot l JOIN t_lot_process p ON p.LotId=l.LotId ORDER BY l.LotId DESC");
            return new ProcessCompleteForm(s, s.Manufacturing.ListLotProcesses(lotId).First());
        });
        Try("W_導入残高の作成", () => new OpeningCreateForm(s));
        Try("W_給与明細", () =>
        {
            var pid = FirstId(s, "SELECT MAX(PayrollId) FROM t_payroll WHERE EXISTS(SELECT 1 FROM t_payroll_detail d WHERE d.PayrollId=t_payroll.PayrollId)");
            var p = s.Payroll.Get(pid)!;
            var d = s.Payroll.GetDetail(FirstId(s, $"SELECT MIN(PayrollDetailId) FROM t_payroll_detail WHERE PayrollId={pid}"))!;
            return new PaySlipForm(s, p, d);
        });
        Try("W_工程の編集", () => new ProcessEditForm(s, s.Manufacturing.ListProcesses().First(), false));
        Try("W_工程の登録", () => new ProcessEditForm(s, new Process(), true));
        Try("W_作業依頼の編集", () => new TaskEditForm(s, s.Tasks.Get(FirstId(s, "SELECT MAX(TaskId) FROM t_task"))!));
        Try("W_作業依頼の作成", () => new TaskEditForm(s, TaskService.CreateNew(s.CurrentUser)));
        Try("W_進捗の更新", () => new TaskProgressForm(s, s.Tasks.Get(FirstId(s, "SELECT MAX(TaskId) FROM t_task"))!));
        Try("W_源泉徴収票", () =>
        {
            var y = FirstId(s, "SELECT MAX(TargetYear) FROM t_withholding_slip");
            return new WithholdingSlipForm(s, s.Payroll.ListSlips(y).First());
        });
        Try("W_利用者の編集", () => new UserEditForm(s, s.Master.ListUsers(false).First(u => u.LoginId == "yamada")));
        Try("W_利用者の追加", () => new UserEditForm(s, null));
        Try("W_部門の編集", () => new DeptEditForm(s, s.Master.ListDepartments().First()));
        Try("W_勘定科目の編集", () => new AccountEditForm(s, s.Master.ListAccounts().First()));
        Try("W_経費費目の編集", () => new CategoryEditForm(s, s.Master.ListCategories().First()));
        Try("W_取引先の編集", () => new PartnerEditForm(s, s.Master.ListPartners().First()));
        var dummy = Path.Combine(Out, "..", "領収書_サンプル.pdf");
        File.WriteAllText(dummy, "%PDF-1.4\n%sample\n");
        Try("W_証憑の登録", () => new EvidenceAddForm(s, new[] { Path.GetFullPath(dummy) }));

        Modal("W_棚卸調整", s, () => new InventoryView(s), "Adjust", selectFirst: true);
        Modal("W_費用の性質", s, () => new ManagementView(s), "ShowBehavior", selectFirst: false);
        Modal("W_担当者の変更", s, () => new TaskListView(s), "Assign", selectFirst: true);
        Console.WriteLine("done");
    }

    static int FirstId(Session s, string sql) => Convert.ToInt32(s.Db.Scalar(sql) ?? 0);

    static void Try(string name, Func<Form> make)
    {
        try { Shot(name, make); } catch (Exception ex) { Console.WriteLine($"FAIL {name}: {ex.GetBaseException().Message}"); }
    }

    static void Shot(string name, Func<Form> make)
    {
        lock (Ui.TestMessages) Ui.TestMessages.Clear();
        using var f = make();
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-4000, 0);
        f.ShowInTaskbar = false;
        f.Show();
        Application.DoEvents();
        Thread.Sleep(300);
        Application.DoEvents();
        Save(f, name);
        f.Close();
        lock (Ui.TestMessages) foreach (var m in Ui.TestMessages) Console.WriteLine($"  msg {name}: {m}");
    }

    static void Save(Control c, string name)
    {
        using var bmp = new Bitmap(Math.Max(1, c.Width), Math.Max(1, c.Height));
        c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
        bmp.Save(Path.Combine(Out, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("saved " + name);
    }

    /// <summary>画面の非公開メソッドを呼び、開いたモーダルのダイアログを撮って閉じる。</summary>
    static void Modal(string name, Session s, Func<ViewBase> make, string method, bool selectFirst)
    {
        try
        {
            using var host = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, 0), ClientSize = new Size(1440, 860), ShowInTaskbar = false };
            var v = make();
            host.Controls.Add(v);
            host.Show();
            Application.DoEvents();
            v.ReloadData();
            Application.DoEvents();
            if (selectFirst)
            {
                foreach (var g in All(v).OfType<DataGridView>())
                    if (g.Rows.Count > 0) { g.CurrentCell = g.Rows[0].Cells.Cast<DataGridViewCell>().First(c => c.Visible); }
            }
            var t = new System.Windows.Forms.Timer { Interval = 700 };
            var done = false;
            t.Tick += (_, _) =>
            {
                var dlg = Application.OpenForms.Cast<Form>().LastOrDefault(f => f != host && f.Visible && f.Modal);
                if (dlg is null || done) return;
                done = true; t.Stop();
                Save(dlg, name);
                dlg.DialogResult = DialogResult.Cancel;
                dlg.Close();
            };
            t.Start();
            v.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(v, null);
            t.Stop();
            if (!done) Console.WriteLine($"FAIL {name}: ダイアログが開かなかった");
            lock (Ui.TestMessages) foreach (var m in Ui.TestMessages) Console.WriteLine($"  msg {name}: {m}");
            host.Close();
        }
        catch (Exception ex) { Console.WriteLine($"FAIL {name}: {ex.GetBaseException().Message}"); }
    }

    static IEnumerable<Control> All(Control c) { foreach (Control x in c.Controls) { yield return x; foreach (var y in All(x)) yield return y; } }
}
