namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 一覧で選んだ行に応じて、ボタンの確認文・入力の必須などを差し替えるための値 (_RowAttrs に渡す)。
///
/// WinForms 版は行を選んでボタンを押したときに、その行の内容から確認文を組み立てていた
/// (例: 見積の採用は「有効期限切れなら理由必須」「申請に紐づいていれば他の見積は不採用になる」)。
/// Web 版では行ごとの確認文をあらかじめ用意しておき、行を選んだ時点でボタンの data-* 属性に写す。
/// ボタン側は <c>data-row-attrs="confirm=del;prompt=adopt"</c> のように「属性名=値のキー」を並べる。
/// 値が null / false のときは属性を外し、true のときは値なしの属性を付ける。
/// </summary>
public sealed class RowAttrs
{
    public RowAttrs(string gridId) { GridId = gridId; }

    public string GridId { get; }

    /// <summary>行のキー → (値のキー → 値)。</summary>
    public Dictionary<string, Dictionary<string, object?>> Rows { get; } = new();

    public RowAttrs Set(object key, string name, object? value)
    {
        var k = key.ToString() ?? "";
        if (!Rows.TryGetValue(k, out var d)) Rows[k] = d = new();
        d[name] = value;
        return this;
    }
}
