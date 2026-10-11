using System.Text;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// デモデータの切替。
///
///   ・データ無し      伝票データを全部消す。本番として使い始める前の状態にする
///   ・建設業 29 業種  選んだ業種の工事・実行予算・原価・出来高のデモを作る
///
/// マスタ (科目・部門・取引先・商品・利用者) は消さない。
/// 消すと、次にデモを入れることも本番を始めることもできなくなる。
///
/// 消す順番は SQL Server が持っている外部キーの向きから自分で決める。
/// 表を足すたびに順番を書き足すやり方だと、書き忘れたときに
/// 「参照されているので削除できません」で止まる。
/// </summary>
public sealed class DemoDataService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    /// <summary>
    /// 消さずに残す表。
    ///   t_number_sequence  採番。消すのではなく 0 に戻す
    ///   t_demo_history     この切替そのものの記録
    ///   t_audit_log        監査ログ。誰が何をしたかの記録は業務データではない
    ///   t_db_snapshot*     データベース使用状況の記録。デモとは関係がない
    /// </summary>
    public static readonly string[] KeepTables =
    {
        "t_number_sequence", "t_demo_history", "t_audit_log",
        "t_db_snapshot", "t_db_snapshot_table",
    };

    public DemoDataService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 状態
     *==============================================================*/

    private string Config(string key, string fallback) =>
        _db.QueryFirst("SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @Key;",
            r => r.IsDBNull(0) ? "" : r.GetString(0), ("@Key", key)) is { Length: > 0 } v ? v : fallback;

    private void SetConfig(SqlConnection con, SqlTransaction tx, string key, string value) =>
        Database.Execute(con, tx, @"
MERGE dbo.m_system_config WITH (HOLDLOCK) AS t
USING (SELECT @Key AS ConfigKey) AS s ON t.ConfigKey = s.ConfigKey
WHEN MATCHED THEN UPDATE SET ConfigValue = @Value, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (ConfigKey, ConfigValue, Description)
    VALUES (@Key, @Value, N'デモデータの切替が設定する値');",
            ("@Key", key), ("@Value", value));

    /// <summary>
    /// 名前は <c>m_</c> で始まるが、中身は業務データなので消す表。
    ///
    /// 工事 (m_project) はマスタのような名前をしているが、
    /// 「この会社が請けた 1 本の工事」であって、科目や部門のような設定ではない。
    /// 残すと、デモの工事名が本番の工事一覧に並ぶ。
    /// </summary>
    public static readonly string[] ExtraTransactionTables = { "m_project", "m_project_jv" };

    /// <summary>消す対象になる表 (伝票データ)。カタログから拾って、残す表を除く。</summary>
    public static IReadOnlyList<string> TransactionTables =>
        TableCatalog.Tables
            .Select(t => t.Table)
            .Where(t => t.StartsWith("t_", StringComparison.OrdinalIgnoreCase)
                        || ExtraTransactionTables.Contains(t, StringComparer.OrdinalIgnoreCase))
            .Where(t => !KeepTables.Contains(t, StringComparer.OrdinalIgnoreCase))
            .ToList();

    /// <summary>いまの状態。件数は 0 の表も含めて返す (何が空なのかが分かるように)。</summary>
    public DemoState GetState()
    {
        var mode = Config(Codes.CfgDemoMode, Codes.DemoStandard);
        var type = Config(Codes.CfgDemoConstType, "");

        var state = new DemoState
        {
            Mode = mode,
            ConstTypeCode = string.IsNullOrWhiteSpace(type) ? null : type,
            Counts = CountRows(),
        };

        if (state.ConstTypeCode is not null)
        {
            state.ConstTypeName = _db.QueryFirst(
                "SELECT ConstTypeName FROM dbo.m_construction_type WHERE ConstTypeCode = @Code;",
                r => r.GetString(0), ("@Code", state.ConstTypeCode));
        }

        state.TransactionRows = state.Counts.Sum(c => c.RowCount);

        var last = _db.QueryFirst(@"
SELECT TOP 1 h.AppliedAt, u.UserName
FROM dbo.t_demo_history h
LEFT JOIN dbo.m_user u ON u.UserId = h.AppliedByUserId
ORDER BY h.AppliedAt DESC, h.HistoryId DESC;",
            r => (At: Database.GetDate(r, "AppliedAt"), By: Database.GetStringOrNull(r, "UserName")));

        if (last.At != default)
        {
            state.LastAppliedAt = last.At;
            state.LastAppliedBy = last.By;
        }

        return state;
    }

    /// <summary>表ごとの件数。画面には機能名で出す。</summary>
    public List<DemoTableCount> CountRows()
    {
        var existing = new HashSet<string>(
            _db.Query("SELECT name FROM sys.tables;", r => r.GetString(0)),
            StringComparer.OrdinalIgnoreCase);

        var targets = TransactionTables.Where(existing.Contains).ToList();
        if (targets.Count == 0) return new List<DemoTableCount>();

        /* 1 表ずつ COUNT(*) を投げると 130 回の往復になる。
           UNION ALL で 1 回にまとめる */
        var sql = new StringBuilder("SET NOCOUNT ON;\n");
        sql.Append(string.Join("\nUNION ALL\n",
            targets.Select(t => $"SELECT N'{t}' AS TableName, COUNT_BIG(*) AS Cnt FROM dbo.[{t}]")));
        sql.Append(';');

        return _db.Query(sql.ToString(), r => new DemoTableCount
        {
            TableName = r.GetString(0),
            RowCount = (int)Math.Min(r.GetInt64(1), int.MaxValue),
            FeatureName = FeatureNameFor(r.GetString(0)),
        }).OrderByDescending(c => c.RowCount).ThenBy(c => c.TableName).ToList();
    }

    private readonly Dictionary<string, string> _featureNames = new(StringComparer.OrdinalIgnoreCase);

    private string FeatureNameFor(string table)
    {
        var info = TableCatalog.Find(table);
        if (info is null) return table;

        var common = TableCatalog.CommonGroups
            .FirstOrDefault(g => string.Equals(g.Key, info.FeatureKey, StringComparison.OrdinalIgnoreCase));
        if (common is not null) return common.Name;

        if (_featureNames.Count == 0)
        {
            foreach (var (key, name) in _db.Query(
                "SELECT FeatureKey, FeatureName FROM dbo.m_feature;",
                r => (r.GetString(0), r.GetString(1))))
            {
                _featureNames[key] = name;
            }
        }

        return _featureNames.TryGetValue(info.FeatureKey, out var v) ? v : info.FeatureKey;
    }

    public List<DemoHistory> ListHistory(int max = 100) => _db.Query(@"
SELECT TOP (@Max) h.HistoryId, h.AppliedAt, h.Action, h.Mode, h.ConstTypeCode, h.ConstTypeName,
       h.DeletedRows, h.InsertedRows, h.Detail, h.Note, u.UserName AS AppliedByName
FROM dbo.t_demo_history h
LEFT JOIN dbo.m_user u ON u.UserId = h.AppliedByUserId
ORDER BY h.AppliedAt DESC, h.HistoryId DESC;",
        r => new DemoHistory
        {
            HistoryId = Database.GetInt(r, "HistoryId"),
            AppliedAt = Database.GetDate(r, "AppliedAt"),
            Action = Database.GetString(r, "Action"),
            Mode = Database.GetString(r, "Mode"),
            ConstTypeCode = Database.GetStringOrNull(r, "ConstTypeCode"),
            ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
            DeletedRows = Database.GetInt(r, "DeletedRows"),
            InsertedRows = Database.GetInt(r, "InsertedRows"),
            Detail = Database.GetStringOrNull(r, "Detail"),
            Note = Database.GetStringOrNull(r, "Note"),
            AppliedByName = Database.GetStringOrNull(r, "AppliedByName"),
        }, ("@Max", max));

    /*================================================================
     * 消す順番
     *==============================================================*/

    /// <summary>
    /// 外部キーの向きから、消してよい順に並べ替える。
    /// 参照している側 (子) を先に、参照されている側 (親) を後にする。
    ///
    /// 環 (お互いに参照し合う組) があると並べきれない。
    /// そのときは残りをそのまま後ろに付けて、呼ぶ側で
    /// 「制約を外して消す」に切り替えられるようにしてある。
    /// </summary>
    public static List<string> OrderForDelete(
        IReadOnlyCollection<string> tables,
        IEnumerable<(string Child, string Parent)> foreignKeys)
    {
        var set = new HashSet<string>(tables, StringComparer.OrdinalIgnoreCase);

        // 子 → 親。対象外の表への参照は無視する (消さないので邪魔にならない)
        var parents = tables.ToDictionary(
            t => t, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        foreach (var (child, parent) in foreignKeys)
        {
            if (!set.Contains(child) || !set.Contains(parent)) continue;
            if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) continue;  // 自己参照
            parents[child].Add(parent);
        }

        var ordered = new List<string>();
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 親がまだ消えていない表を先に消す ＝ 誰からも参照されていない表から消す
        var children = tables.ToDictionary(
            t => t, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        foreach (var (child, list) in parents)
            foreach (var parent in list)
                children[parent].Add(child);

        var remaining = new List<string>(tables.OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
        while (remaining.Count > 0)
        {
            // 子が全部消えた表を消す
            var ready = remaining.Where(t => children[t].All(done.Contains)).ToList();
            if (ready.Count == 0)
            {
                ordered.AddRange(remaining);   // 環。並べきれないぶんは末尾へ
                break;
            }

            foreach (var t in ready)
            {
                ordered.Add(t);
                done.Add(t);
                remaining.Remove(t);
            }
        }

        return ordered;
    }

    /// <summary>
    /// 外部キー 1 本の詳しい情報 (名前・参照している列・その列が NULL を許すか)。
    /// 環 (お互いに参照し合う組) を、参照の列を NULL にしてほどくために使う。
    /// </summary>
    public sealed record ForeignKeyDetail(string Name, string Child, string Parent,
                                          IReadOnlyList<string> Columns, bool Nullable);

    /// <summary>消す順番と、その前に NULL にする参照 (環をほどくもの)。</summary>
    public sealed record DeletePlan(List<string> Order, List<ForeignKeyDetail> NullFirst);

    private List<ForeignKeyDetail> ForeignKeyDetails()
    {
        var cols = _db.Query(@"
SELECT f.name AS FkName,
       OBJECT_NAME(f.parent_object_id) AS ChildTable,
       OBJECT_NAME(f.referenced_object_id) AS ParentTable,
       c.name AS ColumnName, c.is_nullable AS IsNullable
FROM sys.foreign_keys f
JOIN sys.foreign_key_columns fc ON fc.constraint_object_id = f.object_id
JOIN sys.columns c ON c.object_id = fc.parent_object_id AND c.column_id = fc.parent_column_id
ORDER BY f.name, fc.constraint_column_id;",
            r => (Name: r.GetString(0), Child: r.GetString(1), Parent: r.GetString(2),
                  Column: r.GetString(3), Nullable: r.GetBoolean(4)));

        return cols.GroupBy(c => c.Name)
            .Select(g => new ForeignKeyDetail(g.Key, g.First().Child, g.First().Parent,
                g.Select(c => c.Column).ToList(), g.All(c => c.Nullable)))
            .ToList();
    }

    /// <summary>
    /// 消す順番を決める。
    ///
    /// C# 版の不具合を修正: 以前は環 (m_project.EstimateId → t_estimate と t_estimate.ProjectId → m_project など)
    /// があると残りを名前順に並べるだけだったため、「参照されているので削除できません」(FK_es_project) で止まっていた。
    /// 環の中の外部キーのうち、列が NULL を許すものを先に NULL にしてからなら、その外部キーは順番から外せる。
    /// 環がほどけるまで繰り返す。
    /// </summary>
    public static DeletePlan PlanForDelete(IReadOnlyCollection<string> tables, IEnumerable<ForeignKeyDetail> foreignKeys)
    {
        var remainingFks = foreignKeys.ToList();
        var nullFirst = new List<ForeignKeyDetail>();
        while (true)
        {
            var plain = remainingFks.Select(f => (f.Child, f.Parent)).ToList();
            var order = OrderForDelete(tables, plain);
            var stuck = StuckTables(tables, plain);
            if (stuck.Count == 0) return new DeletePlan(order, nullFirst);

            var breakable = remainingFks
                .Where(f => f.Nullable && stuck.Contains(f.Child) && stuck.Contains(f.Parent)
                            && !string.Equals(f.Child, f.Parent, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (breakable.Count == 0) return new DeletePlan(order, nullFirst);   // ほどけない。消すときに止まる

            nullFirst.AddRange(breakable);
            remainingFks.RemoveAll(breakable.Contains);
        }
    }

    /// <summary>OrderForDelete で並べきれずに末尾へ回る表 (環に入っている表と、その親)。</summary>
    internal static HashSet<string> StuckTables(IReadOnlyCollection<string> tables,
                                                IEnumerable<(string Child, string Parent)> foreignKeys)
    {
        var set = new HashSet<string>(tables, StringComparer.OrdinalIgnoreCase);
        var children = tables.ToDictionary(t => t, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                                           StringComparer.OrdinalIgnoreCase);
        foreach (var (child, parent) in foreignKeys)
        {
            if (!set.Contains(child) || !set.Contains(parent)) continue;
            if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) continue;
            children[parent].Add(child);
        }

        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = new List<string>(tables);
        while (true)
        {
            var ready = remaining.Where(t => children[t].All(done.Contains)).ToList();
            if (ready.Count == 0) break;
            foreach (var t in ready) { done.Add(t); remaining.Remove(t); }
        }
        return new HashSet<string>(remaining, StringComparer.OrdinalIgnoreCase);
    }

    /*================================================================
     * 消す
     *==============================================================*/

    /// <summary>
    /// 伝票データを全部消す (デモデータ無しの状態にする)。
    ///
    /// 押し間違いで消えると取り返しがつかないので、
    /// 設定 DEMO_CLEAR_KEYWORD と同じ語を入力させる。
    /// </summary>
    public DemoSwitchResult Clear(User actor, string confirmation, string? note = null,
                                  bool clearAuditLog = false)
    {
        RequireAdmin(actor);

        var keyword = Config(Codes.CfgDemoClearKeyword, "削除");
        if (!string.Equals(confirmation?.Trim(), keyword, StringComparison.Ordinal))
            throw new BusinessException($"確認のため「{keyword}」と入力してください。");

        var result = ClearInternal(actor, clearAuditLog);

        RecordHistory(actor, Codes.DemoActionClear, Codes.DemoNone, null, null,
            result.DeletedRows, 0, result.Deleted, note);

        _db.InTransaction((con, tx) =>
        {
            SetConfig(con, tx, Codes.CfgDemoMode, Codes.DemoNone);
            SetConfig(con, tx, Codes.CfgDemoConstType, "");
        });

        result.Mode = Codes.DemoNone;
        return result;
    }

    private DemoSwitchResult ClearInternal(User actor, bool clearAuditLog)
    {
        var existing = new HashSet<string>(
            _db.Query("SELECT name FROM sys.tables;", r => r.GetString(0)),
            StringComparer.OrdinalIgnoreCase);

        var targets = TransactionTables.Where(existing.Contains).ToList();
        var plan = PlanForDelete(targets, ForeignKeyDetails());
        var order = plan.Order;

        var before = CountRows().ToDictionary(c => c.TableName, c => c.RowCount, StringComparer.OrdinalIgnoreCase);
        var result = new DemoSwitchResult();

        _db.InTransaction((con, tx) =>
        {
            /* 環をほどく: 参照の列を先に NULL にする (どうせ両方とも消す行) */
            foreach (var fk in plan.NullFirst)
            {
                var set = string.Join(", ", fk.Columns.Select(c => $"[{c}] = NULL"));
                var where = string.Join(" OR ", fk.Columns.Select(c => $"[{c}] IS NOT NULL"));
                Database.Execute(con, tx, $"UPDATE dbo.[{fk.Child}] SET {set} WHERE {where};");
            }

            foreach (var table in order)
            {
                var deleted = Database.Execute(con, tx, $"DELETE FROM dbo.[{table}];");
                if (deleted <= 0) continue;

                result.Deleted.Add(new DemoTableCount
                {
                    TableName = table,
                    RowCount = deleted,
                    FeatureName = FeatureNameFor(table),
                });
                result.DeletedRows += deleted;
            }

            if (clearAuditLog)
            {
                var deleted = Database.Execute(con, tx, "DELETE FROM dbo.t_audit_log;");
                if (deleted > 0)
                {
                    result.Deleted.Add(new DemoTableCount
                    {
                        TableName = "t_audit_log", RowCount = deleted, FeatureName = "監査ログ",
                    });
                    result.DeletedRows += deleted;
                }
            }

            /* 採番は消さずに 0 へ戻す。
               消すだけだと、次に採る番号が前の続きになってしまう表もある */
            Database.Execute(con, tx, "UPDATE dbo.t_number_sequence SET LastNumber = 0;");
        });

        if (!clearAuditLog)
            result.Warnings.Add("監査ログとデータベース使用状況の記録は残しています。");

        var stillThere = CountRows().Where(c => c.RowCount > 0).ToList();
        foreach (var c in stillThere)
            result.Warnings.Add($"{c.FeatureName} ({c.TableName}) に {c.RowCount:N0} 行が残りました。");

        _audit.Log(actor, "DEMO_CLEARED", "DEMO", null,
            $"伝票データ {result.DeletedRows:N0} 行を削除 (対象 {order.Count} 表)");

        // before は使っていないが、消えた件数の妥当性を見るために残す
        _ = before;
        return result;
    }

    /*================================================================
     * 建設業 29 業種のデモ
     *==============================================================*/

    /// <summary>選べる業種の一覧 (m_construction_type と、用意してあるデモの内容)。</summary>
    public List<(ConstructionDemoPreset Preset, bool HasMaster)> ListConstructionTypes()
    {
        var master = new HashSet<string>(
            _db.Query("SELECT ConstTypeCode FROM dbo.m_construction_type;", r => r.GetString(0)),
            StringComparer.OrdinalIgnoreCase);

        return ConstructionDemoPresets.All
            .Select(p => (p, master.Contains(p.ConstTypeCode)))
            .ToList();
    }

    /// <summary>
    /// 選んだ業種のデモデータを入れる。
    /// 先に伝票データを全部消してから作るので、前の業種のデモは残らない。
    /// </summary>
    public DemoSwitchResult ApplyConstruction(User actor, string constTypeCode, string? note = null)
    {
        RequireAdmin(actor);

        var preset = ConstructionDemoPresets.Find(constTypeCode)
            ?? throw new BusinessException($"業種コード '{constTypeCode}' のデモは用意されていません。");

        var typeName = _db.QueryFirst(
            "SELECT ConstTypeName FROM dbo.m_construction_type WHERE ConstTypeCode = @Code;",
            r => r.GetString(0), ("@Code", constTypeCode))
            ?? throw new BusinessException($"業種コード '{constTypeCode}' が m_construction_type にありません。");

        var result = ClearInternal(actor, clearAuditLog: false);
        result.Mode = Codes.DemoConstruction;
        result.ConstTypeName = typeName;

        var created = BuildConstructionDemo(actor, preset, typeName, result);

        RecordHistory(actor, Codes.DemoActionApply, Codes.DemoConstruction,
            constTypeCode, typeName, result.DeletedRows, created, result.Deleted, note);

        _db.InTransaction((con, tx) =>
        {
            SetConfig(con, tx, Codes.CfgDemoMode, Codes.DemoConstruction);
            SetConfig(con, tx, Codes.CfgDemoConstType, constTypeCode);

            /* 選んだ業種を「許可を受けている業種」にする。
               経営事項審査の画面が許可業種を見るので、揃えておかないと
               デモの工事と審査の対象業種が食い違う */
            Database.Execute(con, tx,
                "UPDATE dbo.m_construction_type SET IsLicensed = 1 WHERE ConstTypeCode = @Code;",
                ("@Code", constTypeCode));
        });

        result.InsertedRows = created;
        return result;
    }

    /// <summary>実際に工事・実行予算・原価・出来高を作る。作った件数を返す。</summary>
    private int BuildConstructionDemo(User actor, ConstructionDemoPreset preset,
                                      string typeName, DemoSwitchResult result)
    {
        var master = new MasterService(_db, _audit);
        var project = new ProjectService(_db, _audit, master);
        var budget = new ProjectBudgetService(_db, _audit, master);
        var journal = new JournalService(_db, _audit);

        var deptCode = FirstCode("SELECT TOP 1 DeptCode FROM dbo.m_department WHERE IsActive = 1 ORDER BY DisplayOrder, DeptCode;")
            ?? throw new BusinessException("部門が 1 つも登録されていません。02_master_seed.sql を先に実行してください。");

        /* C# 版の不具合を修正: m_partner.IsCustomer / IsSupplier を読んでいたが、その列はスキーマ
           (db/01_schema.sql) に無く「列名 'IsCustomer' が無効です」で止まっていた。
           得意先・仕入先の区別は持っていないので、グループ会社ではない有効な取引先から選ぶ */
        var customer = FirstCode(@"
SELECT TOP 1 PartnerCode FROM dbo.m_partner
WHERE IsActive = 1 AND GroupCompanyCode IS NULL ORDER BY PartnerCode;")
            ?? FirstCode("SELECT TOP 1 PartnerCode FROM dbo.m_partner WHERE IsActive = 1 ORDER BY PartnerCode;")
            ?? throw new BusinessException("取引先が 1 つも登録されていません。");

        var supplier = _db.QueryFirst(@"
SELECT TOP 1 PartnerCode FROM dbo.m_partner
WHERE IsActive = 1 AND GroupCompanyCode IS NULL AND PartnerCode <> @Customer
ORDER BY PartnerCode DESC;", r => r.GetString(0), ("@Customer", customer)) ?? customer;

        var managerId = Convert.ToInt32(_db.Scalar(@"
SELECT TOP 1 UserId FROM dbo.m_user WHERE IsActive = 1 ORDER BY
    CASE RoleCode WHEN N'MANAGER' THEN 0 WHEN N'ADMIN' THEN 1 ELSE 2 END, UserId;"));

        // 基準日は「いまの月の 3 か月前の 1 日」。
        // 未来日で作ると、会計期間がまだ開いていない月に仕訳が入って締めで落ちる
        var baseDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);

        var created = 0;
        var index = 0;

        foreach (var p in preset.Projects)
        {
            index++;
            var code = $"{preset.ConstTypeCode}-{baseDate:yyyyMM}-{index:00}";
            var start = baseDate.AddMonths(index - 1);
            var end = start.AddMonths(4).AddDays(-1);

            var entity = new Project
            {
                ProjectCode = code,
                ProjectName = p.Name,
                PartnerCode = customer,
                DeptCode = deptCode,
                ManagerUserId = managerId,
                ContractAmount = p.Contract,
                ContractDate = start.AddDays(-14),
                StartDate = start,
                EndDate = end,
                // 1 件目だけ工事進行基準。出来高の計上まで見せる
                RecognitionMethod = index == 1 ? Codes.RecogPercentage : Codes.RecogCompleted,
                Status = Codes.PjPlanned,
                // t_project は業種を列で持っていないので、備考に残して後から追えるようにする
                Remarks = $"{preset.ConstTypeCode} {typeName} のデモ",
            };

            int projectId;
            try
            {
                projectId = project.Save(actor, entity, isNew: true);
            }
            catch (BusinessException ex)
            {
                result.Warnings.Add($"{code} を作れませんでした : {ex.Message}");
                continue;
            }

            project.ChangeStatus(actor, projectId, Codes.PjOrdered, $"{typeName} のデモ");
            result.Created.Add($"工事 {code} {p.Name} ({p.Contract:N0} 円)");
            created++;

            /*--- 実行予算 ---*/
            var b = budget.CreateNextVersion(projectId);
            b.Lines.Clear();
            foreach (var (category, item, qty, unit, price) in p.Budget)
            {
                b.Lines.Add(new ProjectBudgetLine
                {
                    CostCategory = category,
                    ItemName = item,
                    Quantity = qty,
                    UnitName = unit,
                    UnitPrice = price,
                });
            }

            try
            {
                var budgetId = budget.SaveBudget(actor, b);
                budget.FixBudget(actor, budgetId);
                created += b.Lines.Count;
            }
            catch (BusinessException ex)
            {
                result.Warnings.Add($"{code} の実行予算を作れませんでした : {ex.Message}");
            }

            /*--- 原価の発生 (借 未成工事支出金 / 貸 買掛金) ---*/
            // 1 件目は予算の 4 割、2 件目は 2 割、3 件目は計上しない。
            // 進み方の違う工事を並べないと、原価管理の画面が単調になる
            var costRate = index switch { 1 => 0.40m, 2 => 0.20m, _ => 0m };
            if (costRate > 0)
            {
                var amount = decimal.Round(p.BudgetTotal * costRate, 0, MidpointRounding.AwayFromZero);
                try
                {
                    PostCost(journal, actor, projectId, deptCode, supplier,
                             start.AddMonths(1), amount, $"{p.Name} の原価");
                    created++;
                }
                catch (BusinessException ex)
                {
                    result.Warnings.Add($"{code} の原価を計上できませんでした : {ex.Message}");
                }
            }

            /*--- 出来高 (工事進行基準の 1 件目だけ) ---*/
            if (index == 1)
            {
                try
                {
                    var period = start.AddMonths(1);
                    var g = budget.CreateProgress(projectId, period.ToString("yyyyMM"));
                    g.AssessmentDate = new DateTime(period.Year, period.Month,
                        DateTime.DaysInMonth(period.Year, period.Month));
                    g.ProgressRate = 35m;
                    g.AssessedAmount = decimal.Round(p.Contract * 0.35m, 0, MidpointRounding.AwayFromZero);

                    var progressId = budget.SaveProgress(actor, g);
                    budget.FixProgress(actor, progressId);
                    created++;
                    result.Created.Add($"出来高 {code} 35% ({g.AssessedAmount:N0} 円)");
                }
                catch (BusinessException ex)
                {
                    result.Warnings.Add($"{code} の出来高を作れませんでした : {ex.Message}");
                }
            }
        }

        return created;
    }

    private string? FirstCode(string sql) => _db.QueryFirst(sql, r => r.GetString(0));

    private static void PostCost(JournalService journal, User actor, int projectId,
        string deptCode, string supplier, DateTime date, decimal amount, string description)
    {
        var j = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlNormal,
            Description = description,
            Status = Codes.JnlDraft,
        };

        j.Lines.Add(new JournalLine
        {
            LineNo = 1, DrCr = Codes.Debit, AccountCode = "1310", DeptCode = deptCode,
            ProjectId = projectId, Amount = amount, Description = description,
        });
        j.Lines.Add(new JournalLine
        {
            LineNo = 2, DrCr = Codes.Credit, AccountCode = "2110", DeptCode = deptCode,
            PartnerCode = supplier, Amount = amount, Description = description,
        });
        j.Recalculate();

        var id = journal.Create(actor, j);
        journal.Post(actor, id);
    }

    /*================================================================
     * 共通
     *==============================================================*/

    private static void RequireAdmin(User actor)
    {
        if (actor.RoleCode is not Codes.RoleAdmin)
            throw new BusinessException("デモデータの切替はシステム管理者だけが行えます。");
    }

    private void RecordHistory(User actor, string action, string mode,
        string? constTypeCode, string? constTypeName,
        int deleted, int inserted, IEnumerable<DemoTableCount> detail, string? note)
    {
        var text = string.Join("\n", detail
            .OrderByDescending(d => d.RowCount)
            .Select(d => $"{d.TableName}\t{d.FeatureName}\t{d.RowCount}"));

        _db.Execute(@"
INSERT INTO dbo.t_demo_history
 (Action, Mode, ConstTypeCode, ConstTypeName, DeletedRows, InsertedRows, Detail, Note, AppliedByUserId)
VALUES (@Action, @Mode, @Code, @Name, @Del, @Ins, @Detail, @Note, @User);",
            ("@Action", action), ("@Mode", mode), ("@Code", constTypeCode), ("@Name", constTypeName),
            ("@Del", deleted), ("@Ins", inserted),
            ("@Detail", string.IsNullOrEmpty(text) ? null : text),
            ("@Note", note), ("@User", actor.UserId));
    }
}
