using System.Text;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 振込依頼人名の正規化と、似ている度合いの判定。
///
/// 銀行から来る名義は、同じ相手でも書き方が揺れる。
///
///   ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ   ｶﾌﾞｼｷｶﾞｲｼｬﾔﾏﾀﾞｼｮｳｼﾞ   ﾔﾏﾀﾞｼｮｳｼﾞ(ｶ
///   ﾔﾏﾀﾞｼｮｳｼﾞ ｹｲﾘﾌﾞ        ﾔﾏﾀﾞｼｮｳｼﾞ.
///
/// そこで<b>比べる前に同じ形へ寄せる</b>。
///   ・全角・ひらがな → 半角カナ (ZenginWriter の変換を使う)
///   ・法人格の表記 (ｶﾌﾞｼｷｶﾞｲｼｬ・ｶ)・(ｶ・ｶ) など) を落とす
///   ・空白・記号・長音を落とす
///
/// 落としすぎると別の会社まで同じ形になるため、
/// <b>法人格と区切り記号だけ</b>に留めている (部署名などは残す)。
/// </summary>
public static class PayerNameMatcher
{
    /// <summary>
    /// 突合に使う形に直す。
    /// 空や記号だけの場合は空文字を返す (空どうしは一致させない)。
    /// </summary>
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";

        // 半角カナ・半角英数に揃える (全銀で使う文字の集合と同じ)
        var text = ZenginWriter.ToHalfWidthKana(name).ToUpperInvariant();

        text = FoldSmallKana(text);
        text = RemoveCorporateForms(text);

        // 残った区切り・記号・長音を落とす
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (c is '.' or ',' or '-' or '/' or '(' or ')' or '\\' or '･' or '｡' or '､' or 'ｰ') continue;
            sb.Append(c);
        }

        return sb.ToString();
    }

    /*================================================================
     * 小書きカナ
     *==============================================================*/

    /// <summary>
    /// 小書きのカナを大書きに寄せる。
    ///
    /// 全銀では小書きを使わないため、全角から変換すると
    /// 「ショウジ」→「ｼﾖｳｼﾞ」になる。一方、はじめから半角で来た
    /// 「ｼｮｳｼﾞ」はそのまま残る。同じ会社なのに形が違ってしまうので、
    /// どちらも大書きに寄せて揃える。
    /// </summary>
    private static string FoldSmallKana(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                'ｧ' => 'ｱ', 'ｨ' => 'ｲ', 'ｩ' => 'ｳ', 'ｪ' => 'ｴ', 'ｫ' => 'ｵ',
                'ｬ' => 'ﾔ', 'ｭ' => 'ﾕ', 'ｮ' => 'ﾖ', 'ｯ' => 'ﾂ',
                _ => c,
            });
        }
        return sb.ToString();
    }

    /*================================================================
     * 法人格
     *==============================================================*/

    /// <summary>
    /// 法人格の書き方。銀行によって前に付いたり後ろに付いたりするので、
    /// 位置を問わず落とす。
    /// </summary>
    private static readonly string[] CorporateForms = BuildCorporateForms();

    /// <summary>
    /// 一覧そのものにも小書きの寄せをかけておく。
    /// 名義の側は先に寄せてあるので、寄せていない綴りのままでは一致しない。
    /// </summary>
    private static string[] BuildCorporateForms()
    {
        var forms = new[]
        {
            "ｶﾌﾞｼｷｶﾞｲｼｬ", "ﾕｳｹﾞﾝｶﾞｲｼｬ", "ｺﾞｳﾄﾞｳｶﾞｲｼｬ", "ｺﾞｳｼｶﾞｲｼｬ", "ｺﾞｳﾒｲｶﾞｲｼｬ",
            "ｲｯﾊﾟﾝｼｬﾀﾞﾝﾎｳｼﾞﾝ", "ｺｳｴｷｼｬﾀﾞﾝﾎｳｼﾞﾝ", "ｲｯﾊﾟﾝｻﾞｲﾀﾞﾝﾎｳｼﾞﾝ", "ｺｳｴｷｻﾞｲﾀﾞﾝﾎｳｼﾞﾝ",
            "ｲﾘｮｳﾎｳｼﾞﾝ", "ｼｬｶｲﾌｸｼﾎｳｼﾞﾝ", "ｶﾞｯｺｳﾎｳｼﾞﾝ", "ｼｭｳｷｮｳﾎｳｼﾞﾝ", "ﾄｸﾃｲﾋｴｲﾘｶﾂﾄﾞｳﾎｳｼﾞﾝ",
            "ｼﾞｷﾞｮｳｷｮｳﾄﾞｳｸﾐｱｲ", "ｷｮｳﾄﾞｳｸﾐｱｲ",
        };

        /* 長いものから落とす。「ｷｮｳﾄﾞｳｸﾐｱｲ」を先に落とすと
           「ｼﾞｷﾞｮｳｷｮｳﾄﾞｳｸﾐｱｲ」の残りかすが出るため。 */
        return forms.Select(FoldSmallKana).OrderByDescending(f => f.Length).ToArray();
    }

    /// <summary>括弧などで略した書き方。「(ｶ」「ｶ)」「ｶ.」の形で出てくる。</summary>
    private static readonly string[] ShortForms = { "ｶ", "ﾕ", "ｼ", "ｻﾞ", "ｲ", "ﾄ", "ﾒ", "ｹﾞ", "ｺﾞ" };

    private static string RemoveCorporateForms(string text)
    {
        foreach (var form in CorporateForms)
        {
            text = text.Replace(form, "");
        }

        /* 括弧付きの略記。「(ｶ)」「(ｶ」「ｶ)」の 3 通りが出てくる。
           1 文字だけの略記を無条件に落とすと社名の一部まで消えるため、
           必ず括弧か区切りとセットで判定する。 */
        foreach (var s in ShortForms)
        {
            text = text.Replace($"({s})", "")
                       .Replace($"({s}", "")
                       .Replace($"{s})", "");
        }

        return text;
    }

    /*================================================================
     * 似ている度合い
     *==============================================================*/

    /// <summary>
    /// 0〜100 で返す。100 は完全一致。
    ///
    /// 基準は編集距離 (レーベンシュタイン距離) で、
    /// <b>片方がもう片方を丸ごと含む場合は底上げ</b>する。
    /// 「ﾔﾏﾀﾞｼｮｳｼﾞ」と「ﾔﾏﾀﾞｼｮｳｼﾞｹｲﾘﾌﾞ」のような、
    /// 部署名が付いただけのものを拾いたいため。
    /// </summary>
    public static int Similarity(string? a, string? b)
    {
        var x = Normalize(a);
        var y = Normalize(b);

        if (x.Length == 0 || y.Length == 0) return 0;
        if (x == y) return 100;

        var distance = EditDistance(x, y);
        var longer = Math.Max(x.Length, y.Length);
        var score = (int)Math.Round((1.0 - (double)distance / longer) * 100);

        if (x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal))
        {
            /* 含んでいる場合は、短いほうの長さが効くようにする。
               2 文字が 10 文字に含まれるだけでは高くならない。 */
            var shorter = Math.Min(x.Length, y.Length);
            var contained = (int)Math.Round((double)shorter / longer * 100);
            score = Math.Max(score, Math.Max(contained, 60));
        }

        return Math.Clamp(score, 0, 100);
    }

    /// <summary>
    /// 編集距離。2 行だけ持って回す (名義はせいぜい 40 文字なので、これで十分)。
    /// </summary>
    public static int EditDistance(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
