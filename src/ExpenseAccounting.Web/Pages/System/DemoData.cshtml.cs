using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.SystemPages;

/// <summary>
/// デモデータ切替 (WinForms 版 DemoDataView + DemoClearForm)。
///
/// できることは 2 つ。
///   ・建設業 29 業種から選んで、その業種のデモに入れ替える
///   ・伝票データを全部消して、本番として使い始める状態にする
///
/// 消す操作は取り返しがつかないので、
///   1. 何がどれだけ消えるかを先に一覧で見せる
///   2. 決められた語を入力させる
/// の 2 段にしてある。確認のダイアログだけでは、押し慣れた人ほど素通りする。
///
/// マスタ (科目・部門・取引先・商品・利用者) は消さない。
/// 消してしまうと、次にデモを入れることも本番を始めることもできなくなる。
/// </summary>
[Feature(Codes.Features.SysDemoData)]
public sealed class DemoDataModel : KikanPageModel
{
    /// <summary>選んでいる業種。</summary>
    [BindProperty(SupportsGet = true, Name = "sel")] public string? Sel { get; set; }

    /// <summary>消す前の確認を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "clear")] public bool ShowClear { get; set; }

    public GridModel Types { get; } = new() { MaxHeight = 420 };
    public GridModel Counts { get; } = new("counts") { Selectable = false, MaxHeight = 420 };
    public GridModel History { get; } = new("history") { Selectable = false };

    public DemoState State { get; private set; } = new();
    public List<(ConstructionDemoPreset Preset, bool HasMaster)> Presets { get; private set; } = new();
    public ConstructionDemoPreset? Selected { get; private set; }

    public string ClearKeyword { get; private set; } = "削除";
    public bool CanSwitch => Me.IsAdmin;

    public void OnGet() => Load();

    private void Load()
    {
        State = TryGet(() => S.DemoData.GetState()) ?? new DemoState();
        Presets = TryGet(() => S.DemoData.ListConstructionTypes())
                  ?? new List<(ConstructionDemoPreset, bool)>();

        ClearKeyword = TryGet(() => S.Master.LoadConfig()) is { } config
            && config.TryGetValue(Codes.CfgDemoClearKeyword, out var k) && k.Length > 0 ? k : "削除";

        FillTypes();
        FillCounts();
        FillHistory();
    }

    private void FillTypes()
    {
        Types.Col("Code", "業種", 60).Col("Name", "業種名", 220)
             .Num("Projects", "工事", 60, "#,##0").Money("Contract", "受注金額の合計", 150)
             .Col("Sample", "作る工事の例", 320).Col("Master", "マスタ", 80);

        foreach (var (preset, hasMaster) in Presets)
        {
            var row = Types.Add(preset.ConstTypeCode,
                preset.ConstTypeCode, preset.ConstTypeName, preset.Projects.Length,
                preset.TotalContract,
                string.Join(" / ", preset.Projects.Take(2).Select(p => p.Name)),
                hasMaster ? "あり" : "なし");
            row.Label = preset.ConstTypeName;

            // マスタに無い業種はデモを入れられない
            if (!hasMaster) row.Css("Master", "text-danger");
            if (preset.ConstTypeCode == State.ConstTypeCode) row.RowClass = "row-current";
        }

        Selected = Presets.FirstOrDefault(p => p.Preset.ConstTypeCode == Sel).Preset
                   ?? Presets.FirstOrDefault(p => p.Preset.ConstTypeCode == State.ConstTypeCode).Preset;
        if (Selected is not null) Types.SelectedKey = Selected.ConstTypeCode;
    }

    private void FillCounts()
    {
        Counts.Col("Feature", "機能", 220).Col("Table", "テーブル", 200).Num("Rows", "行数", 110, "#,##0");

        foreach (var c in State.Counts.Where(c => c.RowCount > 0))
            Counts.Add(null, c.FeatureName, c.TableName, c.RowCount);
    }

    private void FillHistory()
    {
        History.Date("At", "日時", 140).Col("Action", "操作", 70).Col("Mode", "内容", 160)
               .Col("Type", "業種", 180)
               .Num("Deleted", "削除", 100, "#,##0").Num("Inserted", "投入", 100, "#,##0")
               .Col("Note", "メモ", 260).Col("User", "実施者", 110);

        foreach (var h in TryGet(() => S.DemoData.ListHistory()) ?? new List<DemoHistory>())
        {
            var row = History.Add(null, h.AppliedAt, h.ActionName, h.ModeName, h.ConstTypeName ?? "",
                h.DeletedRows, h.InsertedRows, h.Note ?? "", h.AppliedByName ?? "");
            if (h.Action == Codes.DemoActionClear) row.Css("Action", "text-danger");
        }
    }

    /*================================================================
     * 切替
     *==============================================================*/

    /// <summary>選んだ業種のデモに入れ替える。</summary>
    public IActionResult OnPostApply(string? id, string? note)
    {
        if (string.IsNullOrEmpty(id))
        {
            FlashWarn = "業種を選んでください。";
            return ReturnToSelf();
        }

        DemoSwitchResult? result = null;
        var ok = TryRun(() => result = S.DemoData.ApplyConstruction(Me, id, Trim(note)));

        if (ok) FlashInfo = Describe(result!, $"「{result!.ConstTypeName}」のデモに入れ替えました。");
        return ReturnToSelf(new { sel = id });
    }

    /// <summary>伝票データを全部消す。</summary>
    public IActionResult OnPostClear(string? confirmation, string? note, bool clearAuditLog)
    {
        DemoSwitchResult? result = null;
        var ok = TryRun(() => result = S.DemoData.Clear(Me, confirmation ?? "", Trim(note), clearAuditLog));

        if (ok)
            FlashInfo = Describe(result!, "伝票データを消しました。本番として使い始められます。");

        return ok ? ReturnToSelf(new { clear = "" }) : ReturnToSelf(new { clear = "true" });
    }

    private static string Describe(DemoSwitchResult result, string title)
    {
        var text = title + "\n" + result.Summary;

        if (result.Created.Count > 0)
            text += "\n\n作ったもの\n" + string.Join("\n", result.Created.Take(10));

        if (result.Warnings.Count > 0)
            text += "\n\n注意\n" + string.Join("\n", result.Warnings.Take(10));

        return text;
    }

    private static string? Trim(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
