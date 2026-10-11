using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// テーブル負荷状況。
///
/// 機能が増えてテーブルが 130 を超えたので、
/// <b>どの機能がどれだけ持っていて、どれだけ読み書きされているか</b>を見る。
///
/// 並べるのはテーブル名ではなく<b>機能名</b>にしてある。
/// テーブル名を並べても、どの業務が重いのかが読み取れないため。
/// テーブル名が要るとき ([テーブル名も出す]) だけ列を足す。
///
/// 読み書きの回数はデータベースが開いてからの累計で、閉じると 0 に戻る。
/// そのため画面の上に「いつからの数字か」を必ず出す。
/// 長い期間の傾向は「データベース使用状況」で見る。
/// </summary>
public sealed class DbLoadView : ViewBase
{
    private readonly DataGridView _features = Ui.Grid();
    private readonly DataGridView _tables = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill, Kind = ChartKind.HorizontalBar };

    private readonly ComboBox _sort = Ui.Combo(150);
    private readonly ComboBox _category = Ui.Combo(140);
    private readonly CheckBox _withFragment = new()
    {
        Text = "索引の断片化も調べる", Font = Ui.FontBase, AutoSize = true,
    };
    private readonly CheckBox _showTable = new()
    {
        Text = "テーブル名も出す", Font = Ui.FontBase, AutoSize = true,
    };

    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _since = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _note = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false,
        Dock = DockStyle.Top, Height = 34, Padding = new Padding(2, 6, 2, 0),
    };

    private readonly Panel _top = new() { Dock = DockStyle.Top, Height = 250, BackColor = Ui.Surface };

    private DbLoadResult _result = new();

    /// <summary>
    /// 絞り込んでいる機能。空ならすべて。
    ///
    /// DataGridView は一覧を作り直すと先頭行を勝手に選ぶので、
    /// 「選ばれているか」で判断すると常に先頭の機能だけになってしまう。
    /// 人が押したときだけ入れる。
    /// </summary>
    private string _featureFilter = "";

    public DbLoadView(Session session) : base(session)
    {
        var header = Ui.PageHeader("テーブル負荷状況",
            "どの機能がどれだけデータを持ち、どれだけ読み書きされているかを見ます。"
            + "読み書きの回数はデータベースが開いてからの累計です。");

        /*--- 操作 ---*/
        _sort.Items.AddRange(new object[] { "大きさ順", "行数順", "読み書き順", "1行あたり順", "機能順" });
        _sort.SelectedIndex = 0;
        _sort.SelectedIndexChanged += (_, _) => Fill();

        _category.SelectedIndexChanged += (_, _) => { _featureFilter = ""; Fill(); };
        _showTable.CheckedChanged += (_, _) => ApplyColumns();

        var reload = Ui.PrimaryButton("最新にする", 120);
        reload.Click += (_, _) => ReloadData();

        var take = Ui.NormalButton("記録を取る", 120);
        take.Click += (_, _) => TakeSnapshot();

        var csv = Ui.NormalButton("CSV 出力", 100);
        csv.Click += (_, _) => ExportCsv();

        var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[]
        {
            Label("並び"), _sort, Label("区分"), _category,
            _withFragment, _showTable, reload, take, csv,
        });
        bar.Controls.Add(flow);

        var right = new Panel { Dock = DockStyle.Right, Width = 420, BackColor = Color.White };
        _summary.Location = new Point(0, 4);
        _since.Location = new Point(0, 24);
        right.Controls.Add(_summary);
        right.Controls.Add(_since);
        bar.Controls.Add(right);
        _relayouts.Add(G9bLayout.ResponsiveBar(bar, flow, right, 48, 420, 46));

        /*--- 機能ごとのまとめ ---*/
        _features.Columns.AddRange(
            Ui.Col("Category", "区分", 100),
            Ui.Col("Feature", "機能", 200),
            Ui.Col("Tables", "表", 50, rightAlign: true),
            Ui.Col("Rows", "行数", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("Size", "大きさ", 110, rightAlign: true),
            Ui.Col("Share", "占める割合", 100, rightAlign: true),
            Ui.Col("Reads", "読み取り", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("Writes", "更新", 110, rightAlign: true, format: "#,##0"));
        /* 押した行の機能だけにする。同じ行をもう一度押すと元に戻す */
        _features.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _result.Features.Count) return;

            var key = _result.Features[e.RowIndex].FeatureKey;
            _featureFilter = _featureFilter == key ? "" : key;

            if (_featureFilter.Length == 0) _features.ClearSelection();
            Fill();
        };

        var featureCard = Ui.Card("機能ごと");
        featureCard.Dock = DockStyle.Fill;
        featureCard.Controls.Add(_features);

        _chart.Title = "大きさの上位";
        _chart.ValueSuffix = "MB";
        _chart.ShowLegend = false;
        _chart.ShowValues = true;

        var chartCard = Ui.Card("大きさの上位 (機能)");
        chartCard.Dock = DockStyle.Right;
        chartCard.Width = 460;
        chartCard.Controls.Add(_chart);

        var top = _top;
        top.Controls.Add(featureCard);
        top.Controls.Add(chartCard);

        /*--- テーブルごと ---*/
        _tables.Columns.AddRange(
            Ui.Col("Category", "区分", 90),
            Ui.Col("Feature", "機能", 170),
            Ui.Col("Role", "内容", 210),
            Ui.Col("Table", "テーブル", 180),
            Ui.Col("Rows", "行数", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Data", "データ", 90, rightAlign: true),
            Ui.Col("Index", "索引", 90, rightAlign: true),
            Ui.Col("Total", "合計", 90, rightAlign: true),
            Ui.Col("PerRow", "1行あたり", 110, rightAlign: true),
            Ui.Col("Reads", "読み取り", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Writes", "更新", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Last", "最終アクセス", 140),
            Ui.Col("Frag", "断片化", 80, rightAlign: true),
            Ui.Col("Warn", "注意", 260));

        var tableCard = Ui.Card("テーブルごと (上の機能を押すと、その機能だけになります)");
        tableCard.Dock = DockStyle.Fill;
        tableCard.Controls.Add(_tables);

        Controls.Add(tableCard);
        Controls.Add(top);
        Controls.Add(_note);
        Controls.Add(bar);
        Controls.Add(header);

        Resize += (_, _) => Relayout();

        ApplyColumns();
    }


    /*--- 幅・高さに合わせた組み替え ---*/

    private readonly List<Action<int>> _relayouts = new();

    /// <summary>
    /// 幅・高さに合わせて組み替える。
    /// C# 版の不具合を修正: 以前は狭い画面 (メイン画面の最小 1180×720) で、右の集計が最後のボタンに重なり、
    /// 下の一覧が見えなくなっていた。
    /// </summary>
    private void Relayout()
    {
        var w = ClientSize.Width - Padding.Horizontal;
        var h = ClientSize.Height - Padding.Vertical;
        if (w <= 0 || h <= 0) return;
        foreach (var r in _relayouts) r(w);
        _top.Height = G9bLayout.Scale(h, 578, 220, 828, 250);
    }

    private static Label Label(string text) => new()
    {
        Text = text, Font = Ui.FontBase, ForeColor = Ui.TextSub,
        AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    private void ApplyColumns()
    {
        _tables.Columns["Table"]!.Visible = _showTable.Checked;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() => _result = Session.DbStat.Load(_withFragment.Checked));

        /*--- 区分の選択肢。読み込むたびに作り直す ---*/
        var current = _category.SelectedItem as string;
        _category.Items.Clear();
        _category.Items.Add("すべて");
        foreach (var c in _result.Features.Select(f => f.CategoryName).Distinct().OrderBy(x => x))
            _category.Items.Add(c);
        _category.SelectedItem = current is not null && _category.Items.Contains(current) ? current : "すべて";

        _featureFilter = "";
        FillFeatures();
        _features.ClearSelection();
        Fill();

        _summary.Text = $"{_result.TableCount} 表 ／ {_result.TotalRows:N0} 行 ／ {Ui.Size(_result.TotalKb)}";
        _since.Text = _result.StatsAvailable
            ? $"読み書きの回数は {Since()} からの累計です"
            : "読み書きの回数は読めませんでした";

        _note.Text = _result.StatsNote ?? "";
        _note.Visible = _result.StatsNote is not null;
    }

    private string Since() =>
        _result.StatsSinceAt is null ? "(いつからか不明)"
        : $"{_result.StatsSinceAt:yyyy/MM/dd HH:mm}";

    private void FillFeatures()
    {
        _features.Rows.Clear();

        var total = Math.Max(1, _result.TotalKb);
        foreach (var f in _result.Features)
        {
            Ui.AddRow(_features,
                f.CategoryName, f.FeatureName, f.TableCount, f.RowCount,
                Ui.Size(f.TotalKb), $"{f.TotalKb * 100m / total:0.0}%", f.Reads, f.Writes);
        }

        /*--- グラフは上位 10 機能 ---*/
        var top = _result.Features.Take(10).ToList();
        _chart.SetData(
            top.Select(f => f.FeatureName),
            new ChartSeries("大きさ", ChartPanel.PaletteAt(0), top.Select(f => Math.Round(f.TotalKb / 1024m, 1))));
    }

    private void Fill()
    {
        _tables.Rows.Clear();

        var rows = _result.Tables.AsEnumerable();

        /*--- 区分で絞る ---*/
        if (_category.SelectedItem is string c && c != "すべて")
            rows = rows.Where(t => t.CategoryName == c);

        /*--- 機能を押していれば、その機能だけにする ---*/
        if (_featureFilter.Length > 0) rows = rows.Where(t => t.FeatureKey == _featureFilter);

        rows = _sort.SelectedIndex switch
        {
            1 => rows.OrderByDescending(t => t.RowCount),
            2 => rows.OrderByDescending(t => t.Access),
            3 => rows.OrderByDescending(t => t.BytesPerRow),
            4 => rows.OrderBy(t => t.CategoryName).ThenBy(t => t.FeatureName).ThenBy(t => t.TableName),
            _ => rows.OrderByDescending(t => t.TotalKb),
        };

        var warnRows = Session.DbStat.WarnRows;
        var warnKb = Session.DbStat.WarnKb;
        var warnFrag = Session.DbStat.WarnFragment;

        foreach (var t in rows)
        {
            var index = Ui.AddRow(_tables,
                t.CategoryName, t.FeatureName, t.Role, t.TableName,
                t.RowCount, Ui.Size(t.DataKb), Ui.Size(t.IndexKb), Ui.Size(t.TotalKb),
                t.RowCount > 0 ? $"{t.BytesPerRow:N0} B" : "—",
                t.Reads, t.Writes,
                t.LastAccessAt?.ToString("yyyy/MM/dd HH:mm") ?? "—",
                t.MaxFragmentPercent is null ? "—" : $"{t.MaxFragmentPercent:0.0}%",
                Warning(t, warnRows, warnKb, warnFrag));

            if (t.FeatureName == "(未分類)")
                _tables.Rows[index].DefaultCellStyle.ForeColor = Ui.Danger;
        }
    }

    /// <summary>気にしたほうがよい点を 1 つの文にする。無ければ空。</summary>
    private static string Warning(TableLoad t, int warnRows, int warnKb, int warnFrag)
    {
        var notes = new List<string>();

        if (t.RowCount >= warnRows) notes.Add($"行数が多い ({t.RowCount:N0} 行)");
        if (t.TotalKb >= warnKb) notes.Add($"大きい ({Ui.Size(t.TotalKb)})");
        if (t.MaxFragmentPercent >= warnFrag) notes.Add($"索引の断片化 {t.MaxFragmentPercent:0.0}%");

        /* 索引が 1 つ (主キーだけ) で、よく読まれていて、しかも大きい。
           読み方の割に索引が少ないので、遅くなりやすい */
        if (t.IndexCount <= 1 && t.Reads > 0 && t.TotalKb >= warnKb / 4)
            notes.Add("索引が主キーだけ");

        if (t.FeatureName == "(未分類)") notes.Add("対応表に載っていない");

        return string.Join(" / ", notes);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void TakeSnapshot()
    {
        if (!TryRun(() => Session.DbStat.Take(Session.CurrentUser, "テーブル負荷状況から"))) return;

        Ui.Info(this, "いまの使用状況を記録しました。\n"
                    + "「データベース使用状況」で、前の記録との差を見られます。");
    }

    private void ExportCsv()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"テーブル負荷状況_{DateTime.Now:yyyyMMdd_HHmm}.csv",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Run(() => Ui.ExportGridToCsv(_tables, dialog.FileName));
        Ui.Info(this, $"{dialog.FileName} に出力しました。");
    }
}
