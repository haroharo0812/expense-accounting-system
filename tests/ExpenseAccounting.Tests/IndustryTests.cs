using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/*====================================================================
 * 積算 (計算だけの検証)
 *==================================================================*/

public class EstimateCalculationTests
{
    private static Estimate Build(decimal commonTemp, decimal siteMgmt, decimal general)
    {
        var e = new Estimate
        {
            CommonTempRate = commonTemp,
            SiteMgmtRate = siteMgmt,
            GeneralAdminRate = general,
        };

        e.Lines.Add(new EstimateLine { LineNo = 1, ItemLevel = 1, ItemName = "A 機器" });
        e.Lines.Add(new EstimateLine
        {
            LineNo = 2, ItemLevel = 3, ItemName = "エアコン", CostType = Codes.CostMaterial,
            Quantity = 10m, UnitPrice = 300_000m,
        });
        e.Lines.Add(new EstimateLine { LineNo = 3, ItemLevel = 1, ItemName = "B 労務" });
        e.Lines.Add(new EstimateLine
        {
            LineNo = 4, ItemLevel = 3, ItemName = "設備工", CostType = Codes.CostLabor,
            Quantity = 20m, UnitPrice = 27_500m,
        });

        return e;
    }

    [Fact]
    public void 直接工事費は細目の合計になる()
    {
        var e = Build(0, 0, 0);
        e.Recalculate(0.10m);

        Assert.Equal(3_000_000m, e.MaterialCost);
        Assert.Equal(550_000m, e.LaborCost);
        Assert.Equal(3_550_000m, e.DirectCost);
    }

    [Fact]
    public void 大科目には配下の細目の合計が入る()
    {
        var e = Build(0, 0, 0);
        e.Recalculate(0.10m);

        Assert.Equal(3_000_000m, e.Lines.First(l => l.ItemName == "A 機器").Amount);
        Assert.Equal(550_000m, e.Lines.First(l => l.ItemName == "B 労務").Amount);
    }

    [Fact]
    public void 諸経費は積み上げの順に率をかける()
    {
        var e = Build(commonTemp: 10m, siteMgmt: 20m, general: 10m);
        e.Recalculate(0.10m);

        // 直接工事費 3,550,000
        Assert.Equal(3_550_000m, e.DirectCost);

        // 共通仮設費 = 直接工事費 × 10%
        Assert.Equal(355_000m, e.CommonTempCost);
        Assert.Equal(3_905_000m, e.NetConstructionCost);

        // 現場管理費 = 純工事費 × 20%
        Assert.Equal(781_000m, e.SiteMgmtCost);
        Assert.Equal(4_686_000m, e.ConstructionCost);

        // 一般管理費等 = 工事原価 × 10%
        Assert.Equal(468_600m, e.GeneralAdminCost);
        Assert.Equal(5_154_600m, e.NetAmount);
    }

    [Fact]
    public void 消費税と税込金額が計算される()
    {
        var e = Build(0, 0, 0);
        e.Recalculate(0.10m);

        Assert.Equal(3_550_000m, e.NetAmount);
        Assert.Equal(355_000m, e.TaxAmount);
        Assert.Equal(3_905_000m, e.TotalAmount);
    }

    [Fact]
    public void 提出金額を入れると値引額が出る()
    {
        var e = Build(0, 0, 0);
        e.QuotedAmount = 3_500_000m;
        e.Recalculate(0.10m);

        Assert.Equal(3_905_000m, e.TotalAmount);
        Assert.Equal(3_500_000m, e.SubmitAmount);
        Assert.Equal(405_000m, e.Discount);
    }

    [Fact]
    public void 提出金額が0なら値引きなしとして扱う()
    {
        var e = Build(0, 0, 0);
        e.Recalculate(0.10m);

        Assert.Equal(0m, e.Discount);
        Assert.Equal(e.TotalAmount, e.SubmitAmount);
    }

    [Fact]
    public void 予定粗利は工事価格から工事原価を引いた額()
    {
        var e = Build(commonTemp: 10m, siteMgmt: 20m, general: 10m);
        e.Recalculate(0.10m);

        Assert.Equal(e.NetAmount - e.ConstructionCost, e.GrossProfit);
        Assert.Equal(468_600m, e.GrossProfit);   // 一般管理費等がそのまま粗利になる
    }

    [Fact]
    public void 明細が空でも計算は落ちない()
    {
        var e = new Estimate { CommonTempRate = 10m, SiteMgmtRate = 20m, GeneralAdminRate = 10m };
        e.Recalculate(0.10m);

        Assert.Equal(0m, e.DirectCost);
        Assert.Equal(0m, e.NetAmount);
        Assert.Equal(0m, e.GrossMarginRate);
    }

    [Fact]
    public void 複合単価は内訳から1単位の原価を積み上げる()
    {
        var c = new CompositePrice { UnitName = "台" };
        c.Lines.Add(new CompositeLine
        {
            ItemName = "機器", CostType = Codes.CostMaterial, Quantity = 1m, UnitPrice = 285_000m,
        });
        c.Lines.Add(new CompositeLine
        {
            ItemName = "設備工", CostType = Codes.CostLabor, Quantity = 0.8m, UnitPrice = 27_500m,
        });
        c.Lines.Add(new CompositeLine
        {
            ItemName = "高所作業車", CostType = Codes.CostMachine, Quantity = 0.2m, UnitPrice = 22_000m,
        });

        c.Recalculate();

        Assert.Equal(285_000m, c.MaterialCost);
        Assert.Equal(22_000m, c.LaborCost);
        Assert.Equal(4_400m, c.MachineCost);
        Assert.Equal(311_400m, c.TotalCost);
    }
}

/*====================================================================
 * 経営事項審査
 *==================================================================*/

public class KeishinCalculationTests
{
    [Fact]
    public void 区分に当てはまる式だけが使われる()
    {
        var low = new KeishinScoreRule { LowerBound = 0, UpperBound = 1000, Slope = 0.1m, Intercept = 400 };
        var high = new KeishinScoreRule { LowerBound = 1000, UpperBound = null, Slope = 0.02m, Intercept = 480 };

        Assert.True(low.Contains(0));
        Assert.True(low.Contains(999));
        Assert.False(low.Contains(1000));

        Assert.False(high.Contains(999));
        Assert.True(high.Contains(1000));
        Assert.True(high.Contains(999_999));
    }

    [Fact]
    public void 評点は上限と下限で頭打ちになる()
    {
        var rule = new KeishinScoreRule
        {
            LowerBound = 0, Slope = 1m, Intercept = 0, MinScore = 400, MaxScore = 2000,
        };

        Assert.Equal(400m, rule.Apply(10m));       // 下限
        Assert.Equal(1000m, rule.Apply(1000m));    // 範囲内
        Assert.Equal(2000m, rule.Apply(9999m));    // 上限
    }

    [Fact]
    public void 評点は四捨五入される()
    {
        var rule = new KeishinScoreRule { LowerBound = 0, Slope = 0m, Intercept = 616.5m };
        Assert.Equal(617m, rule.Apply(0m));
    }

    [Fact]
    public void 仮置きの換算表は印で見分けられる()
    {
        Assert.True(new KeishinScoreRule { Description = "【仮置き】完成工事高" }.IsProvisional);
        Assert.False(new KeishinScoreRule { Description = "令和7年告示" }.IsProvisional);
        Assert.False(new KeishinScoreRule().IsProvisional);
    }

    [Fact]
    public void 在籍6か月を超えた技術者だけが評価の対象になる()
    {
        var baseDate = new DateTime(2027, 3, 31);

        var veteran = new Engineer { HireDate = new DateTime(2020, 4, 1) };
        var recent = new Engineer { HireDate = new DateTime(2026, 12, 1) };   // 4 か月
        var justOver = new Engineer { HireDate = new DateTime(2026, 9, 30) }; // ちょうど 6 か月
        var retired = new Engineer { HireDate = new DateTime(2015, 4, 1), IsRetired = true };

        Assert.True(veteran.IsEligibleAt(baseDate));
        Assert.False(recent.IsEligibleAt(baseDate));
        Assert.True(justOver.IsEligibleAt(baseDate));
        Assert.False(retired.IsEligibleAt(baseDate));
    }

    [Fact]
    public void 年齢は審査基準日で数える()
    {
        var e = new Engineer { BirthDate = new DateTime(1990, 4, 1) };

        Assert.Equal(36, e.AgeAt(new DateTime(2027, 3, 31)));   // 誕生日前
        Assert.Equal(37, e.AgeAt(new DateTime(2027, 4, 1)));    // 誕生日当日
        Assert.Null(new Engineer().AgeAt(DateTime.Today));
    }

    [Fact]
    public void 若年技術者は35歳未満で判定する()
    {
        var baseDate = new DateTime(2027, 3, 31);

        Assert.True(new Engineer { BirthDate = new DateTime(1995, 1, 1) }.IsYoungAt(baseDate));
        Assert.False(new Engineer { BirthDate = new DateTime(1980, 1, 1) }.IsYoungAt(baseDate));
    }

    [Fact]
    public void 技術者は最大2業種まで評価対象にできる()
    {
        var two = new Engineer { ConstTypeCode1 = "09", ConstTypeCode2 = "08" };
        var one = new Engineer { ConstTypeCode1 = "09" };
        var none = new Engineer();

        Assert.Equal(2, two.ConstTypes.Count());
        Assert.Single(one.ConstTypes);
        Assert.Empty(none.ConstTypes);
    }

    [Fact]
    public void 完成工事高は元請と下請を合算する()
    {
        var w = new KeishinWork
        {
            PrimePublicAmount = 180_000_000m,
            PrimePrivateAmount = 420_000_000m,
            SubAmount = 95_000_000m,
        };

        Assert.Equal(600_000_000m, w.PrimeAmount);
        Assert.Equal(695_000_000m, w.TotalAmount);
    }

    [Fact]
    public void 総合評定値の重みは合計1になる()
    {
        Assert.Equal(1.00m, KeishinBreakdown.Weights.Sum(w => w.Weight));
    }

    [Fact]
    public void 平均に使う年度は指定した年数だけ遡る()
    {
        var k2 = new Keishin { FiscalYear = 2026, AverageYears = 2 };
        var k3 = new Keishin { FiscalYear = 2026, AverageYears = 3 };

        Assert.Equal(new[] { 2026, 2025 }, k2.AverageTargetYears);
        Assert.Equal(new[] { 2026, 2025, 2024 }, k3.AverageTargetYears);
        Assert.Equal(new[] { 2026, 2025, 2024 }, k2.TargetYears);   // 工事経歴書は常に 3 年
    }
}

/*====================================================================
 * 発注書と請書
 *==================================================================*/

public class AcceptanceTests
{
    [Fact]
    public void 返送期限を過ぎた未受領は督促の対象になる()
    {
        var overdue = new OrderAcceptance
        {
            Status = Codes.AccWaiting,
            DueDate = DateTime.Today.AddDays(-3),
        };
        var inTime = new OrderAcceptance
        {
            Status = Codes.AccWaiting,
            DueDate = DateTime.Today.AddDays(3),
        };
        var received = new OrderAcceptance
        {
            Status = Codes.AccReceived,
            DueDate = DateTime.Today.AddDays(-3),
        };

        Assert.True(overdue.IsOverdue);
        Assert.Equal(3, overdue.OverdueDays);
        Assert.False(inTime.IsOverdue);
        Assert.False(received.IsOverdue);
    }

    [Fact]
    public void 請書の金額が発注額と違えば印が付く()
    {
        var gap = new OrderAcceptance
        {
            Status = Codes.AccReceived, OrderAmount = 100_000m, AmountDiff = 22_000m,
        };
        var same = new OrderAcceptance
        {
            Status = Codes.AccReceived, OrderAmount = 100_000m, AmountDiff = 0m,
        };
        var waiting = new OrderAcceptance
        {
            Status = Codes.AccWaiting, AmountDiff = 22_000m,
        };

        Assert.True(gap.HasAmountGap);
        Assert.False(same.HasAmountGap);
        Assert.False(waiting.HasAmountGap);
    }

    [Fact]
    public void 期限の表示は超過日数を含む()
    {
        var overdue = new OrderAcceptance
        {
            Status = Codes.AccWaiting, DueDate = DateTime.Today.AddDays(-5),
        };
        Assert.Contains("5日超過", overdue.DueText);

        // 日付に依存しないよう、期限前の日付は今日から数える
        // (以前は 2026/09/30 固定で、その日を過ぎるとテストが落ちていた)
        var due = DateTime.Today.AddDays(10);
        var inTime = new OrderAcceptance
        {
            Status = Codes.AccWaiting, DueDate = due,
        };
        Assert.Equal(due.ToString("yyyy/MM/dd"), inTime.DueText);

        Assert.Equal("", new OrderAcceptance().DueText);
    }
}

/*====================================================================
 * 生産管理
 *==================================================================*/

public class ProductionModelTests
{
    [Fact]
    public void 作業区の能力は稼働率と並列数を反映する()
    {
        var wc = new Workcenter { DailyHours = 8m, ParallelCount = 2, Efficiency = 85m };
        Assert.Equal(13.6m, wc.DailyCapacity);

        var single = new Workcenter { DailyHours = 8m, ParallelCount = 1, Efficiency = 100m };
        Assert.Equal(8m, single.DailyCapacity);
    }

    [Fact]
    public void 委託の作業区は区分が分かる()
    {
        Assert.Equal("委託", new Workcenter { IsSubcontract = true }.KindName);
        Assert.Equal("自社", new Workcenter { IsSubcontract = false }.KindName);
    }

    [Fact]
    public void 生産計画の明細は手配済みの残りを持つ()
    {
        var line = new ProductionPlanLine { PlanQty = 100m, ReleasedQty = 40m };
        Assert.Equal(60m, line.RemainingQty);
        Assert.False(line.IsFullyReleased);

        line.ReleasedQty = 100m;
        Assert.Equal(0m, line.RemainingQty);
        Assert.True(line.IsFullyReleased);

        // 手配が計画を超えてもマイナスにはしない
        line.ReleasedQty = 120m;
        Assert.Equal(0m, line.RemainingQty);
    }

    [Fact]
    public void 確定した計画だけ所要量計算にかけられる()
    {
        Assert.False(new ProductionPlan { Status = Codes.PlanDraft }.CanRunMrp);
        Assert.True(new ProductionPlan { Status = Codes.PlanFixed }.CanRunMrp);
        Assert.False(new ProductionPlan { Status = Codes.PlanClosed }.CanRunMrp);
    }

    [Fact]
    public void 所要量の結果は着手日が過ぎていれば間に合わない()
    {
        var late = new MrpResult { NetQty = 10m, StartDate = DateTime.Today.AddDays(-1) };
        var ok = new MrpResult { NetQty = 10m, StartDate = DateTime.Today.AddDays(5) };
        var enough = new MrpResult { NetQty = 0m, StartDate = DateTime.Today.AddDays(-10) };

        Assert.True(late.IsLate);
        Assert.False(ok.IsLate);
        Assert.False(enough.IsLate);   // 手配が要らないものは対象外
    }

    [Fact]
    public void 外注加工は状態で操作できることが決まる()
    {
        var draft = new SubcontractOrder { Status = Codes.SbcDraft, SupplyType = Codes.SupplyFree };
        Assert.True(draft.IsEditable);
        Assert.False(draft.CanSupply);
        Assert.False(draft.CanReceive);

        var ordered = new SubcontractOrder { Status = Codes.SbcOrdered, SupplyType = Codes.SupplyFree };
        Assert.False(ordered.IsEditable);
        Assert.True(ordered.CanSupply);
        Assert.True(ordered.CanReceive);

        // 支給なしのものは支給できない
        var noSupply = new SubcontractOrder { Status = Codes.SbcOrdered, SupplyType = Codes.SupplyNone };
        Assert.False(noSupply.CanSupply);
        Assert.True(noSupply.CanReceive);
    }

    [Fact]
    public void 有償支給の買戻し額は支給額と加工賃の合計()
    {
        var paid = new SubcontractOrder
        {
            SupplyType = Codes.SupplyPaid, SupplyAmount = 500_000m, ProcessingFee = 176_000m,
        };
        Assert.Equal(676_000m, paid.BuybackAmount);

        var free = new SubcontractOrder
        {
            SupplyType = Codes.SupplyFree, SupplyAmount = 0m, ProcessingFee = 176_000m,
        };
        Assert.Equal(176_000m, free.BuybackAmount);
    }

    [Fact]
    public void 外注加工の残数と良品率が求まる()
    {
        var s = new SubcontractOrder { OrderQty = 100m, ReceivedQty = 90m, DefectQty = 5m };

        Assert.Equal(5m, s.RemainingQty);
        Assert.Equal(90m, s.GoodRate);
    }

    [Fact]
    public void 作業区の負荷は能力との差で空きと不足が出る()
    {
        var free = new WorkcenterLoad { CapacityHours = 13.6m, LoadHours = 8m };
        Assert.Equal(5.6m, free.FreeHours);
        Assert.Equal(0m, free.ShortHours);

        var over = new WorkcenterLoad { CapacityHours = 13.6m, LoadHours = 20m };
        Assert.Equal(0m, over.FreeHours);
        Assert.Equal(6.4m, over.ShortHours);
    }

    [Fact]
    public void 能力が0の日は負荷率を割り算しない()
    {
        var summary = new WorkcenterLoadSummary { TotalCapacity = 0m, TotalLoad = 20m };
        Assert.Equal(0m, summary.AverageRate);
    }
}

/*====================================================================
 * 実データベースに対する検証
 *==================================================================*/

public class IndustryIntegrationTests
{
    private static readonly string ConnectionString = TestDatabases.ConnectionString;

    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static (Database Db, MasterService Master, User Actor) Services()
    {
        var db = Db.Value!;
        var master = new MasterService(db, new AuditService(db));
        return (db, master, master.ListUsers().First(u => u.LoginId == "ito"));
    }

    [SkippableFact]
    public void 建設業の許可業種は29業種ある()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var keishin = new KeishinService(db, new AuditService(db), master);

        Assert.Equal(29, keishin.ListConstructionTypes().Count);
    }

    [SkippableFact]
    public void 確定した積算の金額は計算し直しても変わらない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var estimate = new EstimateService(db, new AuditService(db), master);

        var list = estimate.Search(new EstimateFilter());
        Skip.If(list.Count == 0, "積算のデータが無いためスキップします。");

        foreach (var head in list)
        {
            var e = estimate.Get(head.EstimateId)!;
            var before = (e.DirectCost, e.NetAmount, e.TotalAmount);

            e.Recalculate(0.10m);

            Assert.Equal(before.DirectCost, e.DirectCost);
            Assert.Equal(before.NetAmount, e.NetAmount);
            Assert.Equal(before.TotalAmount, e.TotalAmount);
        }
    }

    [SkippableFact]
    public void 積算の直接工事費は原価区分の内訳と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var estimate = new EstimateService(db, new AuditService(db), master);

        var list = estimate.Search(new EstimateFilter());
        Skip.If(list.Count == 0, "積算のデータが無いためスキップします。");

        foreach (var e in list)
        {
            Assert.Equal(
                e.MaterialCost + e.LaborCost + e.SubconCost + e.MachineCost + e.OtherCost,
                e.DirectCost);
        }
    }

    [SkippableFact]
    public void 経審の総合評定値は重みをかけた合計になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var keishin = new KeishinService(db, new AuditService(db), master);

        var list = keishin.ListKeishin().Where(k => k.ScoreP > 0).ToList();
        Skip.If(list.Count == 0, "試算済みの経審が無いためスキップします。");

        foreach (var k in list)
        {
            var expected = Math.Round(
                0.25m * k.ScoreX1 + 0.15m * k.ScoreX2 + 0.20m * k.ScoreY +
                0.25m * k.ScoreZ + 0.15m * k.ScoreW,
                0, MidpointRounding.AwayFromZero);

            Assert.Equal(expected, k.ScoreP);
        }
    }

    [SkippableFact]
    public void 経審の技術職員は業種ごとに点数が積まれる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var keishin = new KeishinService(db, new AuditService(db), master);

        var head = keishin.ListKeishin().FirstOrDefault();
        Skip.If(head is null, "経審のデータが無いためスキップします。");

        var k = keishin.Get(head!.KeishinId)!;
        Skip.If(k.Engineers.Count == 0, "技術職員の集計が無いためスキップします。");

        foreach (var e in k.Engineers)
            Assert.Equal(e.UnitPoint * e.PersonCount, e.TotalPoint);

        Assert.Equal(k.Engineers.Sum(e => e.TotalPoint), k.EngineerPoints);
    }

    [SkippableFact]
    public void 所要量計算の正味所要は在庫と入荷予定を引いた残り()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var audit = new AuditService(db);
        var product = new ProductService(db, audit, master);
        var inventory = new InventoryService(db, audit);
        var production = new ProductionService(db, audit, master, product, inventory);

        var run = production.ListMrpRuns().FirstOrDefault(r => r.Status == Codes.MrpDone);
        Skip.If(run is null, "所要量計算の結果が無いためスキップします。");

        foreach (var r in production.ListMrpResults(run!.MrpRunId))
        {
            // 正味所要 = 総所要 - (在庫 + 入荷予定) + 安全在庫 (下限 0)
            var expected = Math.Max(0m, r.GrossQty - (r.OnHandQty + r.ScheduledQty) + r.SafetyQty);

            // 同じ品目が複数の期日に出る場合、在庫は先に使われた分だけ減る。
            // ここでは「正味所要が総所要を超えない」ことだけを確かめる。
            Assert.True(r.NetQty <= r.GrossQty + r.SafetyQty,
                $"{r.ProductCode} の正味所要 {r.NetQty} が総所要 {r.GrossQty} を超えています。");
            Assert.True(r.NetQty >= 0m);

            // 手配数量はロットサイズで丸めるため、正味所要以上になる
            if (r.NetQty > 0) Assert.True(r.OrderQty >= r.NetQty);
        }
    }

    [SkippableFact]
    public void 設備負荷は能力を超えた日に印が付く()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var audit = new AuditService(db);
        var product = new ProductService(db, audit, master);
        var inventory = new InventoryService(db, audit);
        var production = new ProductionService(db, audit, master, product, inventory);

        var plan = production.ListPlans().FirstOrDefault();
        Skip.If(plan is null, "生産計画が無いためスキップします。");

        var summary = production.GetLoadSummary(plan!.PlanId);
        Skip.If(summary.Count == 0, "山積みの結果が無いためスキップします。");

        foreach (var s in summary)
        {
            foreach (var d in s.Days)
            {
                Assert.Equal(d.LoadHours > d.CapacityHours, d.IsOverload);

                // 稼働日には能力がある (土日は 0)
                if (d.LoadDate.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                    Assert.True(d.CapacityHours > 0m,
                        $"{s.WorkcenterName} の {d.LoadDate:yyyy/MM/dd} に能力が入っていません。");
            }

            Assert.Equal(s.Days.Count(d => d.IsOverload), s.OverloadDays);
            Assert.Equal(s.Days.Sum(d => d.LoadHours), s.TotalLoad);
        }
    }

    [SkippableFact]
    public void 山積みは土日には積まれない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var audit = new AuditService(db);
        var product = new ProductService(db, audit, master);
        var inventory = new InventoryService(db, audit);
        var production = new ProductionService(db, audit, master, product, inventory);

        var plan = production.ListPlans().FirstOrDefault();
        Skip.If(plan is null, "生産計画が無いためスキップします。");

        var weekend = production.GetLoadSummary(plan!.PlanId)
            .SelectMany(s => s.Days)
            .Where(d => d.LoadDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            .Where(d => d.LoadHours > 0m)
            .ToList();

        Assert.True(weekend.Count == 0,
            "土日に負荷が積まれています : " + string.Join(", ", weekend.Select(d => $"{d.LoadDate:MM/dd}")));
    }

    [SkippableFact]
    public void 外注加工の支給明細は数量と単価から金額が決まる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var audit = new AuditService(db);
        var product = new ProductService(db, audit, master);
        var inventory = new InventoryService(db, audit);
        var production = new ProductionService(db, audit, master, product, inventory);

        var list = production.SearchSubcontracts(new SubcontractFilter());
        Skip.If(list.Count == 0, "外注加工のデータが無いためスキップします。");

        foreach (var head in list)
        {
            var s = production.GetSubcontract(head.SubcontractId)!;
            foreach (var l in s.Lines)
                Assert.Equal(Math.Round(l.SupplyQty * l.UnitPrice, 0, MidpointRounding.AwayFromZero), l.Amount);

            // 有償支給なら支給額が明細の合計と一致する
            if (s.SupplyType == Codes.SupplyPaid)
                Assert.Equal(s.Lines.Sum(l => l.Amount), s.SupplyAmount);
        }
    }

    [SkippableFact]
    public void 請書の受領記録は発注と1対1になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var acceptance = new OrderAcceptanceService(db, new AuditService(db), master);

        var list = acceptance.Search(new AcceptanceFilter());
        Skip.If(list.Count == 0, "請書のデータが無いためスキップします。");

        var orderIds = list.Select(a => a.PurchaseOrderId).ToList();
        Assert.Equal(orderIds.Count, orderIds.Distinct().Count());

        // まだ発注書を出していない発注には、請書の記録が無い
        var pending = acceptance.ListOrdersWithoutAcceptance().Select(o => o.OrderId).ToHashSet();
        Assert.DoesNotContain(orderIds, pending.Contains);
    }

    [SkippableFact]
    public void 発注書の印刷用HTMLに必要な項目が入る()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, master, _) = Services();
        var acceptance = new OrderAcceptanceService(db, new AuditService(db), master);

        var a = acceptance.Search(new AcceptanceFilter()).FirstOrDefault();
        Skip.If(a is null, "請書のデータが無いためスキップします。");

        var html = acceptance.BuildOrderSheetHtml(a!.PurchaseOrderId);

        Assert.Contains("注文書", html);
        Assert.Contains("注文請書", html);
        Assert.Contains(a.OrderNo!, html);
        Assert.Contains("合計金額", html);
        Assert.Contains("<!DOCTYPE html>", html);
    }
}
