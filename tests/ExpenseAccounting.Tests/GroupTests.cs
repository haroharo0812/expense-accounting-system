using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/*====================================================================
 * グループ会社・連結・分散処理
 *==================================================================*/

/// <summary>
/// 会社をまたぐ機能は実データベースが要るため、接続できない環境では
/// スキップする。事前に DbSetup を --demo 付きで実行しておくこと。
/// </summary>
public class GroupIntegrationTests
{
    private static readonly string BaseConnection = TestDatabases.ConnectionString;

    private static readonly Lazy<AppSettings?> Settings = new(() =>
    {
        var s = new AppSettings { ConnectionString = BaseConnection, ControlDatabase = TestDatabases.ControlDatabase };
        return new Database(s.ControlConnectionString).TestConnection() is null ? s : null;
    });

    private static bool Available => Settings.Value is not null;

    private static (CompanyService Companies, ClusterService Cluster) Control()
    {
        var s = Settings.Value!;
        return (new CompanyService(s), new ClusterService(s));
    }

    /*================================================================
     * グループ会社
     *==============================================================*/

    [SkippableFact]
    public void グループ会社は親会社がちょうど1社ある()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();

        var parents = companies.ListCompanies().Where(c => c.IsParent).ToList();
        Assert.Single(parents);
    }

    [SkippableFact]
    public void 会社ごとに別のデータベースが割り当てられている()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();

        var list = companies.ListCompanies();
        Assert.True(list.Count >= 2, "グループ会社が 2 社以上あること");

        var names = list.Select(c => c.DatabaseName).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [SkippableFact]
    public void 各社のデータベースに接続でき自分の会社コードを持っている()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();

        foreach (var c in companies.ListCompanies())
        {
            Assert.Null(companies.TestCompany(c));

            var db = companies.DatabaseFor(c);
            var code = db.Scalar(
                "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = N'COMPANY_CODE';");

            Assert.Equal(c.CompanyCode, code?.ToString());
        }
    }

    [SkippableFact]
    public void 会社のデータは互いに独立している()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();

        // 同じ仕訳番号でも、会社が違えば別の行として存在しうる。
        // ここでは「片方だけに入れたデータが、もう片方から見えない」ことを確かめる。
        var list = companies.ListCompanies().Take(2).ToList();
        Skip.If(list.Count < 2, "会社が 2 社未満のためスキップします。");

        var a = companies.DatabaseFor(list[0]);
        var b = companies.DatabaseFor(list[1]);

        var key = $"TEST_ISOLATION_{Guid.NewGuid():N}"[..40];
        try
        {
            a.Execute(
                "INSERT INTO dbo.m_system_config (ConfigKey, ConfigValue) VALUES (@K, N'1');",
                ("@K", key));

            var inA = Convert.ToInt32(a.Scalar(
                "SELECT COUNT(*) FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key)));
            var inB = Convert.ToInt32(b.Scalar(
                "SELECT COUNT(*) FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key)));

            Assert.Equal(1, inA);
            Assert.Equal(0, inB);
        }
        finally
        {
            a.Execute("DELETE FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key));
        }
    }

    [SkippableFact]
    public void 同じデータベースを2社に割り当てられない()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();

        var list = companies.ListCompanies();
        Skip.If(list.Count < 2, "会社が 2 社未満のためスキップします。");

        var target = list[1];
        var duplicate = new Company
        {
            CompanyCode = target.CompanyCode,
            CompanyName = target.CompanyName,
            ShortName = target.ShortName,
            DatabaseName = list[0].DatabaseName,   // 1 社目と同じデータベース
            OwnershipRatio = target.OwnershipRatio,
            FiscalMonth = target.FiscalMonth,
        };

        var ex = Assert.Throws<BusinessException>(() => companies.Save(duplicate));
        Assert.Contains("データベース", ex.Message);
    }

    /*================================================================
     * 連結
     *==============================================================*/

    private static (ConsolidationService Consol, User Actor, int FiscalYear) ConsolServices()
    {
        var (companies, _) = Control();
        var parent = companies.GetParent()!;
        var db = companies.DatabaseFor(parent);
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);

        var year = int.TryParse(master.GetConfig(Codes.CfgCurrentFiscalYear, "2026"), out var y) ? y : 2026;
        return (new ConsolidationService(db, audit, master, companies),
                master.ListUsers().First(u => u.LoginId == "keiri"), year);
    }

    [SkippableFact]
    public void 連結科目は各社の勘定科目をすべて受けられる()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();
        var (consol, _, _) = ConsolServices();

        var accounts = consol.ListAccounts().Select(a => a.ConsolAccountCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var c in companies.ListCompanies())
        {
            var map = consol.BuildMappingFor(c.CompanyCode);
            var db = companies.DatabaseFor(c);

            var unmapped = db.Query(@"
SELECT AccountCode FROM dbo.m_account
WHERE IsActive = 1 AND StatementType IN (N'BS', N'PL') AND AccountCode <> N'9999';",
                r => r.GetString(0))
                .Where(code => !map.ContainsKey(code) && !accounts.Contains(code))
                .ToList();

            Assert.True(unmapped.Count == 0,
                $"{c.CompanyCode} で連結科目に対応づかない勘定科目があります : {string.Join(", ", unmapped)}");
        }
    }

    [SkippableFact]
    public void 取り込んだ各社の残高は貸借が一致する()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year);
        try
        {
            foreach (var c in consol.ListConsolCompanies(id))
            {
                Assert.Equal(Codes.ImpDone, c.ImportStatus);
                Assert.Equal(c.TotalDebit, c.TotalCredit);
            }
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 自動生成した消去仕訳はすべて貸借が一致する()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            var elims = consol.ListEliminations(id);
            Assert.NotEmpty(elims);

            foreach (var e in elims)
            {
                Assert.True(e.IsBalanced,
                    $"消去仕訳 No.{e.ElimNo} ({e.Description}) の貸借が一致しません : " +
                    $"借方 {e.TotalDebit:N0} / 貸方 {e.TotalCredit:N0}");
                Assert.NotEmpty(e.Lines);
            }
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 連結後も貸借の関係が保たれる()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            var sheet = consol.GetWorksheet(id);

            decimal Sum(string statement, params string[] types) =>
                sheet.Where(r => r.StatementType == statement && types.Contains(r.AccountType))
                     .Sum(r => r.StatementAmount);

            // 資産 - 負債 - 純資産 = 収益 - 費用 (当期純利益)
            var bs = Sum("BS", "ASSET") - Sum("BS", "LIABILITY") - Sum("BS", "EQUITY");
            var pl = Sum("PL", "REVENUE") - Sum("PL", "EXPENSE");

            Assert.Equal(bs, pl);
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 精算表は貸借対照表を先に並べる()
    {
        // C# 版の不具合を修正: OrderByDescending(StatementType) で PL が先に来ていた。コメントどおり BS → PL にした
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year);
        try
        {
            var sheet = consol.GetWorksheet(id);
            Assert.NotEmpty(sheet);
            Assert.Equal("BS", sheet[0].StatementType);
            var firstPl = sheet.FindIndex(r => r.StatementType == "PL");
            Assert.True(firstPl > 0);
            Assert.All(sheet.Skip(firstPl), r => Assert.Equal("PL", r.StatementType));
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 内部売上と内部債権は連結で消える()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            var interco = consol.ListInterco(id);
            Skip.If(interco.Count == 0, "内部取引のデータが無いためスキップします。");

            var sheet = consol.GetWorksheet(id);
            decimal Simple(string code) => sheet.FirstOrDefault(r => r.ConsolAccountCode == code)?.Simple ?? 0m;
            decimal Consolidated(string code) => sheet.FirstOrDefault(r => r.ConsolAccountCode == code)?.Consolidated ?? 0m;

            // 内部売上 (収益側) の合計だけ、連結で減っているはず
            var internalSales = interco
                .Where(i => i.IntercoType == Codes.IcSales && i.ConsolAccountCode is "4110" or "4120")
                .Sum(i => Math.Min(i.Amount, i.CounterAmount == 0 ? i.Amount : i.CounterAmount));

            var salesBefore = Simple("4110") + Simple("4120");
            var salesAfter = Consolidated("4110") + Consolidated("4120");

            Assert.Equal(internalSales, salesBefore - salesAfter);
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 関係会社株式は投資と資本の消去で全額消える()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            var sheet = consol.GetWorksheet(id);
            var row = sheet.FirstOrDefault(r => r.ConsolAccountCode == "1650");
            Skip.If(row is null || row.Simple == 0m, "関係会社株式の残高が無いためスキップします。");

            Assert.Equal(0m, row!.Consolidated);
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 持分が100未満の子会社には非支配株主持分が立つ()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();
        var (consol, actor, year) = ConsolServices();

        var hasMinority = companies.ListCompanies()
            .Any(c => !c.IsParent && c.ConsolidationScope == Codes.ConsolFull && c.OwnershipRatio < 100m);
        Skip.IfNot(hasMinority, "持分 100% 未満の子会社が無いためスキップします。");

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            var row = consol.GetWorksheet(id)
                .FirstOrDefault(r => r.ConsolAccountCode == Codes.ConsolMinority);

            Assert.NotNull(row);
            Assert.NotEqual(0m, row!.Consolidated);
        }
        finally
        {
            consol.Delete(actor, id);
        }
    }

    [SkippableFact]
    public void 確定した連結は変更できない()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (consol, actor, year) = ConsolServices();

        var id = BuildPackage(consol, actor, year, withEliminations: true);
        try
        {
            consol.Fix(actor, id);

            var ex = Assert.Throws<BusinessException>(
                () => consol.GenerateAutoEliminations(actor, id));
            Assert.Contains("確定", ex.Message);
        }
        finally
        {
            consol.Unfix(actor, id);
            consol.Delete(actor, id);
        }
    }

    /// <summary>
    /// 検証用の連結パッケージを作って取り込む。
    ///
    /// 期は通期 (13) を使う。期を絞ると、その期までの仕訳しか取り込まれず、
    /// 内部取引が対象から外れてしまうため。
    /// </summary>
    private static int BuildPackage(ConsolidationService consol, User actor, int year,
                                    bool withEliminations = false)
    {
        // 同じ年度・期の連結は 1 つだけなので、残っていれば先に消す
        foreach (var old in consol.ListConsolidations().Where(c => c.FiscalYear == year && c.PeriodNo == 13))
        {
            if (old.Status == Codes.CnsFixed) consol.Unfix(actor, old.ConsolidationId);
            consol.Delete(actor, old.ConsolidationId);
        }

        var id = consol.Create(actor, year, 13, "テスト用の連結", new DateTime(year + 1, 3, 31));

        foreach (var c in consol.ListConsolCompanies(id).Where(c => c.ConsolidationScope != Codes.ConsolNone))
            consol.ImportOneCompany(id, c.CompanyCode);

        consol.FinishImport(actor, id);

        if (withEliminations)
        {
            foreach (var c in consol.ListConsolCompanies(id).Where(c => c.ConsolidationScope != Codes.ConsolNone))
                consol.ExtractIntercoFor(id, c.CompanyCode);

            consol.GenerateAutoEliminations(actor, id);
        }

        return id;
    }

    /*================================================================
     * 統合 BI と連結税務
     *==============================================================*/

    [SkippableFact]
    public void 統合BIはすべての会社を読める()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();
        var bi = new GroupBiService(companies);

        var (_, _, year) = ConsolServices();
        var rows = bi.GetPerformance(year);

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Null(r.Error));
    }

    [SkippableFact]
    public void グループ通算は黒字会社の税額を欠損で減らす()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (companies, _) = Control();
        var bi = new GroupBiService(companies);
        var (_, _, year) = ConsolServices();

        var result = bi.CalculateGroupTax(year);
        Assert.NotEmpty(result.Rows);

        // 通算した税額は、通算しない場合を超えない
        Assert.True(result.TotalTax <= result.TaxWithoutGrouping);
        Assert.True(result.TaxSaving >= 0m);

        // 各社の通算後の所得は 0 以上
        Assert.All(result.Rows, r => Assert.True(r.AdjustedIncome >= 0m));
    }

    /*================================================================
     * 分散処理
     *==============================================================*/

    [SkippableFact]
    public void シャードは1つのノードしか掴めない()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (_, cluster) = Control();

        cluster.RegisterNode();

        var keys = Enumerable.Range(1, 5).Select(i => ($"K{i}", $"対象{i}")).ToList();
        var jobId = cluster.CreateJob("TEST_PICK", "取り出しの検証", null, keys);

        try
        {
            var picked = new List<int>();
            while (cluster.TryPickShard(jobId) is { } shard)
            {
                picked.Add(shard.ShardId);
                cluster.CompleteShard(shard.ShardId, 1, 1);
            }

            // 5 件すべてを 1 回ずつ取り出せる
            Assert.Equal(5, picked.Count);
            Assert.Equal(5, picked.Distinct().Count());

            // もう取り出せない
            Assert.Null(cluster.TryPickShard(jobId));
        }
        finally
        {
            cluster.Control.Execute("DELETE FROM dbo.t_job WHERE JobId = @Id;", ("@Id", jobId));
        }
    }

    [SkippableFact]
    public void 分散実行はすべてのシャードを処理して完了になる()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (_, cluster) = Control();
        var runner = new DistributedJobRunner(cluster);

        var keys = Enumerable.Range(1, 12).Select(i => ($"K{i}", $"対象{i}")).ToList();
        var processed = 0;

        var result = runner.CreateAndRun("TEST_RUN", "分散実行の検証", null, keys,
            shard =>
            {
                Interlocked.Increment(ref processed);
                return ShardOutcome.Rows(int.Parse(shard.ShardKey[1..]));
            });

        try
        {
            Assert.True(result.Success);
            Assert.Equal(12, result.DoneShards);
            Assert.Equal(12, processed);

            // 1 + 2 + ... + 12 = 78
            Assert.Equal(78, result.TotalRows);

            var job = cluster.GetJob(result.JobId)!;
            Assert.Equal(Codes.JobDone, job.Status);
            Assert.Equal(100m, job.ProgressRate);
        }
        finally
        {
            cluster.Control.Execute("DELETE FROM dbo.t_job WHERE JobId = @Id;", ("@Id", result.JobId));
        }
    }

    [SkippableFact]
    public void 失敗したシャードは記録され他のシャードは続行する()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (_, cluster) = Control();
        var runner = new DistributedJobRunner(cluster);

        var keys = Enumerable.Range(1, 6).Select(i => ($"K{i}", $"対象{i}")).ToList();

        var result = runner.CreateAndRun("TEST_FAIL", "失敗の扱いの検証", null, keys,
            shard => shard.ShardKey == "K3"
                ? throw new InvalidOperationException("わざと失敗させる")
                : ShardOutcome.Rows(1));

        try
        {
            Assert.False(result.Success);
            Assert.Equal(5, result.DoneShards);
            Assert.Equal(1, result.FailedShards);

            var job = cluster.GetJob(result.JobId)!;
            Assert.Equal(Codes.JobFailed, job.Status);

            var failed = job.Shards.Where(s => s.Status == Codes.ShardFailed).ToList();
            Assert.Single(failed);
            Assert.Contains("わざと失敗", failed[0].ErrorMessage);

            // 失敗した分だけ待機に戻せる
            Assert.Equal(1, cluster.RetryFailedShards(result.JobId));
        }
        finally
        {
            cluster.Control.Execute("DELETE FROM dbo.t_job WHERE JobId = @Id;", ("@Id", result.JobId));
        }
    }

    [SkippableFact]
    public void 中止したジョブの未処理シャードは対象なしになる()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (_, cluster) = Control();

        var keys = Enumerable.Range(1, 4).Select(i => ($"K{i}", $"対象{i}")).ToList();
        var jobId = cluster.CreateJob("TEST_CANCEL", "中止の検証", null, keys);

        try
        {
            // 1 件だけ処理してから中止する
            var shard = cluster.TryPickShard(jobId)!;
            cluster.CompleteShard(shard.ShardId, 1, 1);

            cluster.CancelJob(jobId);

            var job = cluster.GetJob(jobId)!;
            Assert.Equal(Codes.JobCanceled, job.Status);
            Assert.Equal(3, job.Shards.Count(s => s.Status == Codes.ShardSkipped));
            Assert.Null(cluster.TryPickShard(jobId));
        }
        finally
        {
            cluster.Control.Execute("DELETE FROM dbo.t_job WHERE JobId = @Id;", ("@Id", jobId));
        }
    }

    [SkippableFact]
    public void ノードは生存通知が途絶えると停止扱いになる()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");

        // 他のテストが使うノード行と混ざらないよう、このテスト専用の名前を使う
        var nodeId = $"TEST-NODE-{Guid.NewGuid():N}"[..40];
        var cluster = new ClusterService(Settings.Value!, nodeId);

        try
        {
            cluster.RegisterNode();
            Assert.Equal(Codes.NodeOnline,
                cluster.ListNodes().First(n => n.NodeId == nodeId).Status);

            // すべてのノードを停止扱いにする。
            // DATETIME2(0) は秒に丸められるため、登録直後の経過秒は -1 にも 0 にもなる。
            // 境界で揺れないよう、十分に小さい値を渡す。
            cluster.MarkStaleNodesOffline(timeoutSeconds: -10);
            Assert.Equal(Codes.NodeOffline,
                cluster.ListNodes().First(n => n.NodeId == nodeId).Status);

            // 通知を出すと元に戻る
            cluster.Heartbeat();
            Assert.Equal(Codes.NodeOnline,
                cluster.ListNodes().First(n => n.NodeId == nodeId).Status);
        }
        finally
        {
            cluster.Control.Execute("DELETE FROM dbo.t_cluster_node WHERE NodeId = @Id;", ("@Id", nodeId));
        }
    }

    [SkippableFact]
    public void 処理する対象が無いジョブは作れない()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");
        var (_, cluster) = Control();

        Assert.Throws<BusinessException>(
            () => cluster.CreateJob("TEST_EMPTY", "空のジョブ", null, Array.Empty<(string, string)>()));
    }
}

/*====================================================================
 * データベースに依存しない計算の検証
 *==================================================================*/

public class GroupModelTests
{
    [Fact]
    public void 非支配株主の割合は持株比率の残り()
    {
        var parent = new Company { IsParent = true, OwnershipRatio = 100m };
        var full = new Company { OwnershipRatio = 100m };
        var partial = new Company { OwnershipRatio = 60m };

        Assert.Equal(0m, parent.MinorityRatio);
        Assert.Equal(0m, full.MinorityRatio);
        Assert.Equal(40m, partial.MinorityRatio);
    }

    [Fact]
    public void 連結対象外の会社は合算しない()
    {
        Assert.True(new Company { ConsolidationScope = Codes.ConsolFull }.IsConsolidated);
        Assert.True(new Company { ConsolidationScope = Codes.ConsolEquity }.IsConsolidated);
        Assert.False(new Company { ConsolidationScope = Codes.ConsolNone }.IsConsolidated);
        Assert.False(new Company { ConsolidationScope = Codes.ConsolFull, IsActive = false }.IsConsolidated);
    }

    [Fact]
    public void 正常残高に応じて残高の符号が決まる()
    {
        var asset = new ConsolAccount { NormalBalance = 'D' };
        var liability = new ConsolAccount { NormalBalance = 'C' };

        Assert.Equal(300m, asset.SignedBalance(500m, 200m));
        Assert.Equal(-300m, liability.SignedBalance(500m, 200m));
    }

    [Fact]
    public void 控除科目は財務諸表でマイナスになる()
    {
        // 減価償却累計額 : 資産だが貸方が正常残高
        var contra = new ConsolWorksheetRow
        {
            AccountType = "ASSET",
            NormalBalance = 'C',
            Simple = 3_400_000m,
        };

        Assert.True(contra.IsContraAccount);
        Assert.Equal(-3_400_000m, contra.SimpleStatementAmount);
        Assert.Equal(-3_400_000m, contra.StatementAmount);

        // ふつうの資産はそのまま
        var normal = new ConsolWorksheetRow
        {
            AccountType = "ASSET",
            NormalBalance = 'D',
            Simple = 1_000_000m,
        };
        Assert.False(normal.IsContraAccount);
        Assert.Equal(1_000_000m, normal.SimpleStatementAmount);
    }

    [Fact]
    public void 消去の純額は正常残高の側を正とする()
    {
        var debitNormal = new ConsolWorksheetRow
        {
            NormalBalance = 'D', Simple = 1000m, ElimDebit = 300m, ElimCredit = 100m,
        };
        Assert.Equal(200m, debitNormal.ElimNet);
        Assert.Equal(1200m, debitNormal.Consolidated);

        var creditNormal = new ConsolWorksheetRow
        {
            NormalBalance = 'C', Simple = 1000m, ElimDebit = 300m, ElimCredit = 100m,
        };
        Assert.Equal(-200m, creditNormal.ElimNet);
        Assert.Equal(800m, creditNormal.Consolidated);
    }

    [Fact]
    public void 消去仕訳は貸借が一致するまで保存できない形で判定される()
    {
        var e = new ConsolElimination();
        e.Lines.Add(new ConsolElimLine { DrCr = 'D', Amount = 100m });
        e.Lines.Add(new ConsolElimLine { DrCr = 'C', Amount = 80m });
        e.Recalculate();

        Assert.False(e.IsBalanced);

        e.Lines.Add(new ConsolElimLine { DrCr = 'C', Amount = 20m });
        e.Recalculate();
        Assert.True(e.IsBalanced);
    }

    [Fact]
    public void 連結損益の段階利益が積み上がる()
    {
        var s = new ConsolProfitSummary
        {
            Sales = 1000m,
            CostOfSales = 600m,
            Sga = 200m,
            NonOperatingIncome = 30m,
            NonOperatingExpense = 10m,
            ExtraordinaryIncome = 5m,
            ExtraordinaryExpense = 15m,
            IncomeTax = 60m,
            MinorityProfit = 20m,
        };

        Assert.Equal(400m, s.GrossProfit);
        Assert.Equal(200m, s.OperatingProfit);
        Assert.Equal(220m, s.OrdinaryProfit);
        Assert.Equal(210m, s.PretaxProfit);
        Assert.Equal(150m, s.NetProfit);
        Assert.Equal(130m, s.ParentNetProfit);
        Assert.Equal(40m, s.GrossMarginRate);
    }

    [Fact]
    public void グループ通算は黒字の合計を超えて欠損を使わない()
    {
        var result = new GroupTaxResult
        {
            FiscalYear = 2026,
            TaxRate = 23.2m,
            Rows =
            {
                new GroupTaxRow { CompanyCode = "A", TaxableIncome = 1000m, AdjustedIncome = 0m },
                new GroupTaxRow { CompanyCode = "B", TaxableIncome = -3000m },
            },
        };

        Assert.Equal(1000m, result.TotalProfitIncome);
        Assert.Equal(3000m, result.TotalLossIncome);
        Assert.Equal(232m, result.TaxWithoutGrouping);
    }

    [Fact]
    public void ジョブの進み具合は完了と失敗の合計で決まる()
    {
        var job = new Job { TotalShards = 10, DoneShards = 6, FailedShards = 2 };
        Assert.Equal(80m, job.ProgressRate);

        Assert.False(new Job { Status = Codes.JobRunning }.IsFinished);
        Assert.True(new Job { Status = Codes.JobDone }.IsFinished);
        Assert.True(new Job { Status = Codes.JobFailed }.IsFinished);
        Assert.True(new Job { Status = Codes.JobCanceled }.IsFinished);
    }

    [Fact]
    public void シャードが0件のジョブは進捗0で割り算しない()
    {
        var job = new Job { TotalShards = 0, DoneShards = 0 };
        Assert.Equal(0m, job.ProgressRate);
    }
}
