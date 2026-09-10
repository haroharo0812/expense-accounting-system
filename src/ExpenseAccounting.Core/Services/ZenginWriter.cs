using System.Text;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>全銀協 総合振込フォーマット (固定長120バイト / Shift_JIS) の1明細。</summary>
public sealed class ZenginRecord
{
    public string BankCode { get; set; } = "";
    public string BankName { get; set; } = "";
    public string BranchCode { get; set; } = "";
    public string BranchName { get; set; } = "";
    public string AccountType { get; set; } = "1";
    public string AccountNo { get; set; } = "";
    public string PayeeName { get; set; } = "";
    public decimal Amount { get; set; }
    public string CustomerCode1 { get; set; } = "";
    public string CustomerCode2 { get; set; } = "";
}

/// <summary>全銀協 総合振込フォーマットのヘッダ情報。</summary>
public sealed class ZenginHeader
{
    public string RequestorCode { get; set; } = "";
    public string RequestorName { get; set; } = "";
    public DateTime TransferDate { get; set; } = DateTime.Today;
    public string BankCode { get; set; } = "";
    public string BankName { get; set; } = "";
    public string BranchCode { get; set; } = "";
    public string BranchName { get; set; } = "";
    public string AccountType { get; set; } = "1";
    public string AccountNo { get; set; } = "";
}

/// <summary>
/// 全銀協 総合振込フォーマット (種別コード 21) の生成。
///
/// レコードはすべて 120 バイト固定長 (Shift_JIS)。
///   ヘッダ (1) → データ (2) × n → トレーラ (8) → エンド (9)
/// </summary>
public static class ZenginWriter
{
    private const int RecordLength = 120;

    static ZenginWriter()
    {
        // .NET Core 以降で Shift_JIS を使うために必要
        Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    public static Encoding ShiftJis => Encoding.GetEncoding(932);

    /// <summary>ファイルを書き出す。改行は CR+LF。</summary>
    public static void WriteFile(string path, ZenginHeader header, IReadOnlyList<ZenginRecord> records)
    {
        var text = Build(header, records);
        File.WriteAllBytes(path, ShiftJis.GetBytes(text));
    }

    public static string Build(ZenginHeader header, IReadOnlyList<ZenginRecord> records)
    {
        var sb = new StringBuilder();
        sb.Append(BuildHeader(header)).Append("\r\n");

        foreach (var r in records)
            sb.Append(BuildData(r)).Append("\r\n");

        sb.Append(BuildTrailer(records.Count, records.Sum(r => r.Amount))).Append("\r\n");
        sb.Append(BuildEnd()).Append("\r\n");
        return sb.ToString();
    }

    private static string BuildHeader(ZenginHeader h)
    {
        var sb = new StringBuilder();
        sb.Append('1');                                   // データ区分
        sb.Append("21");                                  // 種別コード (総合振込)
        sb.Append('0');                                   // コード区分 (0=JIS)
        sb.Append(Num(h.RequestorCode, 10));              // 委託者コード
        sb.Append(Kana(h.RequestorName, 40));             // 委託者名
        sb.Append(h.TransferDate.ToString("MMdd"));       // 取組日
        sb.Append(Num(h.BankCode, 4));                    // 仕向銀行番号
        sb.Append(Kana(h.BankName, 15));                  // 仕向銀行名
        sb.Append(Num(h.BranchCode, 3));                  // 仕向支店番号
        sb.Append(Kana(h.BranchName, 15));                // 仕向支店名
        sb.Append(Num(h.AccountType, 1));                 // 預金種目
        sb.Append(Num(h.AccountNo, 7));                   // 口座番号
        sb.Append(new string(' ', 17));                   // ダミー
        return Fit(sb.ToString());
    }

    private static string BuildData(ZenginRecord r)
    {
        var sb = new StringBuilder();
        sb.Append('2');                                   // データ区分
        sb.Append(Num(r.BankCode, 4));                    // 被仕向銀行番号
        sb.Append(Kana(r.BankName, 15));                  // 被仕向銀行名
        sb.Append(Num(r.BranchCode, 3));                  // 被仕向支店番号
        sb.Append(Kana(r.BranchName, 15));                // 被仕向支店名
        sb.Append(new string(' ', 4));                    // 手形交換所番号
        sb.Append(Num(r.AccountType, 1));                 // 預金種目
        sb.Append(Num(r.AccountNo, 7));                   // 口座番号
        sb.Append(Kana(r.PayeeName, 30));                 // 受取人名
        sb.Append(Num(((long)r.Amount).ToString(), 10));  // 振込金額
        sb.Append('0');                                   // 新規コード
        sb.Append(Kana(r.CustomerCode1, 10));             // 顧客コード1
        sb.Append(Kana(r.CustomerCode2, 10));             // 顧客コード2
        sb.Append('7');                                   // 振込指定区分 (7=テレ振込)
        sb.Append(' ');                                   // 識別表示
        sb.Append(new string(' ', 7));                    // ダミー
        return Fit(sb.ToString());
    }

    private static string BuildTrailer(int count, decimal total)
    {
        var sb = new StringBuilder();
        sb.Append('8');
        sb.Append(Num(count.ToString(), 6));
        sb.Append(Num(((long)total).ToString(), 12));
        sb.Append(new string(' ', 101));
        return Fit(sb.ToString());
    }

    private static string BuildEnd() => Fit("9" + new string(' ', 119));

    private static string Fit(string s) =>
        s.Length >= RecordLength ? s[..RecordLength] : s.PadRight(RecordLength);

    /// <summary>数字項目 : 右詰めゼロ埋め。</summary>
    private static string Num(string? value, int length)
    {
        var s = new string((value ?? "").Where(char.IsAsciiDigit).ToArray());
        if (s.Length > length) s = s[^length..];
        return s.PadLeft(length, '0');
    }

    /// <summary>カナ項目 : 半角カナへ変換し左詰めスペース埋め。</summary>
    public static string Kana(string? value, int length)
    {
        var s = ToHalfWidthKana(value ?? "");
        if (s.Length > length) s = s[..length];
        return s.PadRight(length);
    }

    private static readonly Dictionary<char, string> FullToHalf = BuildMap();

    /// <summary>全角カナ・英数を半角に変換し、全銀で使用できない文字は空白にする。</summary>
    public static string ToHalfWidthKana(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (FullToHalf.TryGetValue(ch, out var mapped))
            {
                sb.Append(mapped);
                continue;
            }

            var c = ch;
            // 全角英数字・記号 → 半角
            if (c >= '！' && c <= '～') c = (char)(c - 0xFEE0);
            if (c == '　') c = ' ';

            c = char.ToUpperInvariant(c);

            if (IsAllowed(c)) sb.Append(c);
            else sb.Append(' ');
        }

        return sb.ToString();
    }

    /// <summary>全銀フォーマットで使用できる文字か。</summary>
    private static bool IsAllowed(char c)
    {
        if (c is >= 'A' and <= 'Z') return true;
        if (c is >= '0' and <= '9') return true;
        if (c is ' ' or '.' or '-' or '/' or '(' or ')' or '\\' or ',') return true;
        // 半角カナ (U+FF61 - U+FF9F)
        return c is >= '｡' and <= 'ﾟ';
    }

    private static Dictionary<char, string> BuildMap()
    {
        var map = new Dictionary<char, string>();

        const string full = "ァアィイゥウェエォオカガキギクグケゲコゴサザシジスズセゼソゾタダチヂッツヅテデトドナニヌネノハバパヒビピフブプヘベペホボポマミムメモャヤュユョヨラリルレロヮワヰヱヲンヴー、。「」・゛゜";
        string[] half =
        {
            "ｱ","ｱ","ｲ","ｲ","ｳ","ｳ","ｴ","ｴ","ｵ","ｵ",
            "ｶ","ｶﾞ","ｷ","ｷﾞ","ｸ","ｸﾞ","ｹ","ｹﾞ","ｺ","ｺﾞ",
            "ｻ","ｻﾞ","ｼ","ｼﾞ","ｽ","ｽﾞ","ｾ","ｾﾞ","ｿ","ｿﾞ",
            "ﾀ","ﾀﾞ","ﾁ","ﾁﾞ","ﾂ","ﾂ","ﾂﾞ","ﾃ","ﾃﾞ","ﾄ","ﾄﾞ",
            "ﾅ","ﾆ","ﾇ","ﾈ","ﾉ",
            "ﾊ","ﾊﾞ","ﾊﾟ","ﾋ","ﾋﾞ","ﾋﾟ","ﾌ","ﾌﾞ","ﾌﾟ","ﾍ","ﾍﾞ","ﾍﾟ","ﾎ","ﾎﾞ","ﾎﾟ",
            "ﾏ","ﾐ","ﾑ","ﾒ","ﾓ",
            "ﾔ","ﾔ","ﾕ","ﾕ","ﾖ","ﾖ",
            "ﾗ","ﾘ","ﾙ","ﾚ","ﾛ",
            "ﾜ","ﾜ","ｲ","ｴ","ｦ","ﾝ","ｳﾞ","-",
            "､","｡","｢","｣","･","ﾞ","ﾟ",
        };

        for (var i = 0; i < full.Length && i < half.Length; i++)
            map[full[i]] = half[i];

        // ひらがなはカタカナ経由で変換する
        for (var c = 'ぁ'; c <= 'ん'; c++)
        {
            var kata = (char)(c + 0x60);
            if (map.TryGetValue(kata, out var h)) map[c] = h;
        }

        return map;
    }
}
