namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>コード付きマスタの 1 件 (WinForms 版 Controls.CodeItem と同じ)。</summary>
public sealed record CodeItem(string Code, string Name, string? Kana = null)
{
    public string Display => $"{Code}  {Name}";

    /// <summary>datalist の label (名称とカナ。ブラウザの候補の絞り込みにも使われる)。</summary>
    public string Label => string.IsNullOrEmpty(Kana) ? Name : $"{Name} {Kana}";

    public static CodeItem From(Account a) => new(a.AccountCode, a.AccountName, a.AccountKana);
    public static CodeItem From(Department d) => new(d.DeptCode, d.DeptName);
    public static CodeItem From(Partner p) => new(p.PartnerCode, p.PartnerName, p.PartnerKana);
    public static CodeItem From(TaxClass t) => new(t.TaxCode, t.TaxName);
}

/// <summary>会計の画面で共通に使う小さな処理。</summary>
public static class AccountingUi
{
    /// <summary>
    /// 入力された文字からコードを決める (WinForms 版 CodePickerBox.ResolveOnLeave と同じ考え方)。
    /// ・コードの完全一致
    /// ・数字だけならコードの前方一致、それ以外はコード前方一致・名称/カナの部分一致で、1 件に絞れたもの
    /// 決まらなければ null。
    /// </summary>
    public static string? Resolve(IReadOnlyList<CodeItem> source, string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;

        /* 「6210  旅費交通費」のように名称まで入っていたら、先頭のコードだけ見る */
        var sp = t.IndexOf(' ');
        if (sp > 0 && source.Any(x => string.Equals(x.Code, t[..sp], StringComparison.OrdinalIgnoreCase))) t = t[..sp];

        var exact = source.FirstOrDefault(x => string.Equals(x.Code, t, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact.Code;

        var matches = Filter(source, t);
        return matches.Count == 1 ? matches[0].Code : null;
    }

    /// <summary>候補の絞り込み (WinForms 版 CodePickerBox.Filter)。</summary>
    public static List<CodeItem> Filter(IReadOnlyList<CodeItem> source, string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return source.ToList();

        if (t.All(char.IsAsciiDigit))
        {
            var byCode = source.Where(x => x.Code.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byCode.Count > 0) return byCode;
        }

        return source.Where(x =>
            x.Code.StartsWith(t, StringComparison.OrdinalIgnoreCase)
            || x.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
            || (x.Kana is not null && x.Kana.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>計上日を含む会計期間の表示 (WinForms 版 UpdatePeriodInfo)。</summary>
    public static (string Text, bool Bad) PeriodInfo(KikanSession s, DateTime date)
    {
        var period = s.Master.FindPeriodByDate(date.Date);
        if (period is null) return ("この日付を含む会計期間が登録されていません。", true);
        return ($"{period.DisplayName} : {(period.IsClosed ? "締め済み" : "オープン")}", period.IsClosed);
    }

    /// <summary>種別の選択肢 (WinForms 版の _type と同じ並び)。</summary>
    public static readonly (string Code, string Name)[] JournalTypes =
    {
        (Codes.JnlNormal, "通常仕訳"), (Codes.JnlAdjust, "決算整理"), (Codes.JnlExpense, "経費精算"),
        (Codes.JnlPayment, "支払"), (Codes.JnlTransfer, "損益振替"), (Codes.JnlCarry, "次期繰越"),
    };

    public static string NormalizeType(string? code) =>
        JournalTypes.Any(t => t.Code == code) ? code! : Codes.JnlNormal;

    /// <summary>状態の色 (転記済=緑 / 取消済=赤 / 未転記=橙)。</summary>
    public static string StatusCss(string status) => status switch
    {
        Codes.JnlPosted => "text-accent",
        Codes.JnlReversed => "text-danger",
        _ => "text-warning",
    };
}
