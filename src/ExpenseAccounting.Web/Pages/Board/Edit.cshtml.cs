using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Board;

/// <summary>
/// 掲示の作成・編集 (WinForms 版 BulletinEditForm)。宛先は複数指定できる。
/// 宛先の行は「種別 (全社・部門・ロール・個人)」と「宛先」を選び、説明は画面で自動で出す。
/// </summary>
[Feature(Codes.Features.Board)]
public sealed class EditModel : KikanPageModel
{
    public sealed class TargetInput
    {
        /// <summary>種別の表示名 (全社 / 部門 / ロール / 個人)。WinForms 版のコンボの値と同じ。</summary>
        public string? Type { get; set; }

        /// <summary>宛先 ("部門:D100 営業部" / "ロール:MANAGER 部門長" / "個人:12 山田太郎")。</summary>
        public string? Key { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public string Category { get; set; } = Codes.BoardNotice;
    [BindProperty] public string Importance { get; set; } = Codes.ImpNormal;
    [BindProperty] public DateTime PublishFrom { get; set; } = DateTime.Today;
    [BindProperty] public DateTime PublishTo { get; set; } = DateTime.Today.AddMonths(1);
    [BindProperty] public bool NoEnd { get; set; }
    [BindProperty] public bool IsPinned { get; set; }
    [BindProperty] public bool RequiresAck { get; set; }
    [BindProperty] public List<TargetInput> Targets { get; set; } = new();
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Bulletin B { get; private set; } = new();
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    /// <summary>「保存して公開」で警告の確認に来たか (確認後も公開まで行う)。</summary>
    public bool PendingPublish { get; private set; }

    public static readonly string[] CategoryChoices =
        { Codes.BoardNotice, Codes.BoardRule, Codes.BoardSystem, Codes.BoardEvent, Codes.BoardOther };

    public static readonly string[] ImportanceChoices = { Codes.ImpNormal, Codes.ImpHigh, Codes.ImpUrgent };

    public static readonly string[] TypeChoices = { "全社", "部門", "ロール", "個人" };

    /// <summary>宛先の候補 (部門・ロール・利用者をまとめて並べる。WinForms 版と同じ)。</summary>
    public List<string> KeyChoices { get; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Board" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!Load(out var result)) return result!;
        FromModel();
        return Page();
    }

    public IActionResult OnPostSave() => Save(publish: false);

    public IActionResult OnPostSavePublish() => Save(publish: true);

    private IActionResult Save(bool publish)
    {
        if (!Load(out var result)) return result!;
        var b = B;

        b.Title = Title?.Trim() ?? "";
        b.Body = Body?.Trim() ?? "";
        b.Category = CategoryChoices.Contains(Category) ? Category : Codes.BoardNotice;
        b.Importance = ImportanceChoices.Contains(Importance) ? Importance : Codes.ImpNormal;
        b.PublishFrom = PublishFrom.Date;
        b.PublishTo = NoEnd ? null : PublishTo.Date;
        b.IsPinned = IsPinned;
        b.RequiresAck = RequiresAck;
        b.Targets = CollectTargets();

        List<ValidationIssue> issues;
        try
        {
            issues = S.Bulletin.Validate(b);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        if (issues.Any(i => i.IsError))
        {
            ViewData["Error"] = string.Join("\n", issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
            return Page();
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            PendingPublish = publish;
            return Page();
        }

        try
        {
            var id = S.Bulletin.Save(Me, b);
            if (publish) S.Bulletin.Publish(Me, id);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private bool Load(out IActionResult? result)
    {
        result = null;

        KeyChoices.Add("");
        foreach (var d in S.Master.ListDepartments())
            KeyChoices.Add($"部門:{d.DeptCode} {d.DeptName}");
        foreach (var role in new[] { Codes.RoleEmployee, Codes.RoleManager, Codes.RoleAccounting, Codes.RoleExecutive, Codes.RoleAdmin })
            KeyChoices.Add($"ロール:{role} {Codes.RoleName(role)}");
        foreach (var u in S.Master.ListUsers())
            KeyChoices.Add($"個人:{u.UserId} {u.UserName}");

        if (Id > 0)
        {
            var b = S.Bulletin.Get(Me, Id);
            if (b is null)
            {
                FlashWarn = "掲示が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            if (Request.Method == "POST" && !string.IsNullOrEmpty(RowVersion))
            {
                try { b.RowVer = Convert.FromBase64String(RowVersion); } catch (FormatException) { }
            }
            B = b;
        }
        else
        {
            B = BulletinService.CreateNew();
        }
        return true;
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadBulletin)。</summary>
    private void FromModel()
    {
        var b = B;
        Id = b.BulletinId;
        Title = b.Title;
        Body = b.Body;
        Category = CategoryChoices.Contains(b.Category) ? b.Category : CategoryChoices[0];
        Importance = ImportanceChoices.Contains(b.Importance) ? b.Importance : ImportanceChoices[0];
        PublishFrom = b.PublishFrom;
        NoEnd = b.PublishTo is null;
        PublishTo = b.PublishTo ?? DateTime.Today.AddMonths(1);
        IsPinned = b.IsPinned;
        RequiresAck = b.RequiresAck;
        RowVersion = b.RowVer is null ? null : Convert.ToBase64String(b.RowVer);

        Targets = b.Targets.Select(t => new TargetInput
        {
            Type = Codes.TargetTypeName(t.TargetType),
            Key = t.TargetType switch
            {
                Codes.TargetAll => "",
                Codes.TargetDept => $"部門:{t.TargetKey} {t.TargetName}",
                Codes.TargetRole => $"ロール:{t.TargetKey} {t.TargetName}",
                _ => $"個人:{t.TargetKey} {t.TargetName}",
            },
        }).ToList();

        ModelState.Clear();
    }

    /// <summary>宛先の行 → 宛先 (WinForms 版 CollectTargets と同じ読み方)。</summary>
    private List<BulletinTarget> CollectTargets()
    {
        var list = new List<BulletinTarget>();

        foreach (var r in Targets)
        {
            var type = r.Type;
            if (string.IsNullOrWhiteSpace(type)) continue;

            if (type == "全社")
            {
                list.Add(new BulletinTarget { TargetType = Codes.TargetAll });
                continue;
            }

            var display = r.Key;
            if (string.IsNullOrWhiteSpace(display) || !display.Contains(':')) continue;

            var body = display[(display.IndexOf(':') + 1)..];
            var key = body.Split(' ')[0];

            list.Add(new BulletinTarget
            {
                TargetType = type switch
                {
                    "部門" => Codes.TargetDept,
                    "ロール" => Codes.TargetRole,
                    _ => Codes.TargetUser,
                },
                TargetKey = key,
            });
        }

        return list;
    }

    /// <summary>宛先の説明欄 (WinForms 版 UpdateTargetNote と同じ文言)。</summary>
    public static string Note(string? type, string? key) => type switch
    {
        "全社" => "全利用者に届きます",
        "部門" => string.IsNullOrWhiteSpace(key) ? "部門を選んでください" : $"{key} に所属する人",
        "ロール" => string.IsNullOrWhiteSpace(key) ? "ロールを選んでください" : $"{key} の人",
        "個人" => string.IsNullOrWhiteSpace(key) ? "利用者を選んでください" : key,
        _ => "",
    };
}

/// <summary>_TargetRow (宛先の 1 行) に渡すもの。</summary>
public sealed record TargetRow(string Key, EditModel.TargetInput Input, IReadOnlyList<string> Choices);
