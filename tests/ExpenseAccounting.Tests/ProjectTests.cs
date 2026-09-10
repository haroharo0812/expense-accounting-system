using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

public class ProjectModelTests
{
    [Fact]
    public void 原価を計上できるのは受注と施工中だけ()
    {
        Assert.False(new Project { Status = Codes.PjPlanned }.AcceptsCost);
        Assert.True(new Project { Status = Codes.PjOrdered }.AcceptsCost);
        Assert.True(new Project { Status = Codes.PjActive }.AcceptsCost);
        Assert.False(new Project { Status = Codes.PjDone }.AcceptsCost);
        Assert.False(new Project { Status = Codes.PjClosed }.AcceptsCost);
    }

    [Fact]
    public void 精算済と中止の工事は編集できない()
    {
        Assert.True(new Project { Status = Codes.PjActive }.IsEditable);
        Assert.False(new Project { Status = Codes.PjClosed }.IsEditable);
        Assert.False(new Project { Status = Codes.PjCanceled }.IsEditable);
    }

    [Fact]
    public void JVの請負金額は出資比率で按分する()
    {
        var jv = new Project { ContractAmount = 66_000_000m, IsJv = true, JvShareRate = 60m };
        Assert.Equal(39_600_000m, jv.SelfContractAmount);

        var single = new Project { ContractAmount = 66_000_000m, IsJv = false, JvShareRate = 60m };
        Assert.Equal(66_000_000m, single.SelfContractAmount);   // 単独なら按分しない
    }

    [Fact]
    public void 工事進行基準かどうかを判定する()
    {
        Assert.True(new Project { RecognitionMethod = Codes.RecogPercentage }.IsPercentage);
        Assert.False(new Project { RecognitionMethod = Codes.RecogCompleted }.IsPercentage);
    }

    [Fact]
    public void 状態と収益認識の表示名を返す()
    {
        Assert.Equal("施工中", Codes.ProjectStatusName(Codes.PjActive));
        Assert.Equal("完成", Codes.ProjectStatusName(Codes.PjDone));
        Assert.Equal("工事進行基準", Codes.RecognitionName(Codes.RecogPercentage));
        Assert.Equal("材料費", Codes.CostCategoryName(Codes.CostMaterial));
        Assert.Equal("外注費", Codes.CostCategoryName(Codes.CostSubcon));
    }
}

public class ProjectBudgetModelTests
{
    private static ProjectBudget Budget(params (string Category, decimal Amount)[] lines)
    {
        var b = new ProjectBudget();
        var no = 1;
        foreach (var (category, amount) in lines)
        {
            b.Lines.Add(new ProjectBudgetLine
            {
                LineNo = no++, CostCategory = category, ItemName = "明細",
                Quantity = 1m, UnitPrice = amount, Amount = amount,
            });
        }
        return b;
    }

    [Fact]
    public void 原価区分ごとに集計できる()
    {
        var b = Budget(
            (Codes.CostMaterial, 9_900_000m),
            (Codes.CostMaterial, 2_200_000m),
            (Codes.CostSubcon, 5_500_000m),
            (Codes.CostLabor, 1_120_000m));

        Assert.Equal(12_100_000m, b.AmountOf(Codes.CostMaterial));
        Assert.Equal(5_500_000m, b.AmountOf(Codes.CostSubcon));
        Assert.Equal(1_120_000m, b.AmountOf(Codes.CostLabor));
        Assert.Equal(0m, b.AmountOf(Codes.CostExpense));
    }

    [Fact]
    public void 確定した予算は状態名が確定になる()
    {
        Assert.Equal("作成中", new ProjectBudget { Status = Codes.BudgetDraft }.StatusName);
        Assert.Equal("確定", new ProjectBudget { Status = Codes.BudgetFixed }.StatusName);
    }
}

public class ProjectProgressModelTests
{
    [Fact]
    public void 当月の出来高は累計から前回累計を引いた額()
    {
        var g = new ProjectProgress { AssessedAmount = 12_100_000m, PreviousAmount = 6_600_000m };
        Assert.Equal(5_500_000m, g.MonthlyAmount);
    }

    [Fact]
    public void 対象年月を読みやすい形にする()
    {
        Assert.Equal("2026年09月", new ProjectProgress { PeriodYm = "202609" }.PeriodText);
    }
}

public class ProjectCostRowTests
{
    private static ProjectCostRow Row(decimal contract, decimal budget, decimal actual) => new()
    {
        ContractAmount = contract, BudgetAmount = budget, ActualCost = actual,
    };

    [Fact]
    public void 予算の消化率と残りを求める()
    {
        var r = Row(24_200_000m, 17_818_182m, 11_695_250m);

        Assert.Equal(65.6m, r.CostRate);
        Assert.Equal(6_122_932m, r.BudgetRemaining);
        Assert.False(r.IsOverBudget);
    }

    [Fact]
    public void 予算超過を判定する()
    {
        var r = Row(3_300_000m, 2_100_000m, 2_255_000m);

        Assert.True(r.IsOverBudget);
        Assert.Equal(-155_000m, r.BudgetRemaining);
    }

    [Fact]
    public void 予算が0なら消化率は0にする()
    {
        Assert.Equal(0m, Row(1_000_000m, 0m, 500_000m).CostRate);
    }

    [Fact]
    public void 見込み利益は請負金額から実行予算を引いた額()
    {
        Assert.Equal(6_381_818m, Row(24_200_000m, 17_818_182m, 0m).PlannedProfit);
    }
}

public class AllocationModelTests
{
    [Fact]
    public void 配賦比率をパーセントで表示する()
    {
        var line = new AllocationLine { Ratio = 0.333333m };
        Assert.Equal(33.33m, line.RatioPercent);
    }

    [Fact]
    public void 配賦基準の表示名を返す()
    {
        Assert.Equal("直接原価の比", Codes.BasisTypeName(Codes.BasisCost));
        Assert.Equal("工数の比", Codes.BasisTypeName(Codes.BasisLabor));
        Assert.Equal("均等", Codes.BasisTypeName(Codes.BasisEqual));
    }

    [Fact]
    public void 配賦の状態名を返す()
    {
        Assert.Equal("未計上", new Allocation { Status = Codes.AllocDraft }.StatusName);
        Assert.Equal("計上済", new Allocation { Status = Codes.AllocPosted }.StatusName);
        Assert.Equal("取消", new Allocation { Status = Codes.AllocCanceled }.StatusName);
    }
}

public class LotModelTests
{
    private static Lot Lot(string status, decimal planned, decimal completed) => new()
    {
        Status = status, PlannedQty = planned, CompletedQty = completed,
    };

    [Fact]
    public void 編集できるのは計画と製造指示済だけ()
    {
        Assert.True(Lot(Codes.LotPlanned, 1m, 0m).IsEditable);
        Assert.True(Lot(Codes.LotReleased, 1m, 0m).IsEditable);
        Assert.False(Lot(Codes.LotWip, 1m, 0m).IsEditable);
        Assert.False(Lot(Codes.LotFinished, 1m, 1m).IsEditable);
    }

    [Fact]
    public void 良品率を求める()
    {
        Assert.Equal(90m, Lot(Codes.LotFinished, 10m, 9m).YieldRate);
        Assert.Equal(0m, Lot(Codes.LotPlanned, 0m, 0m).YieldRate);
    }

    [Fact]
    public void 工程の進捗は完了した数で表す()
    {
        var lot = Lot(Codes.LotWip, 8m, 0m);
        lot.Processes.AddRange(new[]
        {
            new LotProcess { LineNo = 1, Status = Codes.ProcDone },
            new LotProcess { LineNo = 2, Status = Codes.ProcDone },
            new LotProcess { LineNo = 3, Status = Codes.ProcWaiting },
            new LotProcess { LineNo = 4, Status = Codes.ProcWaiting },
        });

        Assert.Equal("2 / 4", lot.ProcessProgress);
        Assert.Equal(3, lot.NextProcess!.LineNo);
    }

    [Fact]
    public void 工程がなければ進捗は表示しない()
    {
        Assert.Equal("-", Lot(Codes.LotPlanned, 1m, 0m).ProcessProgress);
        Assert.Null(Lot(Codes.LotPlanned, 1m, 0m).NextProcess);
    }

    [Fact]
    public void 工程の実績時間と標準時間の差を出す()
    {
        var p = new LotProcess { PlanHours = 4m, ActualHours = 4.5m, LaborCost = 15_750m, OverheadCost = 4_500m };

        Assert.Equal(0.5m, p.HourDifference);
        Assert.Equal(20_250m, p.TotalCost);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("計画", Codes.LotStatusName(Codes.LotPlanned));
        Assert.Equal("仕掛", Codes.LotStatusName(Codes.LotWip));
        Assert.Equal("半製品", Codes.LotStatusName(Codes.LotSemi));
        Assert.Equal("製品", Codes.LotStatusName(Codes.LotFinished));
    }
}

public class ProcessModelTests
{
    [Fact]
    public void 加工費は賃率と製造経費率の合計になる()
    {
        var p = new Process { HourlyRate = 4_200m, OverheadRate = 1_800m };
        Assert.Equal(6_000m, p.TotalRate);
    }

    [Fact]
    public void 在庫の状態名を返す()
    {
        Assert.Equal("材料", Codes.StockStateName(Codes.StockMaterial));
        Assert.Equal("仕掛品", Codes.StockStateName(Codes.StockWip));
        Assert.Equal("半製品", Codes.StockStateName(Codes.StockSemi));
        Assert.Equal("製品", Codes.StockStateName(Codes.StockFinished));
        Assert.Equal("入庫", Codes.MoveTypeName(Codes.MoveIn));
        Assert.Equal("棚卸調整", Codes.MoveTypeName(Codes.MoveAdjust));
    }
}

public class BusinessTypeTests
{
    private static Feature Feature(string? businessType) =>
        new() { FeatureKey = "x", FeatureName = "機能", CategoryName = "分類", BusinessType = businessType };

    [Fact]
    public void 共通機能はどの業態でも使える()
    {
        var f = Feature(null);

        Assert.True(f.IsEnabledFor(new[] { Codes.BizRetail }));
        Assert.True(f.IsEnabledFor(Array.Empty<string>()));
        Assert.Equal("共通", f.BusinessTypeName);
    }

    [Fact]
    public void 業態の機能は有効な業態のときだけ使える()
    {
        var f = Feature(Codes.BizConstruction);

        Assert.True(f.IsEnabledFor(new[] { Codes.BizRetail, Codes.BizConstruction }));
        Assert.False(f.IsEnabledFor(new[] { Codes.BizRetail }));
        Assert.Equal("工事", f.BusinessTypeName);
    }

    [Fact]
    public void 業態の表示名を返す()
    {
        Assert.Equal("物販", Codes.BusinessTypeName(Codes.BizRetail));
        Assert.Equal("工事", Codes.BusinessTypeName(Codes.BizConstruction));
        Assert.Equal("製造", Codes.BusinessTypeName(Codes.BizManufacturing));
    }
}
