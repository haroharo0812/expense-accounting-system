using System.Globalization;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>列の値の出し方。</summary>
public enum GridKind
{
    Text,

    /// <summary>金額。負数は △ を付ける (会計の慣行。WinForms 版の MoneyCol と同じ)。</summary>
    Money,

    /// <summary>数量など。書式は <see cref="GridColumn.Format"/> で指定する。</summary>
    Number,

    /// <summary>日付。yyyy/MM/dd。</summary>
    Date,
}

public sealed class GridColumn
{
    /// <summary>列の名前。帳票 (ReportCatalog) の列キーと同じにすると Excel・印刷に載る。</summary>
    public string Name { get; init; } = "";
    public string Header { get; init; } = "";
    public int Width { get; init; } = 100;
    public GridKind Kind { get; init; } = GridKind.Text;
    public string? Format { get; init; }

    public bool RightAlign => Kind is GridKind.Money or GridKind.Number;
}

public sealed class GridRow
{
    /// <summary>行の識別値 (選択したときに送る値)。null なら選べない行。</summary>
    public string? Key { get; set; }
    public object?[] Values { get; set; } = Array.Empty<object?>();

    /// <summary>行を選んで確認を出すときに見せる文言 (申請番号と件名など)。</summary>
    public string? Label { get; set; }

    /// <summary>ダブルクリックで開く先。</summary>
    public string? Href { get; set; }

    /// <summary>
    /// 画面で足し上げた合計行か。帳票 (Excel・印刷) で合計行を出す設定のときは、この行を明細から外す
    /// (C# 版の不具合を修正: 画面の合計行も明細に入り、帳票の合計で二重に足されていた)。
    /// </summary>
    public bool IsSummary { get; set; }

    /// <summary>行全体の CSS クラス (合計行を太字にするなど)。</summary>
    public string? RowClass { get; set; }

    /// <summary>セルごとの CSS クラス。列の名前で引く。</summary>
    public Dictionary<string, string> CellClass { get; } = new();

    public GridRow Css(string column, string cssClass)
    {
        CellClass[column] = cssClass;
        return this;
    }
}

/// <summary>
/// 一覧表。WinForms 版の DataGridView に当たる。
///
/// 値は「生の値」で持つ (金額は decimal、日付は DateTime)。
/// 画面では書式を付けて出し、Excel には数値・日付のまま入れる。
/// 同じ値を使うので、画面と Excel・印刷の数字が必ず一致する。
/// </summary>
public sealed class GridModel
{
    public GridModel(string id = "grid") { Id = id; }

    public string Id { get; }
    public List<GridColumn> Columns { get; } = new();
    public List<GridRow> Rows { get; } = new();

    /// <summary>行を選べるようにするか (選んだ行の Key を name="id" で送る)。</summary>
    public bool Selectable { get; set; } = true;

    /// <summary>選択の値を送る入力の名前。</summary>
    public string SelectName { get; set; } = "id";

    /// <summary>最初から選んでおく行。</summary>
    public string? SelectedKey { get; set; }

    public string EmptyText { get; set; } = "該当するデータがありません。";

    /// <summary>表の高さの上限 (px)。0 なら制限しない。</summary>
    public int MaxHeight { get; set; }

    public GridModel Col(string name, string header, int width, bool rightAlign = false, string? format = null)
    {
        Columns.Add(new GridColumn
        {
            Name = name, Header = header, Width = width,
            Kind = rightAlign ? GridKind.Number : GridKind.Text,
            Format = format,
        });
        return this;
    }

    public GridModel Money(string name, string header, int width = 110)
    {
        Columns.Add(new GridColumn { Name = name, Header = header, Width = width, Kind = GridKind.Money });
        return this;
    }

    public GridModel Date(string name, string header, int width = 90)
    {
        Columns.Add(new GridColumn { Name = name, Header = header, Width = width, Kind = GridKind.Date });
        return this;
    }

    public GridModel Num(string name, string header, int width = 80, string format = "#,##0.##")
    {
        Columns.Add(new GridColumn { Name = name, Header = header, Width = width, Kind = GridKind.Number, Format = format });
        return this;
    }

    /// <summary>1 行足す。値は列の順に並べる。</summary>
    public GridRow Add(object? key, params object?[] values)
    {
        var row = new GridRow { Key = key?.ToString(), Values = values };
        Rows.Add(row);
        return row;
    }

    public int IndexOf(string column) => Columns.FindIndex(c => c.Name == column);

    /// <summary>画面に出す文字列。</summary>
    public static string Format(GridColumn col, object? value)
    {
        if (value is null || value is DBNull) return "";

        switch (col.Kind)
        {
            case GridKind.Money:
                return value switch
                {
                    decimal d => Yen(d),
                    int i => Yen(i),
                    long l => Yen(l),
                    double dv => Yen((decimal)dv),
                    _ => value.ToString() ?? "",
                };
            case GridKind.Date:
                return value switch
                {
                    DateTime dt => dt.ToString("yyyy/MM/dd"),
                    DateOnly d => d.ToString("yyyy/MM/dd"),
                    _ => value.ToString() ?? "",
                };
            case GridKind.Number:
                if (col.Format is { } f2 && value is IFormattable fm)
                    return fm.ToString(f2, CultureInfo.CurrentCulture);
                return value switch
                {
                    decimal d => d.ToString("#,##0.##"),
                    int i => i.ToString("#,##0"),
                    long l => l.ToString("#,##0"),
                    _ => value.ToString() ?? "",
                };
            default:
                if (col.Format is { } f && value is IFormattable ft)
                    return ft.ToString(f, CultureInfo.CurrentCulture);
                if (value is DateTime t) return t.TimeOfDay == TimeSpan.Zero ? t.ToString("yyyy/MM/dd") : t.ToString("yyyy/MM/dd HH:mm");
                if (value is bool b) return b ? "○" : "";
                return value.ToString() ?? "";
        }
    }

    /// <summary>金額の表示 (負数は △)。WinForms 版の Ui.Yen と同じ。</summary>
    public static string Yen(decimal value) =>
        value < 0 ? $"△{Math.Abs(value):N0}" : value.ToString("N0");
}
