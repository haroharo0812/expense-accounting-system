using System.Globalization;
using System.Text;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>ファイル 1 行を、レイアウトに従って論理項目に割り付けた結果。</summary>
public sealed class EdiRecord
{
    public EdiRecord(int lineNo, string rawLine)
    {
        LineNo = lineNo;
        RawLine = rawLine;
    }

    /// <summary>ファイル内の行番号 (1 起点)。</summary>
    public int LineNo { get; }

    public string RawLine { get; }

    /// <summary>論理項目名 → 値 (文字列のまま)。</summary>
    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>この行で見つかった変換エラー。</summary>
    public List<EdiError> Errors { get; } = new();

    public bool HasError => Errors.Count > 0;

    public string? Text(string target) =>
        Values.TryGetValue(target, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public decimal Decimal(string target, decimal fallback = 0m) =>
        decimal.TryParse(Text(target)?.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            ? d : fallback;

    /// <summary>正規化済みの値 (yyyy-MM-dd) を日付として読む。</summary>
    public DateTime? Date(string target) =>
        DateTime.TryParse(Text(target), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
}

/// <summary>
/// EDI ファイルの読み取り。
///
/// ファイル形式 (CSV / TSV / 固定長)、文字コード、読み飛ばし行、
/// レイアウト (列位置または開始位置+文字数) の設定に従って、
/// 1 行を論理項目の集合に変換する。業務的な妥当性は呼び出し側で判定する。
/// </summary>
public static class EdiFileReader
{
    static EdiFileReader()
    {
        // Shift_JIS を使うために必要
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding ResolveEncoding(string name) => name?.Trim().ToUpperInvariant() switch
    {
        "SHIFT_JIS" or "SHIFT-JIS" or "SJIS" or "CP932" => Encoding.GetEncoding(932),
        _ => new UTF8Encoding(false),
    };

    /// <summary>ファイルを読み、レイアウトに従って各行を論理項目に割り付ける。</summary>
    public static List<EdiRecord> Read(string path, EdiInterface def)
    {
        var encoding = ResolveEncoding(def.FileEncoding);
        var lines = File.ReadAllLines(path, encoding).ToList();

        // 末尾の空行は読み飛ばしの対象外にする (ファイル末尾の改行対策)
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);

        var skipTop = def.SkipLines + (def.HasHeaderLine && !def.IsFixedLength ? 1 : 0);
        var skipBottom = def.SkipFooterLines;

        var records = new List<EdiRecord>();

        for (var i = 0; i < lines.Count; i++)
        {
            if (i < skipTop) continue;
            if (i >= lines.Count - skipBottom) continue;

            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            records.Add(Parse(line, i + 1, def));
        }

        return records;
    }

    private static EdiRecord Parse(string line, int lineNo, EdiInterface def)
    {
        var record = new EdiRecord(lineNo, line);
        var columns = def.IsFixedLength ? null : SplitDelimited(line, def.EffectiveDelimiter, def.EffectiveQuote);

        foreach (var f in def.Fields.OrderBy(x => x.DisplayOrder).ThenBy(x => x.FieldNo))
        {
            string? raw;

            if (def.IsFixedLength)
            {
                raw = Slice(line, f.StartPos, f.FieldLength);
            }
            else
            {
                var index = f.ColumnIndex ?? -1;
                raw = index >= 0 && index < columns!.Count ? columns[index] : null;
            }

            raw = raw?.Trim();

            if (string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(f.DefaultValue))
                raw = f.DefaultValue;

            if (string.IsNullOrEmpty(raw))
            {
                if (f.IsRequired)
                {
                    record.Errors.Add(new EdiError
                    {
                        LineNo = lineNo,
                        FieldName = f.FieldName,
                        RawValue = null,
                        Message = "必須項目が空です。",
                    });
                }
                record.Values[f.TargetField] = null;
                continue;
            }

            var converted = Convert(raw, f, lineNo, out var error);
            if (error is not null) record.Errors.Add(error);

            record.Values[f.TargetField] = converted;
        }

        return record;
    }

    /// <summary>項目の型に合わせて正規化する。変換できない場合はエラーを返し、値はそのまま残す。</summary>
    private static string? Convert(string raw, EdiField f, int lineNo, out EdiError? error)
    {
        error = null;

        switch (f.DataType)
        {
            case EdiCodes.TypeNumber:
            case EdiCodes.TypeAmount:
                {
                    var text = raw.Replace(",", "").Replace("円", "").Trim();
                    if (!decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                    {
                        error = new EdiError
                        {
                            LineNo = lineNo, FieldName = f.FieldName, RawValue = Shorten(raw),
                            Message = "数値として読み取れません。",
                        };
                        return raw;
                    }
                    return d.ToString(CultureInfo.InvariantCulture);
                }

            case EdiCodes.TypeDate:
                {
                    var text = raw.Replace("/", "").Replace("-", "").Replace(".", "").Trim();
                    var format = string.IsNullOrWhiteSpace(f.FieldFormat) ? "yyyyMMdd" : f.FieldFormat.Trim();

                    // 設定した書式 → yyyyMMdd → 不変カルチャの一般形式、の順で試す。
                    // 実行環境のロケールに依存させないため、一般形式も InvariantCulture で判定する。
                    if (DateTime.TryParseExact(raw, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d1))
                        return d1.ToString("yyyy-MM-dd");
                    if (DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2))
                        return d2.ToString("yyyy-MM-dd");
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d3))
                        return d3.ToString("yyyy-MM-dd");

                    error = new EdiError
                    {
                        LineNo = lineNo, FieldName = f.FieldName, RawValue = Shorten(raw),
                        Message = $"日付として読み取れません (書式 {format})。",
                    };
                    return raw;
                }

            default:
                return raw;
        }
    }

    /// <summary>固定長の切り出し。行が短い場合は取れる範囲だけ返す。</summary>
    private static string? Slice(string line, int? startPos, int? length)
    {
        if (startPos is not { } start || length is not { } len) return null;

        var from = start - 1;
        if (from < 0 || from >= line.Length) return null;

        var take = Math.Min(len, line.Length - from);
        return take <= 0 ? null : line.Substring(from, take);
    }

    /// <summary>
    /// 区切り文字で分割する。囲み文字の中の区切り文字と、二重にした囲み文字に対応する。
    /// </summary>
    public static List<string> SplitDelimited(string line, char delimiter, char quote)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuote = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (inQuote)
            {
                if (c == quote)
                {
                    if (i + 1 < line.Length && line[i + 1] == quote) { sb.Append(quote); i++; }
                    else inQuote = false;
                }
                else
                {
                    sb.Append(c);
                }
                continue;
            }

            if (c == quote) { inQuote = true; continue; }

            if (c == delimiter)
            {
                result.Add(sb.ToString());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        result.Add(sb.ToString());
        return result;
    }

    private static string Shorten(string s) => s.Length <= 200 ? s : s[..200];
}
