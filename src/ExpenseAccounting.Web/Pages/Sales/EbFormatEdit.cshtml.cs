using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 取込形式 1 つの編集 (WinForms 版 EbFormatEditForm)。
///
/// 上にファイルの読み方、下に項目の一覧を置く。
/// 固定長なら「開始位置 + 長さ」、CSV なら「列の位置」を入れる。
///
///   ?code=     既存の形式を編集
///   ?copyFrom= 既存の形式を写して新規 (WinForms 版の [複製])
///   どちらも無し 新規作成 (勘定日・取引金額・振込依頼人名の 3 項目を入れて始める)
/// </summary>
/// <summary>項目 1 行を描く部分ビュー (_EbField) に渡すもの。</summary>
public sealed record EbFieldRow(string Key, EbFormatEditModel.FieldInput Field);

[Feature(Codes.Features.ArEbFormat)]
public sealed class EbFormatEditModel : KikanPageModel
{
    public sealed class FieldInput
    {
        public string? Record { get; set; }
        public string? Name { get; set; }
        public string? Target { get; set; }
        public string? Column { get; set; }
        public string? Start { get; set; }
        public string? Length { get; set; }
        public string? Type { get; set; }
        public string? Format { get; set; }
        public bool Required { get; set; }
    }

    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? CopyFrom { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? FormatCode { get; set; }
    [BindProperty] public string? FormatName { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string? FileFormat { get; set; }
    [BindProperty] public string? FileEncoding { get; set; }
    [BindProperty] public string? LengthUnit { get; set; }
    [BindProperty] public string? Delimiter { get; set; }
    [BindProperty] public bool HasHeaderLine { get; set; }
    [BindProperty] public int SkipLines { get; set; }
    [BindProperty] public int SkipFooterLines { get; set; }
    [BindProperty] public int RecordTypePos { get; set; }
    [BindProperty] public int RecordTypeLen { get; set; }
    [BindProperty] public string? DataRecordValue { get; set; }
    [BindProperty] public string? HeaderRecordValue { get; set; }
    [BindProperty] public string? DateFormat { get; set; }
    [BindProperty] public int CenturyPivot { get; set; }
    [BindProperty] public string? DepositValue { get; set; }
    [BindProperty] public string? WithdrawValue { get; set; }
    [BindProperty] public string? DepositAccountCode { get; set; }
    [BindProperty] public bool IsDefault { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;
    [BindProperty] public List<FieldInput> Fields { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public List<Account> Accounts { get; private set; } = new();

    /// <summary>[確かめる] の結果。null はまだ確かめていない。</summary>
    public List<ValidationIssue>? CheckResult { get; private set; }

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public bool IsNew => string.IsNullOrEmpty(Code);

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/EbFormat" : ReturnUrl;

    public string PageTitle => IsNew ? "取込形式の新規作成" : $"取込形式の編集 - {FormatName}";

    /*================================================================
     * 読み込み
     *==============================================================*/

    /// <summary>元になる形式。編集なら既存、複製なら写し、新規なら 3 項目の雛形。</summary>
    private EbFormat? Source()
    {
        if (!IsNew)
            return S.EbImport.ListFormats(activeOnly: false).FirstOrDefault(f => f.FormatCode == Code)?.Clone();

        if (!string.IsNullOrEmpty(CopyFrom))
        {
            var selected = S.EbImport.ListFormats(activeOnly: false).FirstOrDefault(f => f.FormatCode == CopyFrom);
            if (selected is null) return null;

            var copy = selected.Clone();
            copy.FormatCode = "";
            copy.FormatName = selected.FormatName + " の写し";
            copy.IsDefault = false;
            return copy;
        }

        return new EbFormat
        {
            FormatName = "新しい形式",
            Fields = new List<EbField>
            {
                new() { RecordType = EbCodes.RecordData, FieldName = "勘定日", TargetField = EbCodes.ValueDate, DataType = EbCodes.TypeDate, ColumnIndex = 0, StartPos = 1, FieldLength = 8, DisplayOrder = 10 },
                new() { RecordType = EbCodes.RecordData, FieldName = "取引金額", TargetField = EbCodes.Amount, DataType = EbCodes.TypeAmount, ColumnIndex = 1, StartPos = 9, FieldLength = 12, DisplayOrder = 20 },
                new() { RecordType = EbCodes.RecordData, FieldName = "振込依頼人名", TargetField = EbCodes.PayerName, DataType = EbCodes.TypeKana, ColumnIndex = 2, StartPos = 21, FieldLength = 48, DisplayOrder = 30 },
            },
        };
    }

    public IActionResult OnGet()
    {
        Accounts = S.Master.ListAccounts();

        var format = Source();
        if (format is null)
        {
            FlashWarn = "形式を選んでください。";
            return Redirect(Back);
        }

        FromModel(format);
        return Page();
    }

    private void FromModel(EbFormat f)
    {
        FormatCode = f.FormatCode;
        FormatName = f.FormatName;
        Description = f.Description ?? "";
        FileFormat = EbCodes.FileFormats.Contains(f.FileFormat) ? f.FileFormat : EbCodes.FileFormats[0];
        FileEncoding = f.FileEncoding is "SHIFT_JIS" or "UTF-8" ? f.FileEncoding : "SHIFT_JIS";
        LengthUnit = EbCodes.LengthUnits.Contains(f.LengthUnit) ? f.LengthUnit : EbCodes.LengthUnits[0];
        Delimiter = f.Delimiter ?? "";
        HasHeaderLine = f.HasHeaderLine;
        SkipLines = Math.Clamp(f.SkipLines, 0, 20);
        SkipFooterLines = Math.Clamp(f.SkipFooterLines, 0, 20);

        RecordTypePos = Math.Clamp(f.RecordTypePos ?? 0, 0, 500);
        RecordTypeLen = Math.Clamp(f.RecordTypeLen ?? 0, 0, 10);
        DataRecordValue = f.DataRecordValue ?? "";
        HeaderRecordValue = f.HeaderRecordValue ?? "";

        DateFormat = f.DateFormat;
        CenturyPivot = Math.Clamp(f.CenturyPivot, 0, 99);
        DepositValue = f.DepositValue ?? "";
        WithdrawValue = f.WithdrawValue ?? "";
        DepositAccountCode = Accounts.Any(a => a.AccountCode == f.DepositAccountCode) ? f.DepositAccountCode : "";

        IsDefault = f.IsDefault;
        IsActive = f.IsActive;

        Fields = f.Fields.OrderBy(x => x.RecordType).ThenBy(x => x.DisplayOrder).ThenBy(x => x.FieldNo)
            .Select(x => new FieldInput
            {
                Record = x.RecordType,
                Name = x.FieldName,
                Target = x.TargetField,
                Column = x.ColumnIndex?.ToString() ?? "",
                Start = x.StartPos?.ToString() ?? "",
                Length = x.FieldLength?.ToString() ?? "",
                Type = x.DataType,
                Format = x.FieldFormat ?? "",
                Required = x.IsRequired,
            }).ToList();
    }

    /*================================================================
     * 画面 → 形式
     *==============================================================*/

    /// <summary>画面の内容から形式を組み立てる (WinForms 版 Collect)。</summary>
    private EbFormat Collect(EbFormat source)
    {
        var format = source.Clone();

        format.FormatCode = IsNew ? (FormatCode ?? "").Trim() : Code!;
        format.FormatName = (FormatName ?? "").Trim();
        format.Description = (Description ?? "").Trim();
        format.FileFormat = EbCodes.FileFormats.Contains(FileFormat) ? FileFormat! : EbCodes.FileFormats[0];
        format.FileEncoding = string.IsNullOrEmpty(FileEncoding) ? "SHIFT_JIS" : FileEncoding;
        format.LengthUnit = EbCodes.LengthUnits.Contains(LengthUnit) ? LengthUnit! : EbCodes.LengthUnits[0];
        format.Delimiter = Blank(Delimiter);
        format.HasHeaderLine = HasHeaderLine;
        format.SkipLines = Math.Clamp(SkipLines, 0, 20);
        format.SkipFooterLines = Math.Clamp(SkipFooterLines, 0, 20);

        var pos = Math.Clamp(RecordTypePos, 0, 500);
        var len = Math.Clamp(RecordTypeLen, 0, 10);
        format.RecordTypePos = pos == 0 ? null : pos;
        format.RecordTypeLen = len == 0 ? null : len;
        format.DataRecordValue = Blank(DataRecordValue);
        format.HeaderRecordValue = Blank(HeaderRecordValue);

        format.DateFormat = string.IsNullOrWhiteSpace(DateFormat) ? "yyyyMMdd" : DateFormat.Trim();
        format.CenturyPivot = Math.Clamp(CenturyPivot, 0, 99);
        format.DepositValue = Blank(DepositValue);
        format.WithdrawValue = Blank(WithdrawValue);
        format.DepositAccountCode = Accounts.FirstOrDefault(a => a.AccountCode == DepositAccountCode)?.AccountCode;

        format.IsDefault = IsDefault;
        format.IsActive = IsActive;

        format.Fields.Clear();
        var no = 0;
        foreach (var row in Fields)
        {
            no++;
            var recordType = EbCodes.RecordTypes.Contains(row.Record) ? row.Record! : EbCodes.RecordData;

            var targets = EbCodes.TargetsFor(recordType);
            var target = targets.FirstOrDefault(t => t.Key == row.Target).Key
                         ?? targets.FirstOrDefault().Key ?? EbCodes.Remarks;

            format.Fields.Add(new EbField
            {
                FormatCode = format.FormatCode,
                FieldNo = no,
                RecordType = recordType,
                FieldName = row.Name ?? EbCodes.TargetName(target),
                TargetField = target,
                ColumnIndex = ToInt(row.Column),
                StartPos = ToInt(row.Start),
                FieldLength = ToInt(row.Length),
                DataType = EbCodes.DataTypes.Contains(row.Type) ? row.Type! : EbCodes.TypeString,
                FieldFormat = Blank(row.Format),
                IsRequired = row.Required,
                DisplayOrder = no * 10,
            });
        }

        return format;
    }

    private static int? ToInt(string? value) => int.TryParse(value, out var n) ? n : null;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>POST の前処理。元の形式を読み直す。</summary>
    private bool Prepare(out EbFormat source, out IActionResult? result)
    {
        result = null;
        Accounts = S.Master.ListAccounts();
        Fields ??= new List<FieldInput>();

        source = Source()!;
        if (source is null)
        {
            FlashWarn = "形式を選んでください。";
            result = Redirect(Back);
            return false;
        }
        return true;
    }

    /*================================================================
     * 確かめる・保存
     *==============================================================*/

    /// <summary>保存せずに、設定のおかしいところだけ見る。</summary>
    public IActionResult OnPostCheck()
    {
        if (!Prepare(out var source, out var r)) return r!;

        try
        {
            CheckResult = S.EbImport.ValidateFormat(Collect(source));
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var source, out var r)) return r!;

        try
        {
            var format = Collect(source);

            /* 注意だけなら、内容を見せたうえで進めるか聞く */
            var issues = S.EbImport.ValidateFormat(format);
            var warnings = issues.Where(i => !i.IsError).ToList();

            if (!issues.Any(i => i.IsError) && warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.EbImport.SaveFormat(Me, format);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "取込形式を保存しました。";
        return Redirect(Back);
    }
}
