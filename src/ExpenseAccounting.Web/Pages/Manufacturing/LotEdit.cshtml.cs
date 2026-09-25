using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 製造ロットの発行と進行 (WinForms 版 LotEditForm + ProcessCompleteForm)。
/// 新規のときは製品と数量から標準工順・構成品を写し、
/// 発行後は材料の払出・工程の完了・完成入庫をこの画面から行う。
///
/// WinForms 版の小さなダイアログは、同じ画面の中の入力枠にした。
/// ・工程の完了 (ProcessCompleteForm) : ?complete=工程実績ID で開く
/// ・完成入庫の数量入力 (Prompt) : ?finish=true で開く
/// </summary>
[Feature(Codes.Features.MfgLot)]
public sealed class LotEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>完了を入力する工程 (ロットの工程実績 ID)。</summary>
    [BindProperty(SupportsGet = true, Name = "complete")] public int? CompleteId { get; set; }

    /// <summary>完成入庫の数量入力を開く。</summary>
    [BindProperty(SupportsGet = true, Name = "finish")] public bool Finish { get; set; }

    [BindProperty] public string? ProductCode { get; set; }
    [BindProperty] public string? Qty { get; set; } = "1";
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public DateTime PlanDate { get; set; } = DateTime.Today;
    [BindProperty] public string? Remarks { get; set; }

    public Lot? L { get; private set; }
    public List<Product> Products { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<User> Users { get; private set; } = new();

    public GridModel ProcessGrid { get; } = new("processes") { SelectName = "lotProcessId" };
    public GridModel MaterialGrid { get; } = new("materials") { Selectable = false };

    /// <summary>その場で出す注意 (WinForms 版の Ui.Warn)。</summary>
    public string? WarnNow { get; private set; }

    /// <summary>完了を入力中の工程と、その工程マスタ (賃率)。</summary>
    public LotProcess? Completing { get; private set; }
    public Process? CompletingMaster { get; private set; }

    public bool ShowFinish { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Manufacturing/Lots" : ReturnUrl;

    /// <summary>このロットの画面 (入力枠を閉じた状態) の URL。</summary>
    public string SelfUrl => $"/Manufacturing/LotEdit?id={Id}&returnUrl={Uri.EscapeDataString(Back)}";

    public bool Editable => Id == 0 || (L?.IsEditable ?? false);

    private void LoadMasters()
    {
        Products = S.Product.ListProducts();
        Departments = S.Master.ListDepartments();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id == 0)
        {
            ProductCode = Products.FirstOrDefault()?.ProductCode;
            DeptCode = Departments.FirstOrDefault(d => d.DeptCode == Me.DeptCode)?.DeptCode ?? Departments.FirstOrDefault()?.DeptCode;
            PlanDate = DateTime.Today;
            Qty = "1";
            RebuildFromProduct();

            if (CompleteId is not null || Finish) WarnNow = "先に保存してください。";
            BindGrids();
            return Page();
        }

        L = S.Manufacturing.GetLot(Id);
        if (L is null)
        {
            FlashWarn = "ロットが見つかりません。";
            return Redirect(Back);
        }
        FromLot(L);

        /* 工程の完了 (ProcessCompleteForm) */
        if (CompleteId is { } pid)
        {
            var process = L.Processes.FirstOrDefault(p => p.LotProcessId == pid);
            if (process is null)
                WarnNow = "完了する工程を選択してください。";
            else if (process.Status == Codes.ProcDone)
                WarnNow = "この工程は既に完了しています。";
            else
            {
                Completing = process;
                CompletingMaster = S.Manufacturing.GetProcess(process.ProcessCode);
                Users = S.Master.ListUsers();
            }
        }

        /* 完成入庫の数量入力 */
        if (Finish)
        {
            var remaining = L.Processes.Count(p => p.Status is Codes.ProcWaiting or Codes.ProcRunning);
            if (remaining > 0) WarnNow = $"未完了の工程が {remaining} 件あります。先に工程を完了してください。";
            else ShowFinish = true;
        }

        BindGrids();
        return Page();
    }

    private void FromLot(Lot lot)
    {
        ProductCode = lot.ProductCode;
        DeptCode = lot.DeptCode;
        Qty = lot.PlannedQty.ToString("0.##");
        PlanDate = lot.PlanDate;
        Remarks = lot.Remarks;
    }

    /// <summary>製品や数量を変えたとき、標準工順と構成品を組み直す (新規のときだけ。WinForms 版 RebuildFromProduct)。</summary>
    private void RebuildFromProduct()
    {
        if (Id != 0 || string.IsNullOrEmpty(ProductCode)) return;

        var qty = ParseDecimal(Qty);
        if (qty <= 0m) return;

        try
        {
            var dept = string.IsNullOrEmpty(DeptCode) ? Me.DeptCode : DeptCode;
            L = S.Manufacturing.BuildLot(ProductCode, qty, dept, PlanDate.Date);
        }
        catch (Exception)
        {
            // 組み立てられない製品 (構成も工順も無い) は空のままにする
            L = null;
        }
    }

    private void BindGrids()
    {
        ProcessGrid.Col("No", "順", 44, rightAlign: true).Col("Process", "工程", 130).Num("Plan", "標準時間", 88)
            .Num("Actual", "実績時間", 88).Money("Labor", "労務費", 104).Money("Overhead", "製造経費", 104)
            .Col("Worker", "作業者", 100).Col("Output", "完了時の状態", 100).Col("Status", "状態", 72);
        MaterialGrid.Col("No", "順", 44, rightAlign: true).Col("Product", "材料", 200).Num("Qty", "数量", 80)
            .Col("Unit", "単位", 60).Money("UnitCost", "払出単価", 110).Money("Amount", "金額", 110).Date("Issued", "払出日", 96);

        if (L is null) return;

        foreach (var p in L.Processes)
        {
            var row = ProcessGrid.Add(Id == 0 ? null : p.LotProcessId, p.LineNo, p.ProcessName ?? p.ProcessCode,
                p.PlanHours, p.ActualHours, p.LaborCost, p.OverheadCost, p.UserName ?? "", p.OutputStateName, p.StatusName);
            row.Label = $"{p.LineNo}. {p.ProcessName}";
            if (Id != 0) row.Href = $"/Manufacturing/LotEdit?id={Id}&complete={p.LotProcessId}&returnUrl={Uri.EscapeDataString(Back)}";
            row.Css("Status", p.Status switch
            {
                Codes.ProcDone => "text-accent",
                Codes.ProcRunning => "text-warning",
                _ => "",
            });
            if (p.Status == Codes.ProcDone && p.HourDifference > 0) row.Css("Actual", "text-warning");
        }
        if (Completing is not null) ProcessGrid.SelectedKey = Completing.LotProcessId.ToString();

        foreach (var m in L.Materials)
        {
            var row = MaterialGrid.Add(null, m.LineNo, $"{m.ProductCode} {m.ProductName}", m.Quantity, m.UnitName ?? "",
                m.UnitCost, m.Amount, m.IssuedDate);
            if (!m.IsIssued) row.RowClass = "muted";
        }
    }

    public string CostText => L is null || Id == 0
        ? ""
        : $"材料費 {L.MaterialCost:N0} + 労務費 {L.LaborCost:N0} + 製造経費 {L.OverheadCost:N0}"
          + $" = 原価 {L.TotalCost:N0} 円"
          + (L.CompletedQty > 0 ? $"   完成単価 {L.UnitCost:N2} 円" : "");

    public string StatusText => Id == 0 ? "新規" : L?.StatusName ?? "";

    public string StatusCss => Id == 0 || L is null ? "" : L.Status switch
    {
        Codes.LotFinished => "text-accent",
        Codes.LotWip or Codes.LotSemi => "text-warning",
        Codes.LotCanceled => "text-sub",
        _ => "",
    };

    /// <summary>材料払出の確認文 (未払出の材料を並べる)。</summary>
    public string IssueConfirm
    {
        get
        {
            var pending = L?.Materials.Where(m => !m.IsIssued).ToList() ?? new List<LotMaterial>();
            var detail = string.Join("\n", pending.Select(m => $"　{m.ProductCode} {m.ProductName} : {m.Quantity:N2} {m.UnitName}"));
            return "次の材料を在庫から払い出します。\n\n" + detail + "\n\n払出単価は在庫の移動平均単価を使います。よろしいですか?";
        }
    }

    public bool HasPendingMaterials => L?.Materials.Any(m => !m.IsIssued) ?? false;

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>新規のとき、製品・数量を変えたら標準工順と構成品を組み直す (保存しない)。</summary>
    public IActionResult OnPostRebuild()
    {
        LoadMasters();
        if (Id != 0) return Redirect(SelfUrl);
        RebuildFromProduct();
        BindGrids();
        return Page();
    }

    /// <summary>未保存のロットで保存以外のボタンを押したとき。</summary>
    public IActionResult OnPostNotSaved()
    {
        LoadMasters();
        RebuildFromProduct();
        WarnNow = "先に保存してください。";
        BindGrids();
        return Page();
    }

    public IActionResult OnPostSave()
    {
        LoadMasters();

        var product = Products.FirstOrDefault(p => p.ProductCode == ProductCode);
        Lot? lot;

        if (Id == 0)
        {
            if (product is null)
            {
                WarnNow = "製品を選択してください。";
                BindGrids();
                return Page();
            }

            var dept = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
            try
            {
                lot = S.Manufacturing.BuildLot(product.ProductCode, ParseDecimal(Qty), dept, PlanDate.Date);
            }
            catch (Exception ex)
            {
                ViewData["Error"] = Describe(ex);
                BindGrids();
                return Page();
            }

            if (lot.Processes.Count == 0)
            {
                L = lot;
                WarnNow = "この製品には標準工順が登録されていません。工程マスタで登録してください。";
                BindGrids();
                return Page();
            }

            lot.ProductCode = product.ProductCode;
            lot.DeptCode = dept;
            lot.PlannedQty = ParseDecimal(Qty);
            lot.PlanDate = PlanDate.Date;
        }
        else
        {
            lot = S.Manufacturing.GetLot(Id);
            if (lot is null)
            {
                FlashWarn = "ロットが見つかりません。";
                return Redirect(Back);
            }

            /* 編集できない状態では製品・数量・部門・予定日は変えられない (WinForms 版は入力欄を無効にしている) */
            if (lot.IsEditable)
            {
                if (product is null)
                {
                    L = lot;
                    WarnNow = "製品を選択してください。";
                    BindGrids();
                    return Page();
                }
                lot.ProductCode = product.ProductCode;
                lot.DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
                lot.PlannedQty = ParseDecimal(Qty);
                lot.PlanDate = PlanDate.Date;
            }
        }

        lot.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

        int id;
        try
        {
            id = S.Manufacturing.SaveLot(Me, lot);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            if (Id != 0) L = S.Manufacturing.GetLot(Id);
            else RebuildFromProduct();
            BindGrids();
            return Page();
        }

        var saved = S.Manufacturing.GetLot(id);
        FlashInfo = $"保存しました。ロット番号 : {saved?.LotNo}";
        return Redirect($"/Manufacturing/LotEdit?id={id}&returnUrl={Uri.EscapeDataString(Back)}");
    }

    public IActionResult OnPostRelease()
    {
        TryRun(() => S.Manufacturing.ReleaseLot(Me, Id));
        return Redirect(SelfUrl);
    }

    public IActionResult OnPostIssue()
    {
        var lot = S.Manufacturing.GetLot(Id);
        if (lot is null || !lot.Materials.Any(m => !m.IsIssued))
        {
            FlashWarn = "払い出す材料がありません。";
            return Redirect(SelfUrl);
        }

        if (TryRun(() => S.Manufacturing.IssueMaterials(Me, Id, DateTime.Today)))
            FlashInfo = "材料を払い出しました。";
        return Redirect(SelfUrl);
    }

    /// <summary>工程の完了 (ProcessCompleteForm の [完了])。</summary>
    public IActionResult OnPostCompleteProcess(int lotProcessId, string? hours, int? worker, string? processRemarks)
    {
        var actual = ParseDecimal(hours);
        var remarks = string.IsNullOrWhiteSpace(processRemarks) ? null : processRemarks.Trim();
        TryRun(() => S.Manufacturing.CompleteProcess(Me, lotProcessId, actual, worker is > 0 ? worker : null, remarks));
        return Redirect(SelfUrl);
    }

    /// <summary>完成入庫。</summary>
    public IActionResult OnPostCompleteLot(string? completedQty)
    {
        var lot = S.Manufacturing.GetLot(Id);
        if (lot is null) return Redirect(SelfUrl);

        var remaining = lot.Processes.Count(p => p.Status is Codes.ProcWaiting or Codes.ProcRunning);
        if (remaining > 0)
        {
            FlashWarn = $"未完了の工程が {remaining} 件あります。先に工程を完了してください。";
            return Redirect(SelfUrl);
        }

        var completed = ParseDecimal(completedQty);
        if (completed <= 0m)
        {
            FlashWarn = "完成数量は 0 より大きい値にしてください。";
            return Redirect(SelfUrl + "&finish=true");
        }

        var defect = lot.PlannedQty - completed;
        if (defect < 0m) defect = 0m;

        if (TryRun(() => S.Manufacturing.CompleteLot(Me, Id, completed, defect, DateTime.Today, postJournal: true)))
            FlashInfo = "完成入庫しました。";
        return Redirect(SelfUrl);
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
