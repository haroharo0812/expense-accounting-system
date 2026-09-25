using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 外注加工の登録・編集 (WinForms 版 SubcontractEditForm)。
///
/// WinForms 版はダイアログで、支給する材料は表の中で直接入力した。Web 版は別ページにし、
/// 材料は [行を追加] で増やす。支給方式が「支給なし」のときは材料の表を使えなくし、
/// 単価は「有償支給」のときだけ入れられる (WinForms 版と同じ)。
/// 支給額と加工賃の案内 (UpdateSupplyTotal) は画面の中で同じ式で出し、保存のときはサーバーで改めて組み立てる。
/// </summary>
[Feature(Codes.Features.MfgSubcontract)]
public sealed class SubcontractEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public string? ProductCode { get; set; }
        public string? Qty { get; set; }
        public string? Price { get; set; }
        public string? Remarks { get; set; }
    }

    public static readonly string[] SupplyTypes = { Codes.SupplyFree, Codes.SupplyPaid, Codes.SupplyNone };

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? WorkcenterCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? ProductCode { get; set; }
    [BindProperty] public string? ProcessCode { get; set; }
    [BindProperty] public int? LotId { get; set; }
    [BindProperty] public decimal OrderQty { get; set; } = 1;
    [BindProperty] public DateTime OrderDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime DueDate { get; set; } = DateTime.Today.AddDays(14);
    [BindProperty] public string SupplyType { get; set; } = Codes.SupplyFree;
    [BindProperty] public decimal ProcessingFee { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    public SubcontractOrder Order { get; private set; } = new();

    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();
    public List<Workcenter> Workcenters { get; private set; } = new();
    public List<ExpenseAccounting.Core.Models.Process> Processes { get; private set; } = new();
    public List<Lot> Lots { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Manufacturing/Subcontract" : ReturnUrl;

    public string Heading => Order.SubcontractId > 0 ? $"外注加工 - {Order.SubcontractNo}" : "外注加工の新規作成";

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Departments = S.Master.ListDepartments();
        Products = S.Product.ListProducts();
        Workcenters = S.Production.ListWorkcenters().Where(w => w.IsSubcontract).ToList();
        Processes = S.Manufacturing.ListProcesses();
        Lots = S.Manufacturing.SearchLots(new ManufacturingFilter());
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var s = S.Production.GetSubcontract(Id);
            if (s is null)
            {
                FlashError = "対象の外注加工が見つかりません。";
                return Redirect(Back);
            }
            Order = s;
        }
        else
        {
            Order = new SubcontractOrder
            {
                DeptCode = Me.DeptCode,
                OrderDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
            };
        }

        /*--- 値を入れる ---*/
        var o = Order;
        PartnerCode = o.PartnerCode;
        DeptCode = string.IsNullOrWhiteSpace(o.DeptCode) ? Me.DeptCode : o.DeptCode;
        OrderDate = o.OrderDate;
        if (o.DueDate is { } d) DueDate = d;
        OrderQty = Math.Clamp(o.OrderQty == 0 ? 1 : o.OrderQty, 0.01m, 9_999_999m);
        ProcessingFee = Math.Clamp(o.ProcessingFee, 0, 999_999_999m);
        Remarks = o.Remarks ?? "";

        WorkcenterCode = Workcenters.Any(w => w.WorkcenterCode == o.WorkcenterCode) ? o.WorkcenterCode : null;
        ProductCode = Products.Any(p => p.ProductCode == o.ProductCode) ? o.ProductCode : Products.FirstOrDefault()?.ProductCode;
        ProcessCode = Processes.Any(p => p.ProcessCode == o.ProcessCode) ? o.ProcessCode : null;
        LotId = Lots.Any(l => l.LotId == o.LotId) ? o.LotId : null;
        SupplyType = SupplyTypes.Contains(o.SupplyType) ? o.SupplyType : SupplyTypes[0];

        Lines = o.Lines.Select(l => new LineInput
        {
            ProductCode = Products.Any(x => x.ProductCode == l.ProductCode) ? l.ProductCode : null,
            Qty = l.SupplyQty.ToString("0.##"),
            Price = l.UnitPrice.ToString("0.##"),
            Remarks = l.Remarks,
        }).ToList();

        return Page();
    }

    public IActionResult OnPostSave()
    {
        LoadMasters();

        if (Id > 0)
        {
            var current = S.Production.GetSubcontract(Id);
            if (current is null)
            {
                FlashError = "対象の外注加工が見つかりません。";
                return Redirect(Back);
            }
            Order = current;
        }
        else
        {
            Order = new SubcontractOrder();
        }

        try
        {
            if (string.IsNullOrEmpty(ProductCode) || Products.All(p => p.ProductCode != ProductCode))
            {
                ViewData["Error"] = "品目を選んでください。";
                return Page();
            }

            var o = Order;
            o.PartnerCode = PartnerCode ?? "";
            o.DeptCode = DeptCode ?? "";
            o.WorkcenterCode = Workcenters.Any(w => w.WorkcenterCode == WorkcenterCode) ? WorkcenterCode : null;
            o.ProductCode = ProductCode;
            o.ProcessCode = Processes.Any(p => p.ProcessCode == ProcessCode) ? ProcessCode : null;
            o.LotId = Lots.Any(l => l.LotId == LotId) ? LotId : null;
            o.OrderQty = Math.Clamp(OrderQty, 0.01m, 9_999_999m);
            o.OrderDate = OrderDate.Date;
            o.DueDate = DueDate.Date;
            o.SupplyType = SupplyTypes.Contains(SupplyType) ? SupplyType : SupplyTypes[0];
            o.ProcessingFee = Math.Clamp(ProcessingFee, 0, 999_999_999m);
            o.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

            o.Lines.Clear();
            if (o.SupplyType != Codes.SupplyNone)
            {
                var no = 0;
                foreach (var row in Lines)
                {
                    if (string.IsNullOrWhiteSpace(row.ProductCode)) continue;
                    if (!decimal.TryParse(row.Qty?.Replace(",", ""), out var qty) || qty <= 0) continue;
                    decimal.TryParse(row.Price?.Replace(",", ""), out var price);

                    no++;
                    o.Lines.Add(new SubcontractLine
                    {
                        LineNo = no,
                        ProductCode = row.ProductCode,
                        SupplyQty = qty,
                        UnitPrice = o.SupplyType == Codes.SupplyPaid ? price : 0m,
                        Remarks = row.Remarks,
                    });
                }
            }

            S.Production.SaveSubcontract(Me, o);
            return Redirect(Back);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }
    }
}
