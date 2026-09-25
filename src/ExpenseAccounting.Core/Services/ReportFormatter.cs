using System.Globalization;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 帳票の値を文字にする。
///
/// 印刷・画面・ブラウザ版で同じ見え方にするため、変換はここ 1 か所に置く。
/// Excel だけは数値のまま書き込むので、ここは通らない
/// (表示形式は XlsxWriter が Excel 側の書式で付ける)。
/// </summary>
public static class ReportFormatter
{
    /// <summary>金額は会計の慣行に合わせ、負数を △ で書く。</summary>
    public const string MoneyPattern = "#,##0;△#,##0";

    public static string Text(object? value, string valueFormat)
    {
        if (value is null) return "";

        switch (valueFormat)
        {
            case ValueFormats.Money:
                return ReportTable.TryDecimal(value, out var money)
                    ? money.ToString(MoneyPattern, CultureInfo.InvariantCulture)
                    : value.ToString() ?? "";

            case ValueFormats.Number:
                return ReportTable.TryDecimal(value, out var number)
                    ? number.ToString("#,##0", CultureInfo.InvariantCulture)
                    : value.ToString() ?? "";

            case ValueFormats.Percent:
                return ReportTable.TryDecimal(value, out var rate)
                    ? rate.ToString("#,##0.0", CultureInfo.InvariantCulture) + "%"
                    : value.ToString() ?? "";

            case ValueFormats.Date:
                return XlsxWriter.TryDate(value, out var date)
                    ? date.ToString("yyyy/MM/dd")
                    : value.ToString() ?? "";

            default:
                return value.ToString() ?? "";
        }
    }
}
