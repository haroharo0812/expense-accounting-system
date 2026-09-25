using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 外注加工 (委託生産) (WinForms 版 SubcontractView)。委託先へ加工を頼み、必要なら材料を支給する。
///
///   無償支給 : 材料の所有権は自社のまま。加工賃だけを払う
///   有償支給 : 材料を売り、加工後に加工賃を上乗せして買い戻す
///   支給なし : 材料も委託先が手配する
///
/// 一覧で行を選ぶと (Id=)、下に支給明細を出す (WinForms 版の SelectionChanged)。
/// 受入のダイアログ (SubcontractReceiveForm) は /Manufacturing/SubcontractReceive のページにした。
/// </summary>
[Feature(Codes.Features.MfgSubcontract)]
public sealed class SubcontractModel : KikanPageModel
{
    /// <summary>0=すべて / 1=作成中 / 2=発注済 / 3=支給済 / 4=受入済 / 5=完了 / 6=取消</summary>
    [BindProperty(SupportsGet = true)] public int StatusIndex { get; set; }

    [BindProperty(SupportsGet = true)] public bool OverdueOnly { get; set; }

    /// <summary>選んでいる外注加工。</summary>
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }

    public static readonly string[] StatusNames = { "すべて", "作成中", "発注済", "支給済", "受入済", "完了", "取消" };

    public GridModel Grid { get; } = new("subcontracts");
    public GridModel Lines { get; } = new("lines") { Selectable = false };

    public List<SubcontractOrder> Rows { get; private set; } = new();
    public SubcontractOrder? Current { get; private set; }

    public string Summary { get; private set; } = "";

    public void OnGet() => ReloadData();

    private void ReloadData()
    {
        Grid.Col("No", "外注番号", 130).Col("Partner", "委託先", 180).Col("Workcenter", "作業区", 130)
            .Col("Product", "品目", 200).Col("Process", "工程", 120).Col("Lot", "ロット", 120)
            .Col("Qty", "委託数", 90, rightAlign: true).Col("Received", "受入", 90, rightAlign: true)
            .Col("Defect", "不良", 80, rightAlign: true).Col("Supply", "支給", 90).Money("Fee", "加工賃", 120)
            .Col("Order", "委託日", 100).Col("Due", "納期", 100).Col("Status", "状態", 80);
        Lines.Col("Product", "支給する材料", 150).Col("Name", "品名", 240).Col("Qty", "支給数量", 100, rightAlign: true)
            .Col("Unit", "単位", 60).Money("Price", "単価", 110).Money("Amount", "金額", 120).Col("Supplied", "支給日", 100);

        var filter = new SubcontractFilter
        {
            Status = StatusIndex switch
            {
                1 => Codes.SbcDraft,
                2 => Codes.SbcOrdered,
                3 => Codes.SbcSupplied,
                4 => Codes.SbcReceived,
                5 => Codes.SbcClosed,
                6 => Codes.SbcCanceled,
                _ => null,
            },
            OverdueOnly = OverdueOnly,
        };

        try
        {
            Rows = S.Production.SearchSubcontracts(filter);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var s in Rows)
        {
            var row = Grid.Add(s.SubcontractId, s.SubcontractNo, s.PartnerName ?? "", s.WorkcenterName ?? "",
                s.ProductName ?? s.ProductCode, s.ProcessName ?? "", s.LotNo ?? "",
                s.OrderQty.ToString("N0"), s.ReceivedQty.ToString("N0"), s.DefectQty.ToString("N0"),
                s.SupplyTypeName, s.ProcessingFee,
                s.OrderDate.ToString("yyyy/MM/dd"), s.DueDate?.ToString("yyyy/MM/dd") ?? "",
                s.StatusName);
            row.Label = s.SubcontractNo;
            row.Href = $"/Manufacturing/SubcontractEdit?id={s.SubcontractId}&returnUrl={back}";

            if (s.IsOverdue) row.Css("Due", "text-danger bold");
            if (s.DefectQty > 0) row.Css("Defect", "text-warning");

            row.Css("Status", s.Status switch
            {
                Codes.SbcReceived or Codes.SbcClosed => "text-accent",
                Codes.SbcCanceled => "text-sub",
                Codes.SbcOrdered or Codes.SbcSupplied => "text-primary",
                _ => "",
            });
        }

        /* 選んでいた外注があればそれ、無ければ先頭を選ぶ */
        var selectedId = Id is { } id && Rows.Any(s => s.SubcontractId == id) ? id : Rows.FirstOrDefault()?.SubcontractId;
        Grid.SelectedKey = selectedId?.ToString();
        ShowDetail(selectedId);

        var overdue = Rows.Count(s => s.IsOverdue);
        Summary = $"{Rows.Count} 件 ／ 納期切れ {overdue} 件 ／ 加工賃の合計 {Rows.Sum(s => s.ProcessingFee):N0} 円";
    }

    private void ShowDetail(int? id)
    {
        Current = id is { } sid ? S.Production.GetSubcontract(sid) : null;
        if (Current is not { } s) return;

        foreach (var l in s.Lines)
        {
            var row = Lines.Add(null, l.ProductCode, l.ProductName ?? "",
                l.SupplyQty.ToString("N0"), l.UnitName ?? "", l.UnitPrice, l.Amount,
                l.SuppliedDate?.ToString("yyyy/MM/dd") ?? "");

            if (!l.IsSupplied) row.Css("Supplied", "text-warning");
        }
    }

    private SubcontractOrder? Find(int? id) => id is { } sid ? S.Production.GetSubcontract(sid) : null;

    public IActionResult OnPostPlace(int? id)
    {
        if (Find(id) is not { } s)
        {
            FlashWarn = "外注加工を選んでください。";
            return ReturnToSelf();
        }

        TryRun(() => S.Production.PlaceSubcontract(Me, s.SubcontractId));
        return ReturnToSelf(new { Id = s.SubcontractId });
    }

    public IActionResult OnPostSupply(int? id)
    {
        if (Find(id) is not { } s)
        {
            FlashWarn = "外注加工を選んでください。";
            return ReturnToSelf();
        }
        if (!s.CanSupply)
        {
            FlashWarn = "発注済みで、支給のあるものだけ支給できます。";
            return ReturnToSelf(new { Id = s.SubcontractId });
        }

        TryRun(() => S.Production.Supply(Me, s.SubcontractId, DateTime.Today));
        return ReturnToSelf(new { Id = s.SubcontractId });
    }

    public IActionResult OnPostCancel(int? id, string? comment)
    {
        if (Find(id) is not { } s)
        {
            FlashWarn = "外注加工を選んでください。";
            return ReturnToSelf();
        }
        if (string.IsNullOrWhiteSpace(comment))
        {
            FlashWarn = "取消の理由を入力してください。";
            return ReturnToSelf(new { Id = s.SubcontractId });
        }

        TryRun(() => S.Production.CancelSubcontract(Me, s.SubcontractId, comment));
        return ReturnToSelf(new { Id = s.SubcontractId });
    }

    /// <summary>外注を選び直す URL。</summary>
    public string SelectUrlTemplate()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Id", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Id", "__K__"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
