namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>印刷用の文書に渡すもの。</summary>
public sealed record PrintModel(ReportTable Table, ReportLayout Layout, string? CompanyName)
{
    /// <summary>列の幅が用紙に収まらないとき全体に掛ける倍率。WinForms 版の ReportPrinter と同じ考え方。</summary>
    public double Scale
    {
        get
        {
            var sum = Table.Columns.Sum(c => (double)c.WidthMm);
            var body = Layout.BodyWidthMm;
            return sum > body && sum > 0 ? body / sum : 1.0;
        }
    }

    public bool Shrunk => Scale < 0.999;
}

/// <summary>
/// 画面の表 → 帳票。WinForms 版の Printing/ReportOutput と同じ規則で組む。
/// </summary>
public static class ReportExport
{
    /// <summary>利用者の設定 → 全社の既定 → プログラムの既定、の順に探す。</summary>
    public static ReportLayout Resolve(KikanSession s, string reportKey)
    {
        try
        {
            return s.Layouts.ResolveReportLayout(reportKey, s.CurrentUser.UserId);
        }
        catch (Exception)
        {
            /* 設定の表がまだ無いデータベースでも、帳票は出せるようにする */
            return ReportCatalog.DefaultLayout(reportKey);
        }
    }

    /// <summary>
    /// 画面の表から、レイアウトの通りに並べ替えた表を作る。
    /// レイアウトにあって画面に無い列は飛ばす。
    /// </summary>
    public static ReportTable BuildTable(GridModel grid, ReportLayout layout, string title, string? subtitle)
    {
        var table = new ReportTable
        {
            Title = string.IsNullOrWhiteSpace(layout.Title) ? title : layout.Title!,
            Subtitle = subtitle,
        };

        var picked = new List<(ReportLayoutColumn Column, int Index)>();
        foreach (var col in layout.VisibleColumns)
        {
            var index = grid.IndexOf(col.ColumnKey);
            if (index < 0) continue;
            picked.Add((col, index));
        }

        table.Columns = picked.Select(p => p.Column).ToList();

        foreach (var row in grid.Rows)
        {
            // C# 版の不具合を修正: 合計行を出す設定なら、画面の合計行は明細に入れない (二重に足さない)
            if (layout.ShowTotalRow && row.IsSummary) continue;

            var values = new object?[picked.Count];
            for (var i = 0; i < picked.Count; i++)
                values[i] = picked[i].Index < row.Values.Length ? row.Values[picked[i].Index] : null;
            table.Rows.Add(values);
        }

        return table;
    }

    /// <summary>ファイル名に使えない文字を落とす。</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string((name ?? "").Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return text.Length == 0 ? "帳票" : text;
    }
}
