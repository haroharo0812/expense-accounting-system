using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// EB データ形式設定 (WinForms 版 EbFormatView)。
///
/// 銀行ごとにファイルの並びが違うので、位置と長さを画面から決められるようにする。
/// 既定として全銀 200 バイト固定長と、一般的な CSV の 2 つを入れてある。
/// 1 形式の編集 (WinForms 版 EbFormatEditForm) は /Sales/EbFormatEdit で行う。
/// </summary>
[Feature(Codes.Features.ArEbFormat)]
public sealed class EbFormatModel : KikanPageModel
{
    public List<EbFormat> Rows { get; private set; } = new();
    public GridModel Grid { get; } = new();
    public string Summary { get; private set; } = "";

    public void OnGet()
    {
        Rows = S.EbImport.ListFormats(activeOnly: false);

        Grid.Col("FormatCode", "形式コード", 120).Col("FormatName", "形式名", 240)
            .Col("FileFormat", "ファイルの形", 100).Col("Encoding", "文字コード", 110)
            .Col("Unit", "桁の数え方", 90).Col("Fields", "項目数", 70, rightAlign: true)
            .Col("DateFormat", "日付の書式", 110)
            // 50 だと見出しが折り返して切れるので、2 文字が 1 行で入る幅にする
            .Col("IsDefault", "既定", 64).Col("IsActive", "使用", 64)
            .Col("Description", "説明", 320);

        foreach (var f in Rows)
        {
            var row = Grid.Add(f.FormatCode,
                f.FormatCode, f.FormatName,
                EbCodes.FileFormatName(f.FileFormat), f.FileEncoding,
                f.IsFixedLength ? EbCodes.LengthUnitName(f.LengthUnit) : "—",
                f.Fields.Count, f.DateFormat,
                f.IsDefault ? "○" : "", f.IsActive ? "○" : "",
                f.Description);
            row.Label = f.FormatName;
            row.Href = $"/Sales/EbFormatEdit?code={Uri.EscapeDataString(f.FormatCode)}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
        }

        Summary = $"{Rows.Count} 形式　既定 : " + (Rows.FirstOrDefault(f => f.IsDefault)?.FormatName ?? "(未設定)");
    }

    public IActionResult OnPostDelete(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            FlashWarn = "形式を選んでください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.EbImport.DeleteFormat(Me, id))) FlashInfo = "形式を削除しました。";
        return ReturnToSelf();
    }
}
