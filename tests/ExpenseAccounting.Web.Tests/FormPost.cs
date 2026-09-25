using System.Net;
using System.Text.RegularExpressions;

namespace ExpenseAccounting.Web.Tests;

/// <summary>
/// ブラウザがフォームを送るのと同じ形で POST する。
/// 画面の HTML から form の中の入力欄 (既定値・選ばれている選択肢・チェック) を拾い、
/// 指定した項目だけ上書きして送る。
/// 入力欄の名前を画面ごとに覚えなくても、「利用者が画面で入れる値」だけで試せる。
/// </summary>
public static class FormPost
{
    /// <summary>画面の中で、指定した文字を含む form を探して、その入力欄の値を拾う。</summary>
    public static List<KeyValuePair<string, string>> Fields(string html, string? formContains = null)
    {
        var forms = Regex.Matches(html, "<form[^>]*method=\"post\"[^>]*>(.*?)</form>", RegexOptions.Singleline | RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value).ToList();
        var form = formContains is null
            ? forms.OrderByDescending(f => f.Length).First()
            : forms.First(f => f.Contains(formContains));

        /* <template> の中 (行の雛形) は送られないので外す */
        form = Regex.Replace(form, "<template.*?</template>", "", RegexOptions.Singleline);

        var list = new List<KeyValuePair<string, string>>();

        foreach (Match m in Regex.Matches(form, "<input\\b([^>]*)>", RegexOptions.IgnoreCase))
        {
            var a = m.Groups[1].Value;
            var name = Attr(a, "name");
            if (name is null) continue;
            var type = (Attr(a, "type") ?? "text").ToLowerInvariant();
            if (type is "file" or "submit" or "button") continue;
            if (Regex.IsMatch(a, "\\sdisabled")) continue;
            if (type is "checkbox" or "radio" && !Regex.IsMatch(a, "\\schecked")) continue;
            list.Add(new(name, WebUtility.HtmlDecode(Attr(a, "value") ?? (type == "checkbox" ? "on" : ""))));
        }

        foreach (Match m in Regex.Matches(form, "<select\\b([^>]*)>(.*?)</select>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var name = Attr(m.Groups[1].Value, "name");
            if (name is null || Regex.IsMatch(m.Groups[1].Value, "\\sdisabled")) continue;
            var options = Regex.Matches(m.Groups[2].Value, "<option\\b([^>]*)>(.*?)</option>", RegexOptions.Singleline);
            var chosen = options.FirstOrDefault(o => Regex.IsMatch(o.Groups[1].Value, "\\sselected")) ?? options.FirstOrDefault();
            if (chosen is null) continue;
            var value = Attr(chosen.Groups[1].Value, "value") ?? chosen.Groups[2].Value;
            list.Add(new(name, WebUtility.HtmlDecode(value)));
        }

        foreach (Match m in Regex.Matches(form, "<textarea\\b([^>]*)>(.*?)</textarea>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var name = Attr(m.Groups[1].Value, "name");
            if (name is null) continue;
            list.Add(new(name, WebUtility.HtmlDecode(m.Groups[2].Value)));
        }

        return list;
    }

    private static string? Attr(string attrs, string name)
    {
        var m = Regex.Match(attrs, $"\\s{name}=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>値を上書きする (無ければ足す。同じ名前が複数あれば全部消してから 1 つ入れる)。</summary>
    public static List<KeyValuePair<string, string>> Set(this List<KeyValuePair<string, string>> f, string name, string value)
    {
        f.RemoveAll(x => x.Key == name);
        f.Add(new(name, value));
        return f;
    }

    public static List<KeyValuePair<string, string>> Add(this List<KeyValuePair<string, string>> f, string name, string value)
    {
        f.Add(new(name, value));
        return f;
    }

    /// <summary>送る。リダイレクトは追わず、応答をそのまま返す。</summary>
    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, List<KeyValuePair<string, string>> fields)
    {
        var content = new MultipartFormDataContent();
        foreach (var (k, v) in fields) content.Add(new StringContent(v), k);
        return await client.PostAsync(url, content);
    }

    /// <summary>応答のあとの画面 (リダイレクトなら 1 回たどる) の本文。</summary>
    public static async Task<string> FollowAsync(HttpClient client, HttpResponseMessage res)
    {
        if (res.StatusCode == HttpStatusCode.Redirect && res.Headers.Location is { } loc)
            return await client.GetStringAsync(loc);
        return await res.Content.ReadAsStringAsync();
    }
}
