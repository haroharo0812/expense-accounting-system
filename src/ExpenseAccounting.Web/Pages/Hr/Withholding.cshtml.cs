using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 源泉徴収票 (WinForms 版 WithholdingSlipView)。その年に確定した給与を社員ごとに集計して作る。
/// 年末調整の各種控除 (生命保険料控除・住宅借入金等特別控除など) は扱わないため、
/// 所得控除は社会保険料・基礎控除・扶養控除だけで組み立てている。
/// 1 枚の表示と印刷 (WithholdingSlipForm) は /Hr/WithholdingSlip。
/// </summary>
[Feature(Codes.Features.HrWithholding)]
public sealed class WithholdingModel : KikanPageModel
{
    /// <summary>対象年 (今年から 3 年前まで)。</summary>
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }

    public GridModel Grid { get; } = new();
    public List<WithholdingSlip> Rows { get; private set; } = new();

    public int TargetYear => Year is int y && y >= DateTime.Today.Year - 3 && y <= DateTime.Today.Year ? y : DateTime.Today.Year;

    public void OnGet() => Load();

    private void Load()
    {
        var year = TargetYear;
        Rows = TryGet(() => S.Payroll.ListSlips(year)) ?? new();

        Grid.Col("No", "社員番号", 90).Col("Name", "氏名", 130).Col("Position", "役職", 100)
            .Money("Payment", "支払金額", 130).Money("EmpDed", "給与所得控除額", 140).Money("After", "給与所得控除後", 140)
            .Money("Social", "社会保険料等", 130).Money("DedTotal", "所得控除の合計", 140).Money("Tax", "源泉徴収税額", 130)
            .Col("Dep", "扶養", 60, rightAlign: true).Col("Spouse", "配偶者", 78).Col("Status", "状態", 70);

        foreach (var s in Rows)
        {
            var row = Grid.Add(s.SlipId,
                s.EmployeeNo ?? "", s.EmployeeName ?? "", s.PositionName ?? "",
                s.PaymentAmount, s.EmploymentDeduction, s.IncomeAfterDeduction,
                s.SocialInsurance, s.DeductionTotal, s.WithholdingTax,
                s.DependentCount, s.HasSpouse ? "有" : "無", s.StatusName);
            row.Label = s.EmployeeName;
            row.Href = SlipUrl(s.SlipId);
        }
    }

    public string SlipUrl(int slipId) =>
        $"/Hr/WithholdingSlip?year={TargetYear}&id={slipId}&returnUrl={Uri.EscapeDataString($"/Hr/Withholding?year={TargetYear}")}";

    public Dictionary<string, string> Statuses => Rows.ToDictionary(r => r.SlipId.ToString(), r => r.Status);

    public string Summary => Rows.Count == 0
        ? $"{TargetYear}年の源泉徴収票はまだありません。「集計して作成」を押します。"
        : $"{Rows.Count} 名 / 支払金額 {Rows.Sum(s => s.PaymentAmount):N0} 円 / 源泉徴収税額 {Rows.Sum(s => s.WithholdingTax):N0} 円";

    public IActionResult OnGetCsv()
    {
        Load();
        if (Rows.Count == 0)
        {
            FlashWarn = "出力する源泉徴収票がありません。";
            return ReturnToSelf();
        }
        var result = Csv(Grid, $"源泉徴収票_{TargetYear}");
        if (result is FileContentResult f) f.FileDownloadName = $"源泉徴収票_{TargetYear}.csv";
        return result;
    }

    /// <summary>[集計して作成]</summary>
    public IActionResult OnPostCreate()
    {
        var year = TargetYear;
        var created = 0;
        if (TryRun(() => created = S.Payroll.CreateWithholdingSlips(Me, year)))
        {
            FlashInfo = created == 0
                ? "新しく作る対象がありませんでした (すべて確定済みです)。"
                : $"{created} 名分を作成しました。";
        }
        return ReturnToSelf();
    }

    /// <summary>[確定]</summary>
    public IActionResult OnPostFix(int id)
    {
        var s = TryGet(() => S.Payroll.ListSlips(TargetYear))?.FirstOrDefault(x => x.SlipId == id);
        if (s is null)
        {
            FlashWarn ??= "確定する源泉徴収票を選んでください。";
            return ReturnToSelf();
        }
        if (s.Status == Codes.SlipFixed)
        {
            FlashWarn = "この源泉徴収票は既に確定しています。";
            return ReturnToSelf();
        }

        TryRun(() => S.Payroll.FixSlip(Me, s.SlipId));
        return ReturnToSelf();
    }
}
