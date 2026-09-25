using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 導入残高登録 (WinForms 版 OpeningView + OpeningCreateForm)。
///
/// 前のシステムから移ってくるとき、使い始める日の朝の残高を入れる。
/// 科目 × 部門の残高だけでは足りないので、その下に補助明細を置く。
///
///   売掛金 1,000 万円 ── 誰にいくら請求中なのか
///   在庫   500 万円   ── 何がいくつあるのか
///   手形   300 万円   ── いつ期日が来るのか
///   工事              ── 受注・実行予算・累計原価・出来高の 4 つ
///   製造ロット        ── 材料費・労務費・経費の内訳
///
/// 入れ終わったら検算で、科目残高と補助明細の合計が一致しているかを見る。
/// 合わないまま確定すると、移行後に原因を探すことになる。
///
/// WinForms 版はタブだった。Web 版は ?tab= で切り替える。
/// 明細は行ごとの入力欄にして、表ごとにまとめて保存する。
/// </summary>
[Feature(Codes.Features.AccOpening)]
public sealed class OpeningModel : KikanPageModel
{
    [BindProperty(SupportsGet = true, Name = "sel")] public int Sel { get; set; }

    /// <summary>開いているタブ (ACCOUNT / AR / AP / STOCK / NOTE / PROJECT / LOT)。</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /// <summary>新規作成の入力枠を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "create")] public bool ShowCreate { get; set; }

    /// <summary>確定の取消 (理由の入力) を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "unfix")] public bool ShowUnfix { get; set; }

    public GridModel Grid { get; } = new() { MaxHeight = 220 };
    public GridModel Check { get; } = new("check") { Selectable = false };

    public List<OpeningBatch> Batches { get; private set; } = new();
    public OpeningBatch? Selected { get; private set; }
    public OpeningDetail Detail { get; private set; } = new();
    public OpeningCheckResult? CheckResult { get; private set; }

    public List<Account> Accounts { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();
    public List<Store> Stores { get; private set; } = new();

    public string Summary { get; private set; } = "";
    public string CheckNote { get; private set; } = "";

    /// <summary>タブの並び。WinForms 版の順番と揃える。</summary>
    public static readonly (string Key, string Label)[] Tabs =
    {
        (Codes.OpeningAccount, "科目残高"),
        (Codes.OpeningAr,      "売掛金"),
        (Codes.OpeningAp,      "買掛金"),
        (Codes.OpeningStock,   "在庫"),
        (Codes.OpeningNote,    "手形・でんさい"),
        (Codes.OpeningProject, "工事"),
        (Codes.OpeningLot,     "製造ロット"),
    };

    public string CurrentTab => Tabs.Any(t => t.Key == Tab) ? Tab! : Codes.OpeningAccount;

    public bool Editable => Selected?.IsEditable == true;

    public static readonly (string Value, string Label)[] StockStates =
    {
        (Codes.StockMaterial, "材料"), (Codes.StockWip, "仕掛品"),
        (Codes.StockSemi, "半製品"), (Codes.StockFinished, "製品"),
    };

    public static readonly (string Value, string Label)[] NoteDirections =
    {
        (Codes.NoteReceive, "受取"), (Codes.NotePay, "支払"),
    };

    public static readonly (string Value, string Label)[] NoteTypes =
    {
        ("PROMISSORY", "約束手形"), ("CHECK", "小切手"), ("DENSAI", "電子記録債権"),
    };

    public void OnGet() => Load();

    private void Load()
    {
        Batches = TryGet(() => S.Opening.ListBatches()) ?? new List<OpeningBatch>();

        Grid.Col("No", "登録番号", 130).Col("Title", "名称", 230).Num("Year", "年度", 70, "#,##0")
            .Date("Date", "基準日", 100).Col("Status", "状態", 80)
            .Date("Fixed", "確定日時", 140).Col("User", "作成者", 110);

        foreach (var b in Batches)
        {
            var row = Grid.Add(b.OpeningId, b.OpeningNo, b.Title, b.FiscalYear, b.OpeningDate,
                b.StatusName, b.FixedAt, b.CreatedByName ?? "");
            row.Label = $"{b.OpeningNo} {b.Title}";
            if (!b.IsEditable) row.Css("Status", "text-accent");
        }

        Selected = Batches.FirstOrDefault(b => b.OpeningId == Sel)
                   ?? (Sel == 0 ? Batches.FirstOrDefault() : null);

        if (Selected is null)
        {
            Summary = "導入残高はまだありません。[新規作成] から始めてください。";
            return;
        }

        Grid.SelectedKey = Selected.OpeningId.ToString();
        Detail = TryGet(() => S.Opening.GetDetail(Selected.OpeningId)) ?? new OpeningDetail();

        Accounts = S.Master.ListAccounts();
        Departments = S.Master.ListDepartments();
        Partners = S.Master.ListPartners();
        Products = S.Product.ListProducts();
        Stores = TryGet(() => S.Spa.ListStores()) ?? new List<Store>();

        Summary = $"{Selected.FiscalYear} 年度 ／ 基準日 {Selected.OpeningDate:yyyy/MM/dd}"
            + $" ／ 明細 {Detail.TotalLineCount} 行 ／ {Selected.StatusName}";

        RunCheck();
    }

    private void RunCheck()
    {
        if (Selected is null) return;

        CheckResult = TryGet(() => S.Opening.Check(Selected.OpeningId));
        if (CheckResult is null) return;

        Check.Col("Section", "区分", 140).Col("Account", "科目", 200)
             .Money("AccountAmount", "科目残高", 150).Money("DetailAmount", "補助明細の合計", 160)
             .Num("Count", "明細数", 80, "#,##0").Money("Diff", "差", 150).Col("Judge", "判定", 100);

        foreach (var r in CheckResult.Rows)
        {
            var matched = r.IsMatched(CheckResult.Tolerance);
            var row = Check.Add(null, r.SectionName, r.AccountName, r.AccountAmount,
                r.DetailAmount, r.DetailCount, r.Diff, matched ? "一致" : "不一致");
            if (!matched) row.Css("Judge", "text-danger");
        }

        CheckNote = $"借方 {GridModel.Yen(CheckResult.TotalDebit)} ／ 貸方 {GridModel.Yen(CheckResult.TotalCredit)}"
            + $" ／ {CheckResult.Summary}"
            + (CheckResult.Tolerance > 0 ? $" (許容差 {CheckResult.Tolerance:N0} 円)" : "");
    }

    /*================================================================
     * 登録のまとまり
     *==============================================================*/

    public IActionResult OnPostCreate(string? title, int fiscalYear, DateTime? openingDate, string? remarks)
    {
        var id = 0;
        var ok = TryRun(() => id = S.Opening.CreateBatch(Me, fiscalYear,
            (openingDate ?? DateTime.Today).Date, title ?? "", Trim(remarks)));

        if (ok) FlashInfo = "導入残高を作りました。科目残高から入力してください。";
        return ok ? ReturnToSelf(new { create = "", sel = id }) : ReturnToSelf(new { create = "true" });
    }

    public IActionResult OnPostFix(int openingId)
    {
        OpeningCheckResult? result = null;
        if (TryRun(() => result = S.Opening.Fix(Me, openingId)))
            FlashInfo = "確定しました。\n" + result!.Summary;

        return ReturnToSelf(new { sel = openingId });
    }

    public IActionResult OnPostUnfix(int openingId, string? reason)
    {
        var ok = TryRun(() => S.Opening.Unfix(Me, openingId, reason ?? ""));
        if (ok) FlashInfo = "確定を取り消しました。在庫への反映は戻していません。";
        return ok ? ReturnToSelf(new { sel = openingId, unfix = "" })
                  : ReturnToSelf(new { sel = openingId, unfix = "true" });
    }

    public IActionResult OnPostDelete(int openingId)
    {
        if (TryRun(() => S.Opening.DeleteBatch(Me, openingId)))
            FlashInfo = "導入残高を削除しました。";
        return ReturnToSelf(new { sel = 0 });
    }

    /*================================================================
     * 明細の保存
     *==============================================================*/

    /// <summary>科目残高。</summary>
    public IActionResult OnPostSaveAccounts(int openingId,
        string[]? account, string[]? dept, string[]? debit, string[]? credit, string[]? remarks)
    {
        var lines = new List<OpeningAccountLine>();
        for (var i = 0; i < (account?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(account![i])) continue;
            lines.Add(new OpeningAccountLine
            {
                AccountCode = account[i],
                DeptCode = At(dept, i) ?? "",
                DebitAmount = Money(At(debit, i)),
                CreditAmount = Money(At(credit, i)),
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, Codes.OpeningAccount, () => S.Opening.SaveAccounts(Me, openingId, lines));
    }

    /// <summary>売掛金 / 買掛金。</summary>
    public IActionResult OnPostSavePartners(int openingId, string section,
        string[]? partner, string[]? account, string[]? dept, string[]? docNo,
        string[]? docDate, string[]? due, string[]? amount, string[]? remarks)
    {
        var target = section == Codes.OpeningAp ? Codes.OpeningAp : Codes.OpeningAr;
        var lines = new List<OpeningPartnerLine>();

        for (var i = 0; i < (partner?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(partner![i])) continue;
            lines.Add(new OpeningPartnerLine
            {
                Section = target,
                PartnerCode = partner[i],
                AccountCode = At(account, i) ?? "",
                DeptCode = At(dept, i) ?? "",
                DocumentNo = Trim(At(docNo, i)),
                DocumentDate = Day(At(docDate, i)),
                DueDate = Day(At(due, i)),
                Amount = Money(At(amount, i)),
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, target, () => S.Opening.SavePartnerLines(Me, openingId, target, lines));
    }

    /// <summary>在庫。</summary>
    public IActionResult OnPostSaveStocks(int openingId,
        string[]? product, string[]? state, string[]? store, string[]? account, string[]? dept,
        string[]? qty, string[]? cost, string[]? amount, string[]? remarks)
    {
        var lines = new List<OpeningStockLine>();
        for (var i = 0; i < (product?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(product![i])) continue;
            lines.Add(new OpeningStockLine
            {
                ProductCode = product[i],
                StockState = At(state, i) ?? Codes.StockFinished,
                StoreCode = Trim(At(store, i)),
                AccountCode = At(account, i) ?? "",
                DeptCode = At(dept, i) ?? "",
                Quantity = Money(At(qty, i)),
                UnitCost = Money(At(cost, i)),
                Amount = Money(At(amount, i)),
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, Codes.OpeningStock, () => S.Opening.SaveStocks(Me, openingId, lines));
    }

    /// <summary>手形・でんさい。</summary>
    public IActionResult OnPostSaveNotes(int openingId,
        string[]? direction, string[]? noteType, string[]? noteNo, string[]? partner,
        string[]? account, string[]? dept, string[]? issue, string[]? due,
        string[]? bank, string[]? amount, string[]? remarks)
    {
        var lines = new List<OpeningNoteLine>();
        for (var i = 0; i < (noteNo?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(noteNo![i])) continue;
            lines.Add(new OpeningNoteLine
            {
                NoteDirection = At(direction, i) == Codes.NotePay ? Codes.NotePay : Codes.NoteReceive,
                NoteType = At(noteType, i) ?? "PROMISSORY",
                NoteNo = noteNo[i].Trim(),
                PartnerCode = At(partner, i) ?? "",
                AccountCode = At(account, i) ?? "",
                DeptCode = At(dept, i) ?? "",
                IssueDate = Day(At(issue, i)),
                DueDate = Day(At(due, i)) ?? DateTime.Today,
                BankName = Trim(At(bank, i)),
                Amount = Money(At(amount, i)),
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, Codes.OpeningNote, () => S.Opening.SaveNotes(Me, openingId, lines));
    }

    /// <summary>進行中の工事。</summary>
    public IActionResult OnPostSaveProjects(int openingId,
        string[]? code, string[]? name, string[]? partner, string[]? constType, string[]? dept,
        string[]? start, string[]? end, string[]? contract, string[]? budget,
        string[]? cost, string[]? progress, string[]? billed, string[]? remarks)
    {
        var lines = new List<OpeningProjectLine>();
        for (var i = 0; i < (code?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(code![i])) continue;
            lines.Add(new OpeningProjectLine
            {
                ProjectCode = code[i].Trim(),
                ProjectName = (At(name, i) ?? "").Trim(),
                PartnerCode = Trim(At(partner, i)),
                ConstTypeCode = Trim(At(constType, i)),
                DeptCode = At(dept, i) ?? "",
                StartDate = Day(At(start, i)),
                EndDate = Day(At(end, i)),
                ContractAmount = Money(At(contract, i)),
                BudgetAmount = Money(At(budget, i)),
                CostToDate = Money(At(cost, i)),
                ProgressAmount = Money(At(progress, i)),
                BilledAmount = Money(At(billed, i)),
                AccountCode = "1310",
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, Codes.OpeningProject, () => S.Opening.SaveProjects(Me, openingId, lines));
    }

    /// <summary>仕掛の製造ロット。</summary>
    public IActionResult OnPostSaveLots(int openingId,
        string[]? lotNo, string[]? product, string[]? dept, string[]? planned, string[]? completed,
        string[]? material, string[]? labor, string[]? overhead, string[]? start, string[]? remarks)
    {
        var lines = new List<OpeningLotLine>();
        for (var i = 0; i < (lotNo?.Length ?? 0); i++)
        {
            if (string.IsNullOrWhiteSpace(lotNo![i])) continue;
            lines.Add(new OpeningLotLine
            {
                LotNo = lotNo[i].Trim(),
                ProductCode = At(product, i) ?? "",
                DeptCode = At(dept, i) ?? "",
                PlannedQty = Money(At(planned, i)),
                CompletedQty = Money(At(completed, i)),
                MaterialCost = Money(At(material, i)),
                LaborCost = Money(At(labor, i)),
                OverheadCost = Money(At(overhead, i)),
                StartDate = Day(At(start, i)),
                AccountCode = "1330",
                Remarks = Trim(At(remarks, i)),
            });
        }

        return Save(openingId, Codes.OpeningLot, () => S.Opening.SaveLots(Me, openingId, lines));
    }

    private IActionResult Save(int openingId, string tab, Action action)
    {
        if (TryRun(action)) FlashInfo = $"{Codes.OpeningSectionName(tab)} を保存しました。";
        return ReturnToSelf(new { sel = openingId, Tab = tab });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        return Check.Rows.Count == 0
            ? WarnAndReturn("出力する検算結果がありません。")
            : Csv(Check, "導入残高_検算");
    }

    private IActionResult WarnAndReturn(string message)
    {
        FlashWarn = message;
        return ReturnToSelf();
    }

    /*----------------------------------------------------------------
     * 入力の読み取り
     *--------------------------------------------------------------*/

    private static string? At(string[]? array, int index) =>
        array is not null && index < array.Length ? array[index] : null;

    private static string? Trim(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static decimal Money(string? text) =>
        decimal.TryParse((text ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static DateTime? Day(string? text) =>
        DateTime.TryParse((text ?? "").Trim(), out var d) ? d : null;
}
