using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// EDI 連携インターフェースの設定 (WinForms 版 EdiInterfaceEditForm)。
/// ファイル形式・取得方法・スケジュール・通知先と、ファイルレイアウトを 1 画面で編集する。
///
/// 取得元・移動先のフォルダは、Web サーバー (EDI を実行するサーバー) から見えるパスを文字で入力する
/// (WinForms 版の「参照」ボタン = フォルダ選択ダイアログは、ブラウザからサーバーのフォルダを選べないため置かない)。
/// データ種別・形式・スケジュールに応じた入力欄の有効/無効と、取り込み先の選択肢の組み直しは画面の JavaScript で行う。
/// </summary>
[Feature(Codes.Features.ProcEdi)]
public sealed class EdiInterfaceEditModel : KikanPageModel
{
    public sealed class FieldInput
    {
        public string? Name { get; set; }
        public string? Target { get; set; }
        public string? Col { get; set; }
        public string? Start { get; set; }
        public string? Len { get; set; }
        public string? Type { get; set; }
        public string? Format { get; set; }
        public bool Required { get; set; }
        public string? Default { get; set; }
    }

    /// <summary>編集する連携のコード (無ければ新規)。</summary>
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [BindProperty] public bool IsNew { get; set; }
    [BindProperty] public int DisplayOrder { get; set; }

    /*--- 基本 ---*/
    [BindProperty] public string? InterfaceName { get; set; }
    [BindProperty] public string DataType { get; set; } = EdiCodes.DataPurchaseOrder;
    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public bool Active { get; set; } = true;

    /*--- ファイル形式 ---*/
    [BindProperty] public string FileFormat { get; set; } = EdiCodes.FormatCsv;
    [BindProperty] public string FileEncoding { get; set; } = EdiCodes.EncodingUtf8;
    [BindProperty] public string? Delimiter { get; set; }
    [BindProperty] public string? QuoteChar { get; set; }
    [BindProperty] public bool HasHeader { get; set; } = true;
    [BindProperty] public int SkipTop { get; set; }
    [BindProperty] public int SkipBottom { get; set; }

    /*--- 取得方法 ---*/
    [BindProperty] public string SourceType { get; set; } = EdiCodes.SourceLocalFolder;
    [BindProperty] public string? SourcePath { get; set; }
    [BindProperty] public string? FilePattern { get; set; }
    [BindProperty] public string AfterAction { get; set; } = EdiCodes.AfterMove;
    [BindProperty] public string? ArchivePath { get; set; }

    /*--- スケジュール ---*/
    [BindProperty] public string ScheduleType { get; set; } = EdiCodes.ScheduleManual;
    [BindProperty] public int Interval { get; set; } = 60;
    [BindProperty] public string? DailyTime { get; set; } = "07:00";
    [BindProperty] public int RunAs { get; set; }
    [BindProperty] public bool AutoPlace { get; set; }
    [BindProperty] public bool AutoPost { get; set; }

    /*--- 通知 ---*/
    [BindProperty] public string? NotifyEmail { get; set; }
    [BindProperty] public bool NotifyOnSuccess { get; set; }

    /*--- レイアウト ---*/
    [BindProperty] public List<FieldInput> Fields { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public List<Partner> Partners { get; private set; } = new();
    public List<User> RunAsUsers { get; private set; } = new();
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    /// <summary>[設定を検証] の結果 (エラーを含むなら注意の色で出す)。</summary>
    public string? CheckResult { get; private set; }
    public bool CheckHasError { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Procurement/Edi" : ReturnUrl;

    public string PageTitle => IsNew ? "EDI 連携の登録" : $"EDI 連携の編集 - {Code}";

    public static readonly string[] DataTypes = { EdiCodes.DataPurchaseOrder, EdiCodes.DataOrderReceipt };
    public static readonly string[] Formats = { EdiCodes.FormatCsv, EdiCodes.FormatTsv, EdiCodes.FormatFixed };
    public static readonly string[] Encodings = { EdiCodes.EncodingUtf8, EdiCodes.EncodingShiftJis };
    public static readonly string[] SourceTypes = { EdiCodes.SourceLocalFolder, EdiCodes.SourceFtp, EdiCodes.SourceSftp, EdiCodes.SourceHttps };
    public static readonly string[] AfterActions = { EdiCodes.AfterMove, EdiCodes.AfterDelete, EdiCodes.AfterNone };
    public static readonly string[] ScheduleTypes = { EdiCodes.ScheduleManual, EdiCodes.ScheduleInterval, EdiCodes.ScheduleDaily };
    public static readonly string[] FieldTypes = { EdiCodes.TypeString, EdiCodes.TypeNumber, EdiCodes.TypeAmount, EdiCodes.TypeDate };

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners(activeOnly: false);
        RunAsUsers = S.Master.ListUsers().Where(u => u.IsAccountingStaff).ToList();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        EdiInterface d;
        if (string.IsNullOrEmpty(Code))
        {
            d = new EdiInterface
            {
                Direction = EdiCodes.Inbound,
                DataType = EdiCodes.DataPurchaseOrder,
                RunAsUserId = Me.UserId,
                DisplayOrder = (S.Edi.ListInterfaces(activeOnly: false).Count + 1) * 10,
            };
            IsNew = true;
        }
        else
        {
            var full = S.Edi.GetInterface(Code);
            if (full is null)
            {
                FlashWarn = "対象の連携を選択してください。";
                return Redirect(Back);
            }
            d = full;
            IsNew = false;
        }

        FromModel(d);
        return Page();
    }

    /// <summary>画面に値を入れる (WinForms 版 LoadData)。</summary>
    private void FromModel(EdiInterface d)
    {
        Code = d.InterfaceCode;
        InterfaceName = d.InterfaceName;
        Description = d.Description;
        Active = d.IsActive;
        DisplayOrder = d.DisplayOrder;

        DataType = DataTypes.Contains(d.DataType) ? d.DataType : DataTypes[0];
        PartnerCode = d.PartnerCode;

        FileFormat = Formats.Contains(d.FileFormat) ? d.FileFormat : Formats[0];
        FileEncoding = Encodings.Contains(d.FileEncoding) ? d.FileEncoding : Encodings[0];
        Delimiter = d.Delimiter;
        QuoteChar = d.QuoteChar;
        HasHeader = d.HasHeaderLine;
        SkipTop = Math.Min(100, d.SkipLines);
        SkipBottom = Math.Min(100, d.SkipFooterLines);

        SourceType = SourceTypes.Contains(d.SourceType) ? d.SourceType : SourceTypes[0];
        SourcePath = d.SourcePath;
        FilePattern = string.IsNullOrWhiteSpace(d.FilePattern) ? "*.csv" : d.FilePattern;
        AfterAction = AfterActions.Contains(d.AfterAction) ? d.AfterAction : AfterActions[0];
        ArchivePath = d.ArchivePath;

        ScheduleType = ScheduleTypes.Contains(d.ScheduleType) ? d.ScheduleType : ScheduleTypes[0];
        Interval = d.IntervalMinutes is > 0 ? Math.Min(10080, d.IntervalMinutes.Value) : 60;
        DailyTime = (d.DailyTime ?? new TimeSpan(7, 0, 0)).ToString(@"hh\:mm");

        var runAs = RunAsUsers.FirstOrDefault(u => u.UserId == d.RunAsUserId)
            ?? RunAsUsers.FirstOrDefault(u => u.UserId == Me.UserId)
            ?? RunAsUsers.FirstOrDefault();
        RunAs = runAs?.UserId ?? 0;

        AutoPlace = d.AutoPlaceOrder;
        AutoPost = d.AutoPost;
        NotifyEmail = d.NotifyEmail;
        NotifyOnSuccess = d.NotifyOnSuccess;

        // 選択肢にない取り込み先は空にしておく
        var targets = EdiCodes.Target.For(DataType).Select(t => t.Field).ToHashSet();
        Fields = d.Fields.Select(f => new FieldInput
        {
            Name = f.FieldName,
            Target = targets.Contains(f.TargetField) ? f.TargetField : null,
            Col = f.ColumnIndex is { } c ? (c + 1).ToString() : "",
            Start = f.StartPos?.ToString() ?? "",
            Len = f.FieldLength?.ToString() ?? "",
            Type = f.DataType,
            Format = f.FieldFormat ?? "",
            Required = f.IsRequired,
            Default = f.DefaultValue ?? "",
        }).ToList();

        ModelState.Clear();
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>データ種別の必須項目を、未設定のものだけ追加する (WinForms 版 AddRequiredPreset)。</summary>
    public IActionResult OnPostPreset()
    {
        LoadMasters();
        var existing = Fields.Select(f => f.Target).Where(v => !string.IsNullOrEmpty(v))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        foreach (var (field, name, required) in EdiCodes.Target.For(DataType))
        {
            if (!required || existing.Contains(field)) continue;

            Fields.Add(new FieldInput
            {
                Name = name,
                Target = field,
                Col = (Fields.Count + 1).ToString(),
                Type = GuessType(field),
                Format = GuessFormat(field),
                Required = true,
            });
            added++;
        }

        if (added == 0) ViewData["Info"] = "必須の取り込み先はすべて設定済みです。";
        ModelState.Clear();
        return Page();
    }

    private static string GuessType(string target) => target switch
    {
        EdiCodes.Target.Quantity => EdiCodes.TypeNumber,
        EdiCodes.Target.UnitPrice => EdiCodes.TypeAmount,
        EdiCodes.Target.OrderDate or EdiCodes.Target.DeliveryDate or EdiCodes.Target.ReceivedDate => EdiCodes.TypeDate,
        _ => EdiCodes.TypeString,
    };

    private static string GuessFormat(string target) =>
        GuessType(target) == EdiCodes.TypeDate ? "yyyyMMdd" : "";

    /// <summary>[設定を検証] (保存しない)。</summary>
    public IActionResult OnPostTest()
    {
        LoadMasters();
        var issues = S.Edi.Validate(Collect());

        if (issues.Count == 0)
        {
            CheckResult = "設定に問題は見つかりませんでした。";
        }
        else
        {
            CheckResult = "設定の検証\n\n" + string.Join("\n", issues.Select(i => $"[{(i.IsError ? "エラー" : "注意")}] {i.Target} : {i.Message}"));
            CheckHasError = issues.Any(i => i.IsError);
        }
        return Page();
    }

    public IActionResult OnPostSave()
    {
        LoadMasters();
        var d = Collect();
        var issues = S.Edi.Validate(d);

        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            ViewData["Error"] = "入力を確認してください\n\n" + string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}"));
            return Page();
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            return Page();
        }

        try
        {
            S.Edi.SaveInterface(Me, d, IsNew);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /// <summary>画面の入力をモデルに写す (WinForms 版 Collect)。</summary>
    private EdiInterface Collect()
    {
        var dataType = DataTypes.Contains(DataType) ? DataType : EdiCodes.DataPurchaseOrder;
        var d = new EdiInterface
        {
            InterfaceCode = Code?.Trim() ?? "",
            InterfaceName = InterfaceName?.Trim() ?? "",
            Description = Blank(Description),
            Direction = EdiCodes.Inbound,
            DataType = dataType,
            PartnerCode = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode)?.PartnerCode,
            FileFormat = Formats.Contains(FileFormat) ? FileFormat : EdiCodes.FormatCsv,
            FileEncoding = Encodings.Contains(FileEncoding) ? FileEncoding : EdiCodes.EncodingUtf8,
            Delimiter = Blank(Delimiter),
            QuoteChar = Blank(QuoteChar),
            HasHeaderLine = HasHeader,
            SkipLines = Math.Clamp(SkipTop, 0, 100),
            SkipFooterLines = Math.Clamp(SkipBottom, 0, 100),
            SourceType = SourceTypes.Contains(SourceType) ? SourceType : EdiCodes.SourceLocalFolder,
            SourcePath = SourcePath?.Trim() ?? "",
            FilePattern = FilePattern?.Trim() ?? "",
            AfterAction = AfterActions.Contains(AfterAction) ? AfterAction : EdiCodes.AfterMove,
            ArchivePath = Blank(ArchivePath),
            ScheduleType = ScheduleTypes.Contains(ScheduleType) ? ScheduleType : EdiCodes.ScheduleManual,
            RunAsUserId = RunAsUsers.FirstOrDefault(u => u.UserId == RunAs)?.UserId ?? Me.UserId,
            // 「取込後に発注確定」は発注データ、「転記まで」は検収データのときだけ有効 (WinForms 版 UpdateEnabled)
            AutoPlaceOrder = dataType == EdiCodes.DataPurchaseOrder && AutoPlace,
            AutoPost = dataType == EdiCodes.DataOrderReceipt && AutoPost,
            NotifyEmail = Blank(NotifyEmail),
            NotifyOnSuccess = NotifyOnSuccess,
            IsActive = Active,
            DisplayOrder = DisplayOrder,
        };

        if (d.ScheduleType == EdiCodes.ScheduleInterval) d.IntervalMinutes = Math.Clamp(Interval, 1, 10080);
        if (d.ScheduleType == EdiCodes.ScheduleDaily)
            d.DailyTime = TimeSpan.TryParse(DailyTime, out var t) ? new TimeSpan(t.Hours, t.Minutes, 0) : new TimeSpan(7, 0, 0);

        var fixedLength = d.IsFixedLength;
        var no = 1;
        foreach (var row in Fields)
        {
            var name = row.Name?.Trim() ?? "";
            var target = string.IsNullOrEmpty(row.Target) ? null : row.Target;
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(target)) continue;

            d.Fields.Add(new EdiField
            {
                InterfaceCode = d.InterfaceCode,
                FieldNo = no,
                FieldName = name,
                TargetField = target ?? "",
                ColumnIndex = fixedLength ? null : ParseInt(row.Col) - 1,
                StartPos = fixedLength ? ParseInt(row.Start) : null,
                FieldLength = fixedLength ? ParseInt(row.Len) : null,
                DataType = FieldTypes.Contains(row.Type) ? row.Type! : EdiCodes.TypeString,
                FieldFormat = Blank(row.Format),
                IsRequired = row.Required,
                DefaultValue = Blank(row.Default),
                DisplayOrder = no,
            });
            no++;
        }

        return d;
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    /// <summary>取り込み先の必須項目の説明 (WinForms 版 RebuildTargets の _layoutNote)。</summary>
    public static string LayoutNote(string dataType) =>
        "取り込み先 : "
        + string.Join(" / ", EdiCodes.Target.For(dataType).Where(t => t.Required).Select(t => t.Name))
        + " が必須";

    public string MailNote => S.Mail.IsConfigured
        ? "カンマ区切りで複数指定できます。"
        : $"※ メール送信が未設定のため、通知は実行ログに残るだけになります ({S.Mail.ConfigurationProblem})";

    public bool MailConfigured => S.Mail.IsConfigured;

    /// <summary>データ種別ごとの取り込み先 (画面で選択肢を組み直すのに使う)。</summary>
    public static Dictionary<string, object> TargetCatalog() => DataTypes.ToDictionary(
        dt => dt,
        dt => (object)new
        {
            note = LayoutNote(dt),
            items = EdiCodes.Target.For(dt).Select(t => new { field = t.Field, name = t.Name }).ToList(),
        });

    public FieldInput NewField() => new() { Type = EdiCodes.TypeString };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int? ParseInt(string? value) =>
        int.TryParse(value?.Trim(), out var i) ? i : null;
}

/// <summary>レイアウト 1 項目ぶんの入力欄 (_EdiField) に渡すもの。</summary>
public sealed record EdiFieldRow(EdiInterfaceEditModel Page, string Key, EdiInterfaceEditModel.FieldInput Field);
