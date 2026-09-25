using System.Globalization;
using System.Text;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>ファイル 1 行を、形式に従って論理項目に割り付けた結果。</summary>
public sealed class EbRecord
{
    public EbRecord(int lineNo, string rawLine, bool isHeader)
    {
        LineNo = lineNo;
        RawLine = rawLine;
        IsHeader = isHeader;
    }

    public int LineNo { get; }
    public string RawLine { get; }
    public bool IsHeader { get; }

    /// <summary>論理項目名 → 値 (日付は yyyy-MM-dd、金額は数字だけに正規化済み)。</summary>
    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Errors { get; } = new();

    public string? Text(string target) =>
        Values.TryGetValue(target, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public decimal Money(string target) =>
        decimal.TryParse(Text(target), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    public DateTime? Date(string target) =>
        DateTime.TryParse(Text(target), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.Date : null;
}

/// <summary>読み取った 1 ファイルぶん。</summary>
public sealed class EbReadResult
{
    public EbRecord? Header { get; set; }
    public List<EbRecord> Records { get; } = new();
    public List<string> Warnings { get; } = new();

    /// <summary>明細でもヘッダーでもない行 (トレーラなど) の数。</summary>
    public int SkippedCount { get; set; }
}

/// <summary>
/// EB データ (銀行の入出金明細) の読み取り。
///
/// 形式 (固定長 / CSV)、文字コード、レコード区分、項目の位置は
/// <see cref="EbFormat"/> の設定に従う。業務的な判断はここではしない。
///
/// 固定長は<b>バイト数で数える</b>のが既定。全銀の桁はバイトで決まっており、
/// 半角カナ 1 文字 = 1 バイトだが、摘要に全角が混じると文字数とずれるため。
/// </summary>
public static class EbFileReader
{
    static EbFileReader()
    {
        // Shift_JIS を使うために必要
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding ResolveEncoding(string? name) => name?.Trim().ToUpperInvariant() switch
    {
        "SHIFT_JIS" or "SHIFT-JIS" or "SJIS" or "CP932" => Encoding.GetEncoding(932),
        _ => new UTF8Encoding(false),
    };

    public static EbReadResult ReadFile(string path, EbFormat format)
    {
        var encoding = ResolveEncoding(format.FileEncoding);
        return Read(File.ReadAllLines(path, encoding), format);
    }

    /// <summary>行の配列から読む。テストと見本の生成で、ファイルを作らずに使う。</summary>
    public static EbReadResult Read(IEnumerable<string> allLines, EbFormat format)
    {
        var lines = allLines.ToList();

        // 末尾の空行は読み飛ばしの対象外にする (ファイル末尾の改行対策)
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);

        var result = new EbReadResult();

        var skipTop = format.SkipLines + (format.HasHeaderLine && !format.IsFixedLength ? 1 : 0);
        var skipBottom = format.SkipFooterLines;

        for (var i = 0; i < lines.Count; i++)
        {
            if (i < skipTop) continue;
            if (i >= lines.Count - skipBottom) continue;

            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            var kind = KindOf(line, format);

            if (kind == LineKind.Header)
            {
                /* ヘッダーは 1 つだけ覚える。2 つ以上ある (口座が複数入っている)
                   ファイルは、口座ごとに分けて取り込んでもらう */
                if (result.Header is null) result.Header = Parse(line, i + 1, format, isHeader: true);
                else result.Warnings.Add($"{i + 1} 行目 : ヘッダーが 2 つ以上あります。最初のものだけを使います。");
                continue;
            }

            if (kind == LineKind.Other)
            {
                result.SkippedCount++;
                continue;
            }

            result.Records.Add(Parse(line, i + 1, format, isHeader: false));
        }

        return result;
    }

    private enum LineKind { Data, Header, Other }

    private static LineKind KindOf(string line, EbFormat format)
    {
        if (!format.UsesRecordType) return LineKind.Data;

        var value = Slice(line, format.RecordTypePos!.Value, format.RecordTypeLen!.Value, format)?.Trim();

        if (value == format.DataRecordValue) return LineKind.Data;
        if (!string.IsNullOrEmpty(format.HeaderRecordValue) && value == format.HeaderRecordValue)
            return LineKind.Header;

        return LineKind.Other;
    }

    /*================================================================
     * 1 行を割り付ける
     *==============================================================*/

    private static EbRecord Parse(string line, int lineNo, EbFormat format, bool isHeader)
    {
        var record = new EbRecord(lineNo, line, isHeader);
        var columns = format.IsFixedLength
            ? null
            : SplitDelimited(line, format.EffectiveDelimiter, format.EffectiveQuote);

        var fields = isHeader ? format.HeaderFields : format.DataFields;

        foreach (var f in fields)
        {
            string? raw = format.IsFixedLength
                ? Slice(line, f.StartPos ?? 0, f.FieldLength ?? 0, format)
                : Column(columns!, f.ColumnIndex);

            raw = raw?.Trim();

            if (string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(f.DefaultValue))
                raw = f.DefaultValue;

            if (string.IsNullOrEmpty(raw))
            {
                if (f.IsRequired) record.Errors.Add($"{f.FieldName} が空です。");
                record.Values[f.TargetField] = null;
                continue;
            }

            record.Values[f.TargetField] = Convert(raw, f, format, record);
        }

        return record;
    }

    private static string? Column(List<string> columns, int? index) =>
        index is >= 0 && index < columns.Count ? columns[index.Value] : null;

    /// <summary>項目の型に合わせて正規化する。読めないものはそのまま残し、注記だけ付ける。</summary>
    private static string? Convert(string raw, EbField f, EbFormat format, EbRecord record)
    {
        switch (f.DataType)
        {
            case EbCodes.TypeNumber:
            case EbCodes.TypeAmount:
                {
                    var text = new string(raw.Where(c => char.IsAsciiDigit(c) || c is '-' or '.').ToArray());
                    if (text.Length == 0) text = "0";

                    if (!decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                    {
                        record.Errors.Add($"{f.FieldName} を数として読めません : {raw}");
                        return raw;
                    }
                    return d.ToString(CultureInfo.InvariantCulture);
                }

            case EbCodes.TypeDate:
                {
                    var pattern = string.IsNullOrWhiteSpace(f.FieldFormat) ? format.DateFormat : f.FieldFormat!;
                    var date = ParseDate(raw, pattern, format.CenturyPivot);

                    if (date is null)
                    {
                        record.Errors.Add($"{f.FieldName} を日付として読めません : {raw}");
                        return raw;
                    }
                    return date.Value.ToString("yyyy-MM-dd");
                }

            case EbCodes.TypeKana:
                // カナは見たままを残す。突き合わせるときに正規化する
                return raw;

            default:
                return raw;
        }
    }

    /// <summary>
    /// 日付を読む。年 2 桁の書式 (yyMMdd) は、基準年で 19xx / 20xx を決める。
    /// </summary>
    public static DateTime? ParseDate(string raw, string pattern, int centuryPivot)
    {
        var text = raw.Trim();

        if (DateTime.TryParseExact(text, pattern, CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, out var exact))
        {
            return AdjustCentury(exact, pattern, centuryPivot);
        }

        // 書式が合わなくても、よくある形なら読めるようにしておく
        foreach (var alt in new[] { "yyyyMMdd", "yyyy/MM/dd", "yyyy-MM-dd", "yyMMdd", "yy/MM/dd" })
        {
            if (DateTime.TryParseExact(text, alt, CultureInfo.InvariantCulture,
                                       DateTimeStyles.None, out var d))
            {
                return AdjustCentury(d, alt, centuryPivot);
            }
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var any)
            ? any.Date : null;
    }

    /// <summary>
    /// 年 2 桁のとき、.NET の既定 (1930〜2029) ではなく設定した基準で分ける。
    /// 基準 80 なら 00〜79 → 2000 年代、80〜99 → 1900 年代。
    /// </summary>
    private static DateTime AdjustCentury(DateTime value, string pattern, int centuryPivot)
    {
        if (!pattern.Contains("yyyy", StringComparison.Ordinal) && pattern.Contains("yy", StringComparison.Ordinal))
        {
            var two = value.Year % 100;
            var year = two < centuryPivot ? 2000 + two : 1900 + two;
            return new DateTime(year, value.Month, value.Day);
        }
        return value.Date;
    }

    /*================================================================
     * 桁の切り出し
     *==============================================================*/

    /// <summary>
    /// 固定長から 1 項目を切り出す。
    /// 既定はバイト数で数える (全銀の桁はバイトで決まっているため)。
    /// </summary>
    public static string? Slice(string line, int startPos, int length, EbFormat format)
    {
        if (startPos <= 0 || length <= 0) return null;

        if (!format.IsByteLength)
        {
            var from = startPos - 1;
            if (from >= line.Length) return null;
            return line.Substring(from, Math.Min(length, line.Length - from));
        }

        var encoding = ResolveEncoding(format.FileEncoding);
        var bytes = encoding.GetBytes(line);

        var offset = startPos - 1;
        if (offset >= bytes.Length) return null;

        var take = Math.Min(length, bytes.Length - offset);
        return encoding.GetString(bytes, offset, take);
    }

    /// <summary>区切り文字で分ける。囲み文字の中の区切りは分けない。</summary>
    public static List<string> SplitDelimited(string line, string delimiter, char quote)
    {
        var values = new List<string>();
        var sb = new StringBuilder();
        var inQuote = false;
        var i = 0;

        while (i < line.Length)
        {
            var c = line[i];

            if (inQuote)
            {
                if (c == quote)
                {
                    // 囲みの中の囲み文字は 2 つ並べて表す
                    if (i + 1 < line.Length && line[i + 1] == quote) { sb.Append(quote); i += 2; continue; }
                    inQuote = false;
                    i++;
                    continue;
                }
                sb.Append(c);
                i++;
                continue;
            }

            if (c == quote) { inQuote = true; i++; continue; }

            if (string.CompareOrdinal(line, i, delimiter, 0, delimiter.Length) == 0)
            {
                values.Add(sb.ToString());
                sb.Clear();
                i += delimiter.Length;
                continue;
            }

            sb.Append(c);
            i++;
        }

        values.Add(sb.ToString());
        return values;
    }
}
