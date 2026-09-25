using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 期日管理で足した入れ物を、実データベースに対して確かめる。
///
/// 06_notes_schema.sql は既存のデータベースにもあとから当てる作りにしてある。
/// 当て漏れがあると画面が開いた瞬間に落ちるため、
/// 表・勘定科目・設定・機能・ビューが揃っているかをここで見る。
///
/// SQL Server に接続できない環境ではスキップする。
/// </summary>
public class NoteDatabaseTests
{
    private const string ConnectionString =
        @"Server=.\SQLEXPRESS;Database=ExpenseAccountingDb;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;";

    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static int Count(string sql, params (string, object?)[] p)
        => Convert.ToInt32(Db.Value!.Scalar(sql, p));

    /*================================================================
     * 入れ物
     *==============================================================*/

    [SkippableFact]
    public void 証書の表が3つとも作られている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        foreach (var t in new[] { "t_note", "t_note_event", "t_note_application" })
        {
            Assert.True(
                Count("SELECT COUNT(*) FROM sys.tables WHERE name = @N;", ("@N", t)) == 1,
                $"{t} が無い。06_notes_schema.sql を当てていない可能性がある");
        }
    }

    [SkippableFact]
    public void 取引先マスタに決済条件の列が足されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        foreach (var c in new[] { "SettlementType", "BillSiteDays", "CashRatio" })
        {
            Assert.True(
                Count(@"SELECT COUNT(*) FROM sys.columns
WHERE object_id = OBJECT_ID(N'dbo.m_partner') AND name = @N;", ("@N", c)) == 1,
                $"m_partner.{c} が無い");
        }
    }

    [SkippableFact]
    public void 期日の一覧ビューが引ける()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        Assert.Equal(1, Count("SELECT COUNT(*) FROM sys.views WHERE name = N'v_due_schedule';"));

        /* 引けること自体を確かめる。0 件でもよい (中身は業務データ次第)。 */
        var rows = Db.Value!.Query(
            "SELECT TOP (50) Direction, SourceType, DueDate, Amount FROM dbo.v_due_schedule;",
            r => new
            {
                Direction = r.GetString(0),
                SourceType = r.GetString(1),
                DueDate = r.GetDateTime(2),
                Amount = r.GetDecimal(3),
            });

        foreach (var r in rows)
        {
            Assert.Contains(r.Direction, new[] { Codes.DueIn, Codes.DueOut });
            Assert.Contains(r.SourceType, new[] { "INVOICE", "PAYABLE", "NOTE" });
            Assert.True(r.Amount > 0m, "期日一覧に 0 円以下の行が出ている");
        }
    }

    /*================================================================
     * 勘定科目・設定・機能
     *==============================================================*/

    [SkippableFact]
    public void 証書で使う勘定科目が6つとも登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var codes = new[] { "1145", "1146", "1147", "2105", "2106", "7120" };

        foreach (var c in codes)
        {
            Assert.True(
                Count("SELECT COUNT(*) FROM dbo.m_account WHERE AccountCode = @C AND IsActive = 1;",
                      ("@C", c)) == 1,
                $"勘定科目 {c} が無い");
        }
    }

    [SkippableFact]
    public void 新しい勘定科目にも連結科目が対応づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        Skip.If(Count("SELECT COUNT(*) FROM sys.tables WHERE name = N'm_consol_account';") == 0,
                "連結決算を使わないデータベースのためスキップします。");

        /* 05_extension_seed.sql は 06 より前に流れるため、
           あとから足した科目は 06 側で入れている。その入れ漏れを見る。 */
        var missing = Db.Value!.Query(@"
SELECT a.AccountCode
FROM dbo.m_account a
WHERE a.AccountCode IN (N'1145', N'1146', N'1147', N'2105', N'2106', N'7120')
  AND a.IsActive = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.m_consol_account c
                  WHERE c.ConsolAccountCode = a.AccountCode);",
            r => r.GetString(0));

        Assert.True(missing.Count == 0,
            "連結科目に対応づかない勘定科目がある : " + string.Join(", ", missing));
    }

    [SkippableFact]
    public void 証書の設定キーがすべて入っていて_科目を指している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var accountKeys = new[]
        {
            Codes.CfgAccNoteReceivable, Codes.CfgAccNotePayable,
            Codes.CfgAccDensaiReceivable, Codes.CfgAccDensaiPayable,
            Codes.CfgAccNoteDishonored, Codes.CfgAccNoteSaleLoss,
        };

        foreach (var key in accountKeys)
        {
            var value = Db.Value!.QueryFirst(
                "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;",
                r => r.IsDBNull(0) ? null : r.GetString(0), ("@K", key));

            Assert.False(string.IsNullOrWhiteSpace(value), $"設定 {key} が無い");

            Assert.True(
                Count("SELECT COUNT(*) FROM dbo.m_account WHERE AccountCode = @C AND IsActive = 1;",
                      ("@C", value)) == 1,
                $"設定 {key} = {value} に当たる勘定科目が無い");
        }
    }

    [SkippableFact]
    public void 期日の設定値は数字で_日数として意味がある()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var alert = Db.Value!.QueryFirst(
            "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;",
            r => r.GetString(0), ("@K", Codes.CfgNoteAlertDays));

        Assert.True(int.TryParse(alert, out var days), $"NOTE_ALERT_DAYS が数字でない : {alert}");
        Assert.InRange(days, 1, 365);

        var months = Db.Value!.QueryFirst(
            "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;",
            r => r.GetString(0), ("@K", Codes.CfgDueScheduleMonths));

        Assert.True(int.TryParse(months, out var m), $"DUE_SCHEDULE_MONTHS が数字でない : {months}");
        Assert.InRange(m, 1, 60);
    }

    [SkippableFact]
    public void 新しい3画面が機能マスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        foreach (var f in Keys)
        {
            Assert.True(
                Count("SELECT COUNT(*) FROM dbo.m_feature WHERE FeatureKey = @K AND IsActive = 1;",
                      ("@K", f)) == 1,
                $"機能 {f} が無い。メニューに出ない");
        }
    }

    [SkippableFact]
    public void 新しい機能を開けるロールが決まっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        /* DefaultRoles が空だと、誰のメニューにも出ない。 */
        foreach (var f in Keys)
        {
            var roles = Db.Value!.QueryFirst(
                "SELECT DefaultRoles FROM dbo.m_feature WHERE FeatureKey = @K;",
                r => r.IsDBNull(0) ? null : r.GetString(0), ("@K", f));

            Assert.False(string.IsNullOrWhiteSpace(roles),
                $"機能 {f} に既定ロールが無い。誰も開けない");

            /* 会計の画面なので、経理は必ず入っている */
            Assert.Contains(Codes.RoleAccounting, roles!.Split(','));
        }
    }

    private static readonly string[] Keys =
    {
        Codes.Features.FinNote, Codes.Features.FinDueSchedule, Codes.Features.RepDetail,
    };

    /*================================================================
     * 保存されているデータの筋
     *==============================================================*/

    [SkippableFact]
    public void 証書のコード値は決めた範囲に収まっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var bad = Db.Value!.Query(@"
SELECT NoteNo, NoteKind, InstrumentType, Status
FROM dbo.t_note
WHERE NoteKind NOT IN (N'RECEIVABLE', N'PAYABLE')
   OR InstrumentType NOT IN (N'BILL', N'DENSAI', N'FACTORING', N'CHECK')
   OR Status NOT IN (N'HELD', N'ENDORSED', N'DISCOUNTED', N'FACTORED',
                     N'SETTLED', N'DISHONORED', N'CANCELED');",
            r => $"{r.GetString(0)} ({r.GetString(1)}/{r.GetString(2)}/{r.GetString(3)})");

        Assert.True(bad.Count == 0, "知らないコード値の証書がある : " + string.Join(", ", bad));
    }

    [SkippableFact]
    public void 証書の期日は振出日より前にならない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var bad = Db.Value!.Query(
            "SELECT NoteNo FROM dbo.t_note WHERE DueDate < IssueDate;",
            r => r.GetString(0));

        Assert.True(bad.Count == 0, "期日が振出日より前の証書がある : " + string.Join(", ", bad));
    }

    [SkippableFact]
    public void 消し込みの合計は証書の金額を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var bad = Db.Value!.Query(@"
SELECT n.NoteNo, n.Amount, SUM(a.AppliedAmount) AS Applied
FROM dbo.t_note n
INNER JOIN dbo.t_note_application a ON a.NoteId = n.NoteId
GROUP BY n.NoteNo, n.Amount
HAVING SUM(a.AppliedAmount) > n.Amount;",
            r => $"{r.GetString(0)} (券面 {r.GetDecimal(1):N0} < 充当 {r.GetDecimal(2):N0})");

        Assert.True(bad.Count == 0, "充当が券面を超えている証書がある : " + string.Join(", ", bad));
    }

    [SkippableFact]
    public void できごとの通番は証書ごとに1から連番になっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var bad = Db.Value!.Query(@"
SELECT n.NoteNo
FROM dbo.t_note n
INNER JOIN dbo.t_note_event e ON e.NoteId = n.NoteId
GROUP BY n.NoteNo
HAVING MIN(e.EventNo) <> 1
    OR MAX(e.EventNo) <> COUNT(*)
    OR COUNT(DISTINCT e.EventNo) <> COUNT(*);",
            r => r.GetString(0));

        Assert.True(bad.Count == 0, "できごとの通番が飛んでいる証書がある : " + string.Join(", ", bad));
    }

    [SkippableFact]
    public void 決済済みの証書には決済日が入っている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var bad = Db.Value!.Query(
            "SELECT NoteNo FROM dbo.t_note WHERE Status = N'SETTLED' AND SettledDate IS NULL;",
            r => r.GetString(0));

        Assert.True(bad.Count == 0, "決済済みなのに決済日が無い証書がある : " + string.Join(", ", bad));
    }

    [SkippableFact]
    public void 証書番号は重複していない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var dup = Db.Value!.Query(
            "SELECT NoteNo FROM dbo.t_note GROUP BY NoteNo HAVING COUNT(*) > 1;",
            r => r.GetString(0));

        Assert.True(dup.Count == 0, "証書番号が重複している : " + string.Join(", ", dup));
    }
}
