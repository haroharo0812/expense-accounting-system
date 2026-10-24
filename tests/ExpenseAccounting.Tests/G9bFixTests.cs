using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 環 (お互いに参照し合う組) のほどき方の検証。
/// 以前は m_project と t_estimate が参照し合っていると名前順に消して FK_es_project で止まっていた。
/// </summary>
public sealed class DemoDeletePlanTests
{
    private static DemoDataService.ForeignKeyDetail Fk(string name, string child, string parent, bool nullable) =>
        new(name, child, parent, new[] { parent + "Id" }, nullable);

    [Fact]
    public void 環は_NULLにできる参照を先に外してほどく()
    {
        var tables = new[] { "m_project", "t_estimate", "t_estimate_line" };
        var fks = new[]
        {
            Fk("FK_pj_estimate", "m_project", "t_estimate", true),
            Fk("FK_es_project", "t_estimate", "m_project", true),
            Fk("FK_esl_head", "t_estimate_line", "t_estimate", false),
        };

        var plan = DemoDataService.PlanForDelete(tables, fks);

        Assert.Equal(2, plan.NullFirst.Count);
        Assert.True(plan.Order.IndexOf("t_estimate_line") < plan.Order.IndexOf("t_estimate"));
        Assert.Equal(3, plan.Order.Count);
    }

    [Fact]
    public void 環で片方だけNULLにできるなら_そちらを外して親子の順に消す()
    {
        var plan = DemoDataService.PlanForDelete(new[] { "t_a", "t_b" },
            new[] { Fk("FK_a_b", "t_a", "t_b", true), Fk("FK_b_a", "t_b", "t_a", false) });

        Assert.Equal(new[] { "FK_a_b" }, plan.NullFirst.Select(f => f.Name));
        Assert.Equal(new[] { "t_b", "t_a" }, plan.Order);
    }

    [Fact]
    public void 環が無ければ_何もNULLにしない()
    {
        var plan = DemoDataService.PlanForDelete(new[] { "t_parent", "t_child" },
            new[] { Fk("FK_c_p", "t_child", "t_parent", true) });

        Assert.Empty(plan.NullFirst);
        Assert.Equal(new[] { "t_child", "t_parent" }, plan.Order);
    }
}

/// <summary>
/// デモデータの切替を流すための専用データベース。
/// 伝票データを全部入れ替えるので、並行して動く他のテストに影響しないよう、
/// 複製 (KIKAN_CS_TESTDB) をさらに複製した専用のデータベース (_Demo) を使い、最後に消す。
/// 本番では動かさない (KIKAN_CS_TESTDB が無ければ作らない)。
/// </summary>
public sealed class DemoDataSwitchFixture : IDisposable
{
    public string? Name { get; }
    public Database? Db { get; }

    public DemoDataSwitchFixture()
    {
        if (TestDatabases.CopyName is null) return;
        Name = TestDatabases.CopyName + "_Demo";
        var master = Master();
        var dir = (string)master.Scalar("SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(4000));")!;
        var data = (string)master.Scalar("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS NVARCHAR(4000));")!;
        var file = Path.Combine(dir, $"kikan_cs_{Name}.bak");
        master.Execute($"BACKUP DATABASE [{TestDatabases.MainDatabase}] TO DISK = @F WITH COPY_ONLY, INIT, FORMAT;", ("@F", file));
        Drop(master);
        var files = master.Query("RESTORE FILELISTONLY FROM DISK = @F;",
            r => (Logical: r.GetString(r.GetOrdinal("LogicalName")), Type: r.GetString(r.GetOrdinal("Type"))), ("@F", file));
        var moves = string.Join(", ", files.Select((f, i) =>
            "MOVE N'" + f.Logical.Replace("'", "''") + "' TO N'"
            + Path.Combine(data, Name + (f.Type == "L" ? $"_log{i}.ldf" : $"_{i}.mdf")) + "'"));
        master.Execute($"RESTORE DATABASE [{Name}] FROM DISK = @F WITH REPLACE, {moves};", ("@F", file));

        // 復元した DB は元の DB の設定を引き継ぐ（AUTO_CLOSE ON の頃のバックアップなら ON のまま）ので、OFF にし直す
        master.Execute($"ALTER DATABASE [{Name}] SET AUTO_CLOSE OFF;");
        try { File.Delete(file); } catch { /* SQL Server のフォルダは消せないことがある */ }
        Db = new Database(ConnectionStrings.WithDatabase(TestDatabases.Server, Name));
    }

    private static Database Master() => new(ConnectionStrings.WithDatabase(TestDatabases.Server, "master"));

    private void Drop(Database master) =>
        master.Execute($"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END");

    public void Dispose()
    {
        if (Name is null) return;
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        Drop(Master());
    }
}

/// <summary>
/// デモデータの切替を実際に流す。
/// 以前は (1) m_project と t_estimate の相互参照で FK_es_project に止まり、
/// (2) 止まらなくても m_partner に無い列 IsCustomer を読んで止まっていた。
/// </summary>
public sealed class DemoDataSwitchTests : IClassFixture<DemoDataSwitchFixture>
{
    private readonly DemoDataSwitchFixture _fx;

    public DemoDataSwitchTests(DemoDataSwitchFixture fx) => _fx = fx;

    /// <summary>作る件数 = 工事ごとに (工事 1 + 予算の明細) + 原価 2 件 (1・2 件目) + 出来高 1 件 (1 件目)。</summary>
    private static int ExpectedInserted(ConstructionDemoPreset p) => p.Projects.Sum(x => 1 + x.Budget.Length) + 2 + 1;

    private static int Count(DemoState st, string table) => st.Counts.Where(c => c.TableName == table).Sum(c => c.RowCount);

    /// <summary>同じデータベースを順に使うので、1 つのテストの中で順に確かめる。</summary>
    [SkippableFact]
    public void 建設業のデモへの切替とデータ無しへの切替が最後まで成功する()
    {
        Skip.If(_fx.Db is null, "KIKAN_CS_TESTDB が無いためスキップします (本番では動かさない)。");
        var db = _fx.Db!;
        var svc = new DemoDataService(db, new AuditService(db));
        var admin = new MasterService(db, new AuditService(db)).ListUsers(false).First(u => u.LoginId == "admin");

        /*--- 1. 積算と工事が参照し合っている状態から建設業 08 へ ---*/
        var before = svc.GetState();
        var historyBefore = svc.ListHistory().Count;
        Assert.True(before.TransactionRows > 0);

        var preset = ConstructionDemoPresets.Find("08")!;
        var r = svc.ApplyConstruction(admin, "08", "G9b 切替");

        Assert.Equal(before.TransactionRows, r.DeletedRows);
        Assert.Equal(ExpectedInserted(preset), r.InsertedRows);
        Assert.Equal(new[] { "監査ログとデータベース使用状況の記録は残しています。" }, r.Warnings);
        Assert.Equal(4, r.Created.Count);
        Assert.Equal(Codes.DemoConstruction, r.Mode);

        var st = svc.GetState();
        Assert.Equal("建設業 (業種別) : 電気工事", st.Label);
        Assert.Equal(3, Count(st, "m_project"));
        Assert.Equal(3, Count(st, "t_project_budget"));
        Assert.Equal(preset.Projects.Sum(x => x.Budget.Length), Count(st, "t_project_budget_line"));
        Assert.Equal(2, Count(st, "t_journal"));
        Assert.Equal(4, Count(st, "t_journal_line"));
        Assert.Equal(1, Count(st, "t_project_progress"));
        Assert.Equal(0, Count(st, "t_estimate"));
        Assert.Equal(historyBefore + 1, svc.ListHistory().Count);
        Assert.Equal("投入", svc.ListHistory()[0].ActionName);
        Assert.Equal(1, Convert.ToInt32(db.Scalar(
            "SELECT IsLicensed FROM dbo.m_construction_type WHERE ConstTypeCode = N'08';")));

        /*--- 2. 29 業種のどれにも切り替わる ---*/
        var history = svc.ListHistory().Count;
        foreach (var p in ConstructionDemoPresets.All)
        {
            var x = svc.ApplyConstruction(admin, p.ConstTypeCode);
            Assert.True(x.Warnings.Count == 1, p.ConstTypeCode + " : " + string.Join(" / ", x.Warnings));
            Assert.Equal(ExpectedInserted(p), x.InsertedRows);
            var s2 = svc.GetState();
            Assert.Equal("建設業 (業種別) : " + p.ConstTypeName, s2.Label);
            Assert.Equal(3, Count(s2, "m_project"));
            Assert.Equal(2, Count(s2, "t_journal"));
            Assert.Equal(1, Count(s2, "t_project_progress"));
            Assert.Equal(++history, svc.ListHistory().Count);
        }

        /*--- 3. データ無し ---*/
        var demoRows = svc.GetState().TransactionRows;
        var k = svc.Clear(admin, " 削除 ", "G9b", false);
        Assert.Equal(demoRows, k.DeletedRows);
        Assert.Equal(Codes.DemoNone, k.Mode);
        var st3 = svc.GetState();
        Assert.Equal("データ無し (本番開始)", st3.Label);
        Assert.Equal(0, st3.TransactionRows);
        Assert.Equal("削除", svc.ListHistory()[0].ActionName);
        Assert.Equal(demoRows, svc.ListHistory()[0].DeletedRows);

        // データ無しからでも建設業のデモを入れられる
        var again = svc.ApplyConstruction(admin, "01");
        Assert.Equal(0, again.DeletedRows);
        Assert.Equal(ExpectedInserted(ConstructionDemoPresets.Find("01")!), again.InsertedRows);
    }
}

/// <summary>
/// 同じ秒に取った 2 つの記録の比べ方 (複製 DB に書き込むので KIKAN_CS_TESTDB があるときだけ)。
/// 以前は記録の時刻が同じだと前後を入れ替えず、逆の順に比べてしまうことがあった。
/// </summary>
public sealed class DbStatSameSecondTests
{
    [SkippableFact]
    public void 同じ秒に取った記録は_番号の小さいほうを前として比べる()
    {
        Skip.If(TestDatabases.CopyName is null, "KIKAN_CS_TESTDB が無いためスキップします (本番では動かさない)。");
        var db = new Database(TestDatabases.ConnectionString);
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var service = new DbStatService(db, audit, master);
        var admin = master.ListUsers(false).First(u => u.LoginId == "admin");

        var a = service.Take(admin, "G9b 同じ秒 1");
        var b = service.Take(admin, "G9b 同じ秒 2");
        // 同じ時刻にそろえる (秒の境目をまたいでも確かめられるように)
        db.Execute("UPDATE dbo.t_db_snapshot SET TakenAt = (SELECT TakenAt FROM dbo.t_db_snapshot WHERE SnapshotId = @A) WHERE SnapshotId = @B;",
            ("@A", a.SnapshotId), ("@B", b.SnapshotId));

        var g = service.Compare(b.SnapshotId, a.SnapshotId);
        Assert.Equal(a.SnapshotId, g.From.SnapshotId);
        Assert.Equal(b.SnapshotId, g.To.SnapshotId);

        service.DeleteSnapshot(admin, a.SnapshotId);
        service.DeleteSnapshot(admin, b.SnapshotId);
    }
}
