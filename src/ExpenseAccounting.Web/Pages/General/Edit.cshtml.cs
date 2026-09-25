using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.General;

/// <summary>
/// 稟議・購買・出張などの汎用申請の作成・編集 (WinForms 版 GeneralRequestEditForm)。
/// 入力項目は申請種別マスタ (m_request_field) から組み立てる。
///
/// 新規は /General/Edit?type=種別コード、既存は /General/Edit?id=申請ID で開く。
/// 入力チェックは WinForms 版と同じ GeneralRequestService.Validate を通す。
/// </summary>
[Feature(Codes.Features.GeneralList, Codes.Features.GeneralNew)]
public sealed class EditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }

    /// <summary>新規作成するときの申請種別コード。</summary>
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }

    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime RequestDate { get; set; } = DateTime.Today;
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public decimal Amount { get; set; }
    [BindProperty] public string? Body { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    /// <summary>種別ごとの入力項目の値 (FieldNo → 入力値)。</summary>
    [BindProperty] public Dictionary<int, string?> Values { get; set; } = new();

    /// <summary>読み込んだときの行バージョン (同時更新の検出に使う。WinForms 版がフォームに持っている値と同じ)。</summary>
    [BindProperty] public string? RowVersion { get; set; }

    [BindProperty] public List<IFormFile> EvidenceFiles { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public GeneralRequest Req { get; private set; } = new();
    public RequestType Kind { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<ValidationIssue> Issues { get; private set; } = new();
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/General" : ReturnUrl;

    /// <summary>証憑を追加・登録解除させないか (編集できない状態の申請)。</summary>
    public bool EvidenceReadOnly => !Req.IsEditable && Req.RequestId != 0;

    public IActionResult OnGet()
    {
        if (!Load(out var result)) return result!;
        FromModel();
        Revalidate();
        return Page();
    }

    /// <summary>入力チェック (保存しない)。</summary>
    public IActionResult OnPostCheck()
    {
        if (!Load(out var result)) return result!;
        ApplyToModel();
        Revalidate();

        var errors = Issues.Count(i => i.IsError);
        if (errors == 0) ViewData["Info"] = "入力内容に問題はありません。";
        else ViewData["Error"] = $"エラーが {errors} 件あります。修正しないと申請できません。";
        FromModel();
        return Page();
    }

    public IActionResult OnPostSave() => Save(submit: false);

    public IActionResult OnPostSubmit() => Save(submit: true);

    private IActionResult Save(bool submit)
    {
        if (!Load(out var result)) return result!;
        ApplyToModel();
        Revalidate();

        if (string.IsNullOrWhiteSpace(Req.Title))
        {
            ViewData["Error"] = "件名を入力してください。";
            FromModel();
            return Page();
        }

        if (submit)
        {
            var errors = Issues.Where(i => i.IsError).ToList();
            if (errors.Count > 0)
            {
                ViewData["Error"] = "次の内容を修正してください。\n\n" +
                    string.Join("\n", errors.Select(e => $"・{e.Target} : {e.Message}"));
                FromModel();
                return Page();
            }

            /* 警告は内容を見せて確かめてから申請する (WinForms 版の「このまま申請しますか?」と同じ) */
            var warns = Issues.Where(i => !i.IsError).ToList();
            if (warns.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warns;
                FromModel();
                return Page();
            }
        }

        try
        {
            var id = S.General.Save(Me, Req);
            var failures = RegisterEvidence(id);
            if (submit) S.General.Submit(Me, id);

            var saved = S.General.Get(id);
            FlashInfo = submit
                ? $"申請しました。\n申請番号 : {saved?.RequestNo}"
                : $"下書きを保存しました。\n申請番号 : {saved?.RequestNo}";
            if (failures.Count > 0)
                FlashWarn = "一部の証憑を登録できませんでした。\n\n" + string.Join("\n", failures);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            FromModel();
            return Page();
        }

        return Redirect(Back);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    /// <summary>申請と申請種別を読む。編集できない申請なら戻り先へ返す (WinForms 版の一覧の [編集] と同じ判定)。</summary>
    private bool Load(out IActionResult? result)
    {
        result = null;
        Departments = S.Master.ListDepartments();
        var user = Me;

        if (Id > 0)
        {
            var r = S.General.Get(Id);
            if (r is null)
            {
                FlashError = "対象の申請が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            if (!r.IsEditable)
            {
                FlashWarn = $"ステータスが「{r.StatusName}」の申請は編集できません。";
                result = Redirect(Back);
                return false;
            }
            if (r.ApplicantUserId != user.UserId && !user.IsAdmin)
            {
                FlashWarn = "他の利用者の申請は編集できません。";
                result = Redirect(Back);
                return false;
            }

            var type = S.General.GetType(r.RequestTypeCode);
            if (type is null)
            {
                FlashError = "申請種別が見つかりません。";
                result = Redirect(Back);
                return false;
            }

            /* 画面を開いたときの行バージョンで保存する (その間にほかの人が更新していれば保存時に弾かれる) */
            if (Request.Method == "POST" && !string.IsNullOrEmpty(RowVersion))
            {
                try { r.RowVer = Convert.FromBase64String(RowVersion); } catch (FormatException) { }
            }

            Req = r;
            Kind = type;
        }
        else
        {
            var type = string.IsNullOrEmpty(Type) ? null : S.General.GetType(Type);
            if (type is null)
            {
                FlashWarn = "申請種別を選択してください。";
                result = Redirect($"/General/New?returnUrl={Uri.EscapeDataString(Back)}");
                return false;
            }

            Kind = type;
            Req = new GeneralRequest
            {
                RequestTypeCode = type.RequestTypeCode,
                TypeName = type.TypeName,
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
            };
        }

        return true;
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadValues)。</summary>
    private void FromModel()
    {
        var r = Req;
        Id = r.RequestId;
        Type = r.RequestTypeCode;
        RequestDate = r.RequestDate == default ? DateTime.Today : r.RequestDate;
        Title = r.Title;
        Body = r.Body ?? "";
        Remarks = r.Remarks ?? "";
        Amount = Math.Min(999_999_999m, Math.Max(0m, r.Amount));
        DeptCode = Departments.Any(d => d.DeptCode == r.DeptCode) ? r.DeptCode : Departments.FirstOrDefault()?.DeptCode;
        RowVersion = r.RowVer is null ? null : Convert.ToBase64String(r.RowVer);

        Values = new Dictionary<int, string?>();
        foreach (var f in Kind.Fields)
        {
            r.Values.TryGetValue(f.FieldNo, out var value);
            Values[f.FieldNo] = DisplayValue(f, value);
        }

        /* 入力し直した値を画面に出すため、POST の値よりモデルの値を優先させる */
        ModelState.Clear();
    }

    /// <summary>
    /// 保存値 → 入力欄に出す値。WinForms 版の SetControlValue と同じく、
    /// 日付・数値は読めなければ既定 (今日・0)、選択肢に無い値は空欄にする。
    /// </summary>
    private static string? DisplayValue(RequestField f, string? value)
    {
        switch (f.FieldType)
        {
            case FieldTypes.Date:
                return (DateTime.TryParse(value, out var d) ? d : DateTime.Today).ToString("yyyy-MM-dd");
            case FieldTypes.Number:
            case FieldTypes.Amount:
                var max = 999_999_999m;
                return decimal.TryParse((value ?? "").Replace(",", ""), out var v)
                    ? Math.Clamp(v, 0m, max).ToString("0.##", CultureInfo.InvariantCulture)
                    : "0";
            case FieldTypes.Choice:
                return f.ChoiceList.Contains(value ?? "") ? value : "";
            default:
                return value ?? "";
        }
    }

    /// <summary>入力欄の値 → 保存値。WinForms 版の GetControlValue と同じ書式にする。</summary>
    private static string? StoredValue(RequestField f, string? input)
    {
        switch (f.FieldType)
        {
            case FieldTypes.Date:
                return (DateTime.TryParse(input, out var d) ? d : DateTime.Today).ToString("yyyy/MM/dd");
            case FieldTypes.Number:
            {
                var v = decimal.TryParse((input ?? "").Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : 0m;
                v = Math.Round(Math.Clamp(v, 0m, 999_999_999m), 1, MidpointRounding.AwayFromZero);   // 小数 1 桁 (NumericUpDown.DecimalPlaces = 1)
                return v.ToString("0.##");
            }
            case FieldTypes.Amount:
            {
                var v = decimal.TryParse((input ?? "").Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : 0m;
                v = Math.Round(Math.Clamp(v, 0m, 999_999_999m), 0, MidpointRounding.AwayFromZero);   // 円単位 (Ui.Money)
                return v.ToString("0.##");
            }
            case FieldTypes.Choice:
                return f.ChoiceList.Contains(input ?? "") ? input : "";
            default:
                return input ?? "";
        }
    }

    /// <summary>画面の入力欄 → モデル (WinForms 版 ApplyToModel)。</summary>
    private void ApplyToModel()
    {
        var r = Req;
        var dept = Departments.FirstOrDefault(d => d.DeptCode == DeptCode);

        r.RequestDate = RequestDate.Date;
        r.Title = Title?.Trim() ?? "";
        r.DeptCode = dept?.DeptCode ?? Me.DeptCode;
        r.DeptName = dept?.DeptName;
        r.Amount = Kind.HasAmount ? Math.Round(Math.Clamp(Amount, 0m, 999_999_999m), 0, MidpointRounding.AwayFromZero) : 0m;
        r.Body = string.IsNullOrWhiteSpace(Body) ? null : Body.Trim();
        r.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

        r.Values.Clear();
        foreach (var f in Kind.Fields)
        {
            Values.TryGetValue(f.FieldNo, out var input);
            r.Values[f.FieldNo] = StoredValue(f, input);
        }
    }

    private void Revalidate()
    {
        try
        {
            Issues = S.General.Validate(Req, Kind);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Issues = new();
        }
    }

    /// <summary>添付した証憑を、保存した申請に登録する (WinForms 版 EvidencePanel.CommitPending)。</summary>
    private List<string> RegisterEvidence(int requestId)
    {
        var failures = new List<string>();
        foreach (var f in EvidenceFiles.Where(f => f.Length > 0))
        {
            try
            {
                EvidenceUpload.Register(S, Me, EvidenceSource.GeneralRequest, requestId, f, null);
            }
            catch (Exception ex)
            {
                failures.Add($"{f.FileName} : {Describe(ex)}");
            }
        }
        return failures;
    }

    /// <summary>[申請する] の確認文 (警告が無いとき)。</summary>
    public string SubmitConfirmText =>
        $"この内容で申請しますか?\n\n{Kind.TypeName}\n件名 : {Title}" +
        (Kind.HasAmount ? $"\n{Kind.AmountCaption} : {Amount:N0} 円" : "");
}
