using System.Text;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// G4 (EDI・EB) で直した不具合の確認。複製 DB (KIKAN_CS_TESTDB) があるときだけ動かす (書き込むため)。
/// </summary>
[Collection("G4Fix")]
public sealed class G4FixTests
{
    private static Database Db() => new(TestDatabases.ConnectionString);

    private static User Admin(Database db) =>
        new MasterService(db, new AuditService(db)).ListUsers(false).First(u => u.LoginId == "admin");

    private static EbImportService Eb(Database db)
    {
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var invoice = new InvoiceService(db, audit, master);
        return new EbImportService(db, audit, master, invoice, new ReceiptService(db, audit, master, invoice));
    }

    private static string WriteCsv(EbFormat format, params string[] data)
    {
        var lines = new List<string>();
        if (format.HasHeaderLine) lines.Add("勘定日,入出金区分,金額,振込依頼人名,摘要");
        lines.AddRange(data);
        var path = Path.Combine(Path.GetTempPath(), "g4fix_" + Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllLines(path, lines, EbFileReader.ResolveEncoding(format.FileEncoding));
        return path;
    }

    [SkippableFact]
    public void EB_勘定日を読めない行は取り込まず理由を残す()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) が無いため書き込むテストはしない。");

        // 以前は取り込んでしまい、入金伝票が今日の日付で計上されていた
        var db = Db();
        var eb = Eb(db);
        var format = eb.GetFormat("CSV_STD")!;
        var path = WriteCsv(format,
            "2026/10/01,1,1000,ｹﾞﾝｷｼｮｳｼﾞ,ﾌﾘｺﾐ",
            "ﾋﾂﾞｹﾅｼ,1,2000,ｹﾞﾝｷｼｮｳｼﾞ,ﾌﾘｺﾐ");

        var result = eb.Import(Admin(db), path, "CSV_STD");

        Assert.Equal(1, result.DepositCount);
        Assert.Equal(1, result.SkippedCount);
        var lineNo = format.HasHeaderLine ? 3 : 2;
        Assert.Contains($"{lineNo} 行目 : 勘定日を読めないため取り込みません。", result.Warnings);
        Assert.All(eb.ListLines(result.ImportId), l => Assert.NotNull(l.ValueDate));
    }

    [SkippableFact]
    public void EB_入金先の口座科目が空なら入金を作らずに知らせる()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) が無いため書き込むテストはしない。");

        // 以前は ACC_BANK が無いと GetConfig が "" を返し、科目が空のまま入金伝票を作ろうとしていた
        var db = Db();
        var eb = Eb(db);
        var admin = Admin(db);
        var format = eb.GetFormat("CSV_STD")!;
        var path = WriteCsv(format, "2026/10/02,1,3333,ﾃｽﾄｶｲｼｬ,ﾌﾘｺﾐ");
        var result = eb.Import(admin, path, "CSV_STD");
        var line = eb.ListLines(result.ImportId).Single();
        eb.Confirm(admin, line.LineId, "P0040", learn: false);

        var saved = db.Scalar("SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = 'ACC_BANK';") as string;
        db.Execute("UPDATE dbo.m_eb_format SET DepositAccountCode = NULL WHERE FormatCode = 'CSV_STD';");
        db.Execute("DELETE FROM dbo.m_system_config WHERE ConfigKey = 'ACC_BANK';");
        try
        {
            var ex = Assert.Throws<BusinessException>(() => eb.CreateReceipt(admin, line.LineId));
            Assert.Equal("入金先の口座科目が決まっていません。設定 ACC_BANK を確認してください。", ex.Message);
            Assert.Null(eb.GetLine(line.LineId)!.ReceiptId);
        }
        finally
        {
            if (saved is not null)
                db.Execute("INSERT INTO dbo.m_system_config (ConfigKey, ConfigValue) VALUES ('ACC_BANK', @V);", ("@V", saved));
        }

        // 設定を戻せば作れる
        Assert.True(eb.CreateReceipt(admin, line.LineId) > 0);
    }

    [SkippableFact]
    public void EDI_実行者が見つからなければ失敗として記録し_実行中のまま残さない()
    {
        Skip.If(TestDatabases.CopyName is null, "複製 DB (KIKAN_CS_TESTDB) が無いため書き込むテストはしない。");

        var db = Db();
        var empty = Directory.CreateTempSubdirectory("g4fix-edi-").FullName;

        // 複製の本体にだけいる利用者を実行者にする。利用者を引く側 (MasterService) は子会社の複製に向けるので、
        // その利用者は「見つからない」 (外部キーがあるため、本体から利用者を消すことはできない)
        var userId = Convert.ToInt32(db.Scalar(@"
INSERT INTO dbo.m_user (LoginId, UserName, PasswordHash, PasswordSalt, RoleCode, DeptCode)
OUTPUT INSERTED.UserId
VALUES (@L, N'G4 確認用', 0x00, 0x00, N'ACCOUNTING', N'D100');", ("@L", "g4fix" + DateTime.Now.ToString("HHmmssfff"))));
        var other = new Database(ConnectionStrings.WithDatabase(TestDatabases.Server, TestDatabases.CopyName + "_C002"));
        Skip.If(other.Scalar("SELECT 1 FROM dbo.m_user WHERE UserId = @Id;", ("@Id", userId)) is not null,
            "子会社の複製にも同じ番号の利用者がいる。");

        db.Execute(@"
UPDATE dbo.m_edi_interface SET NextRunAt = DATEADD(DAY, 1, SYSDATETIME()) WHERE InterfaceCode <> N'EDI-RC-01';
UPDATE dbo.m_edi_interface
   SET RunAsUserId = @U, SourcePath = @P, ArchivePath = @P,
       NextRunAt = DATEADD(HOUR, -1, SYSDATETIME()), RunningSince = NULL
 WHERE InterfaceCode = N'EDI-RC-01';", ("@U", userId), ("@P", empty));

        var audit = new AuditService(db);
        var master = new MasterService(other, new AuditService(other));
        var quotation = new QuotationService(db, audit, master);
        var edi = new EdiService(db, audit, master, new PurchaseOrderService(db, audit, master, quotation),
            new MailNotifier(new AppSettings()));

        // 以前は例外で抜け、ジョブは RUNNING のまま、連携は 30 分「実行中」で止まっていた
        var jobs = edi.RunDue();

        var job = Assert.Single(jobs);
        Assert.Equal(EdiCodes.StatusFailed, job.Status);
        Assert.Contains("実行する利用者が見つかりません。", job.Message);
        Assert.Equal(EdiCodes.StatusFailed, db.Scalar("SELECT Status FROM dbo.t_edi_job_log WHERE JobLogId = @Id;", ("@Id", job.JobLogId)));
        Assert.Null(db.Scalar("SELECT RunningSince FROM dbo.m_edi_interface WHERE InterfaceCode = N'EDI-RC-01';") as DateTime?);
        Assert.Equal(EdiCodes.StatusFailed, db.Scalar("SELECT LastStatus FROM dbo.m_edi_interface WHERE InterfaceCode = N'EDI-RC-01';"));
        // 失敗の通知も記録される (SMTP 無効なので未送信)
        Assert.Equal(EdiCodes.NotifySkipped, db.Scalar("SELECT Status FROM dbo.t_edi_notification WHERE JobLogId = @Id;", ("@Id", job.JobLogId)));
    }
}
