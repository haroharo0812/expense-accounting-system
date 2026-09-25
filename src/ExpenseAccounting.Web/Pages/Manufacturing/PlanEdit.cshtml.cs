using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 生産計画の編集 (WinForms 版 ProductionPlanEditForm)。
///
/// WinForms 版はダイアログで、明細は表の中で直接入力した (最後の空行に入れると行が増える)。
/// Web 版は別ページにし、明細は [行を追加] で増やす。
/// 保存のときの読み捨て (品目・数量・完成希望日のどれかが無い行は飛ばす) は WinForms 版と同じ。
/// </summary>
[Feature(Codes.Features.MfgPlan)]
public sealed class PlanEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public string? ProductCode { get; set; }
        public string? DueDate { get; set; }
        public string? Qty { get; set; }
        public string? Demand { get; set; }
        public string? Remarks { get; set; }
    }

    /// <summary>需要区分の選択肢 (WinForms 版のコンボと同じ並び)。</summary>
    public static readonly string[] DemandNames = { "受注", "見込", "安全在庫" };

    /// <summary>粒度の選択肢。0=日次 / 1=週次 / 2=月次。</summary>
    public static readonly string[] BucketNames = { "日次", "週次", "月次" };

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public DateTime PlanFrom { get; set; } = DateTime.Today;
    [BindProperty] public DateTime PlanTo { get; set; } = DateTime.Today.AddDays(60);
    [BindProperty] public int BucketIndex { get; set; } = 1;
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    public ProductionPlan Plan { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Manufacturing/Plan" : ReturnUrl;

    public string Heading => Plan.PlanId > 0 ? $"生産計画 - {Plan.PlanNo}" : "生産計画の新規作成";

    private void LoadMasters()
    {
        Departments = S.Master.ListDepartments();
        Products = S.Product.ListProducts();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var p = S.Production.GetPlan(Id);
            if (p is null)
            {
                FlashError = "対象の生産計画が見つかりません。";
                return Redirect(Back);
            }
            Plan = p;
        }
        else
        {
            Plan = new ProductionPlan
            {
                DeptCode = Me.DeptCode,
                Title = $"{DateTime.Today:yyyy年M月} 生産計画",
                PlanFrom = DateTime.Today,
                PlanTo = DateTime.Today.AddDays(60),
            };
        }

        Title = Plan.Title;
        DeptCode = Plan.DeptCode;
        PlanFrom = Plan.PlanFrom;
        PlanTo = Plan.PlanTo;
        BucketIndex = Plan.Bucket switch
        {
            Codes.BucketDay => 0,
            Codes.BucketMonth => 2,
            _ => 1,
        };

        Lines = Plan.Lines.Select(l => new LineInput
        {
            ProductCode = Products.Any(x => x.ProductCode == l.ProductCode) ? l.ProductCode : null,
            DueDate = l.DueDate.ToString("yyyy-MM-dd"),
            Qty = l.PlanQty.ToString("0.##"),
            Demand = l.DemandTypeName,
            Remarks = l.Remarks,
        }).ToList();

        return Page();
    }

    public IActionResult OnPostSave()
    {
        LoadMasters();

        if (Id > 0)
        {
            var current = S.Production.GetPlan(Id);
            if (current is null)
            {
                FlashError = "対象の生産計画が見つかりません。";
                return Redirect(Back);
            }
            Plan = current;
        }
        else
        {
            Plan = new ProductionPlan();
        }

        try
        {
            Plan.Title = (Title ?? "").Trim();
            Plan.DeptCode = DeptCode ?? "";
            Plan.PlanFrom = PlanFrom.Date;
            Plan.PlanTo = PlanTo.Date;
            Plan.Bucket = BucketIndex switch
            {
                0 => Codes.BucketDay,
                2 => Codes.BucketMonth,
                _ => Codes.BucketWeek,
            };

            Plan.Lines.Clear();
            var no = 0;

            foreach (var row in Lines)
            {
                if (string.IsNullOrWhiteSpace(row.ProductCode)) continue;
                if (!decimal.TryParse(row.Qty?.Replace(",", ""), out var qty) || qty <= 0) continue;
                if (!DateTime.TryParse(row.DueDate, out var due)) continue;

                no++;
                Plan.Lines.Add(new ProductionPlanLine
                {
                    LineNo = no,
                    ProductCode = row.ProductCode,
                    DueDate = due.Date,
                    PlanQty = qty,
                    DemandType = row.Demand switch
                    {
                        "受注" => Codes.DemandOrder,
                        "安全在庫" => Codes.DemandSafety,
                        _ => Codes.DemandForecast,
                    },
                    Remarks = row.Remarks,
                });
            }

            if (Plan.Lines.Count == 0)
            {
                ViewData["Error"] = "明細を 1 行以上入力してください。";
                return Page();
            }

            S.Production.SavePlan(Me, Plan);
            return Redirect(Back);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }
    }
}
