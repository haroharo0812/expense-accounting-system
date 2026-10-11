using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Printing;

/// <summary>
/// 一覧を Excel に出す・紙に刷る・レイアウトを直す、の入口。
///
/// 画面ごとに書くと同じ処理が 10 か所に散るので、ここにまとめる。
/// 画面がすることは <see cref="Buttons"/> でボタンを足すことだけ。
///
/// 値は画面の表から取る。集計をやり直さないので、
/// <b>画面に出ている数字と、出力した数字が必ず一致する</b>。
/// 列の名前 (DataGridView.Name) を ReportCatalog の列キーと同じにしてあるので、
/// 設定で並べ替えても、正しい列から値を拾える。
/// </summary>
public static class ReportOutput
{
    /// <summary>
    /// 画面の表の合計行に付ける印 (DataGridViewRow.Tag)。帳票の設定で合計行を出すときは、この行を明細から外す。
    /// </summary>
    /// <remarks>
    /// C# 版の不具合を修正: 画面の合計行も明細として出力され、帳票の合計行で二重に足されていた
    /// (合計残高試算表の印刷・Excel で合計が 2 倍になっていた)。
    /// </remarks>
    public static readonly object SummaryRow = new();

    /*================================================================
     * ボタン
     *==============================================================*/

    /// <summary>
    /// 「Excel出力」「印刷」「レイアウト」の 3 つを作る。
    /// 画面の下の並びにそのまま足せるよう、配列で返す。
    /// </summary>
    /// <param name="title">表題。絞り込みで変わるので、その都度呼ぶ形にする。</param>
    /// <param name="subtitle">絞り込みの内容など。null なら出さない。</param>
    public static Control[] Buttons(
        Control owner, Session session, DataGridView grid, string reportKey,
        Func<string> title, Func<string?>? subtitle = null)
        => Buttons(owner, session, () => grid, () => reportKey, title, subtitle);

    /// <summary>
    /// 表や帳票の種類が画面の中で切り替わる場合 (タブで損益計算書と貸借対照表を
    /// 行き来する画面など) は、こちらを使って押された時点のものを渡す。
    /// </summary>
    public static Control[] Buttons(
        Control owner, Session session, Func<DataGridView> grid, Func<string> reportKey,
        Func<string> title, Func<string?>? subtitle = null)
    {
        var excel = Ui.NormalButton("Excel出力", 100);
        excel.Click += (_, _) => ToExcel(owner, session, grid(), reportKey(), title(), subtitle?.Invoke());

        var print = Ui.NormalButton("印刷", 80);
        print.Click += (_, _) => Preview(owner, session, grid(), reportKey(), title(), subtitle?.Invoke());

        var layout = Ui.NormalButton("レイアウト", 100);
        layout.Click += (_, _) => EditLayout(owner, session, reportKey());

        return new Control[] { excel, print, layout };
    }

    /*================================================================
     * 出力
     *==============================================================*/

    public static void ToExcel(
        Control owner, Session session, DataGridView grid, string reportKey,
        string title, string? subtitle = null)
    {
        if (!HasRows(owner, grid)) return;

        var layout = Resolve(session, reportKey);
        var table = BuildTable(grid, layout, title, subtitle);

        if (table.Columns.Count == 0)
        {
            Ui.Warn(owner, "出力する列がありません。[レイアウト] で出す列を選んでください。");
            return;
        }

        using var dlg = new SaveFileDialog
        {
            Title = "Excel出力",
            Filter = "Excel ブック (*.xlsx)|*.xlsx",
            FileName = SafeFileName(title) + $"_{DateTime.Now:yyyyMMdd}.xlsx",
            InitialDirectory = session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;

        try
        {
            Ui.Busy(owner, () => XlsxWriter.Write(dlg.FileName, table, layout));
            Ui.Info(owner, $"出力しました。\n{dlg.FileName}");
        }
        catch (IOException ex)
        {
            /* 同じ名前のブックを Excel で開いたままだと、ここに来る */
            Ui.Warn(owner,
                "ファイルに書き込めませんでした。\n"
                + "同じファイルを Excel で開いていないか確認してください。\n\n" + ex.Message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(owner, ex);
        }
    }

    /// <summary>印刷プレビューを出す。ここから実際の印刷へ進める。</summary>
    public static void Preview(
        Control owner, Session session, DataGridView grid, string reportKey,
        string title, string? subtitle = null)
    {
        if (!HasRows(owner, grid)) return;

        var layout = Resolve(session, reportKey);
        var table = BuildTable(grid, layout, title, subtitle);

        if (table.Columns.Count == 0)
        {
            Ui.Warn(owner, "印刷する列がありません。[レイアウト] で出す列を選んでください。");
            return;
        }

        try
        {
            var printer = new ReportPrinter(table, layout, session.CompanyName);
            printer.ShowPreview(owner);
        }
        catch (Exception ex)
        {
            Ui.ShowException(owner, ex);
        }
    }

    /*================================================================
     * レイアウト
     *==============================================================*/

    /// <summary>レイアウトの設定画面を開く。</summary>
    public static void EditLayout(Control owner, Session session, string reportKey)
    {
        using var form = new ReportLayoutForm(session, reportKey);
        form.ShowDialog(owner);
    }

    private static ReportLayout Resolve(Session session, string reportKey)
    {
        try
        {
            return session.Layouts.ResolveReportLayout(reportKey, session.CurrentUser.UserId);
        }
        catch (Exception)
        {
            /* 設定の表がまだ無いデータベースでも、帳票は出せるようにする。
               07_layout_schema.sql を流していない場合がこれにあたる。 */
            return ReportCatalog.DefaultLayout(reportKey);
        }
    }

    /*================================================================
     * 画面の表 → 出力する表
     *==============================================================*/

    /// <summary>
    /// 画面の表から、レイアウトの通りに並べ替えた表を作る。
    ///
    /// レイアウトにあって画面に無い列は飛ばす
    /// (画面によっては、同じ帳票でも列を出していないことがあるため)。
    /// </summary>
    public static ReportTable BuildTable(
        DataGridView grid, ReportLayout layout, string title, string? subtitle)
    {
        var table = new ReportTable
        {
            Title = string.IsNullOrWhiteSpace(layout.Title) ? title : layout.Title!,
            Subtitle = subtitle,
        };

        /* レイアウトの列 → 画面の列番号 */
        var picked = new List<(ReportLayoutColumn Column, int Index)>();
        foreach (var col in layout.VisibleColumns)
        {
            var gridColumn = grid.Columns[col.ColumnKey];
            if (gridColumn is null) continue;
            picked.Add((col, gridColumn.Index));
        }

        table.Columns = picked.Select(p => p.Column).ToList();

        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.IsNewRow) continue;
            // C# 版の不具合を修正: 合計行を出す設定なら、画面の合計行は明細に入れない (二重に足さない)
            if (layout.ShowTotalRow && ReferenceEquals(row.Tag, SummaryRow)) continue;

            var values = new object?[picked.Count];
            for (var i = 0; i < picked.Count; i++) values[i] = row.Cells[picked[i].Index].Value;
            table.Rows.Add(values);
        }

        return table;
    }

    /*================================================================
     * 補助
     *==============================================================*/

    private static bool HasRows(Control owner, DataGridView grid)
    {
        if (grid.Rows.Count > 0) return true;

        Ui.Warn(owner, "出力する明細がありません。");
        return false;
    }

    /// <summary>ファイル名に使えない文字を落とす。</summary>
    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string((name ?? "").Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return text.Length == 0 ? "帳票" : text;
    }
}
