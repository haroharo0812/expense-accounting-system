using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// データベース使用状況。
///
/// いまの値を見るだけなら「テーブル負荷状況」で足りる。
/// この画面は<b>記録を残して、いつからどれだけ増えたか</b>を見るためのもの。
///
/// 記録が要る理由は 2 つ。
///   ・読み書きの回数はデータベースが閉じると 0 に戻る
///     (AUTO_CLOSE が有効だと、最後の接続が切れた時点で消える)
///   ・行数と大きさは「いまいくつか」しか分からず、増え方が分からない
///
/// 2 つの記録を選ぶと差が出る。読み書きの回数が途中で 0 に戻っていたら
/// それと分かるように印を付ける。
/// </summary>
public sealed class DbUsageView : ViewBase
{
    private readonly DataGridView _snapshots = Ui.Grid();
    private readonly DataGridView _growth = Ui.Grid();
    private readonly DataGridView _files = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill, Kind = ChartKind.Line };

    private readonly ComboBox _from = Ui.Combo(230);
    private readonly ComboBox _to = Ui.Combo(230);
    private readonly TextBox _note = Ui.Text(240);

    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _forecast = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly Panel _top = new() { Dock = DockStyle.Top, Height = 260, BackColor = Ui.Surface };

    private List<DbSnapshot> _rows = new();

    public DbUsageView(Session session) : base(session)
    {
        var header = Ui.PageHeader("データベース使用状況",
            "使用状況を記録して残します。2 つの記録を選ぶと、その間にどれだけ増えたかが分かります。");

        /*--- 操作 ---*/
        var take = Ui.PrimaryButton("いま記録する", 130);
        take.Click += (_, _) => Take();

        var compare = Ui.NormalButton("比べる", 100);
        compare.Click += (_, _) => Compare();

        var delete = Ui.NormalButton("記録を消す", 110);
        delete.Click += (_, _) => DeleteSelected();

        var csv = Ui.NormalButton("CSV 出力", 100);
        csv.Click += (_, _) => ExportCsv();

        var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[]
        {
            Label("メモ"), _note, take, Label("　比べる"), _from, Label("→"), _to, compare, delete, csv,
        });
        bar.Controls.Add(flow);

        var right = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Color.White };
        _summary.Location = new Point(0, 4);
        _forecast.Location = new Point(0, 24);
        right.Controls.Add(_summary);
        right.Controls.Add(_forecast);
        bar.Controls.Add(right);
        _relayouts.Add(G9bLayout.ResponsiveBar(bar, flow, right, 48, 380, 46));

        /*--- 記録の一覧 ---*/
        _snapshots.Columns.AddRange(
            Ui.Col("No", "記録番号", 130),
            Ui.Col("At", "日時", 140),
            Ui.Col("By", "取り方", 70),
            Ui.Col("Tables", "表", 50, rightAlign: true),
            Ui.Col("Rows", "行数", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("Total", "テーブル合計", 110, rightAlign: true),
            Ui.Col("Data", "データファイル", 130, rightAlign: true),
            Ui.Col("DataUsed", "うち使用", 150, rightAlign: true),
            Ui.Col("Free", "空き", 100, rightAlign: true),
            Ui.Col("Log", "ログファイル", 140, rightAlign: true),
            Ui.Col("Reads", "読み取り", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Writes", "更新", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("User", "実行者", 100),
            Ui.Col("Note", "メモ", 220));

        var listCard = Ui.Card("記録の一覧 (新しい順)");
        listCard.Dock = DockStyle.Fill;
        listCard.Controls.Add(_snapshots);

        _chart.Title = "テーブル合計の推移";
        _chart.ValueSuffix = "MB";
        _chart.ShowLegend = true;

        var chartCard = Ui.Card("推移");
        chartCard.Dock = DockStyle.Right;
        chartCard.Width = 460;
        chartCard.Controls.Add(_chart);

        var top = _top;
        top.Controls.Add(listCard);
        top.Controls.Add(chartCard);

        /*--- 差 ---*/
        _growth.Columns.AddRange(
            Ui.Col("Category", "区分", 90),
            Ui.Col("Feature", "機能", 180),
            Ui.Col("Role", "内容", 220),
            Ui.Col("FromRows", "前の行数", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("ToRows", "後の行数", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("RowDelta", "増えた行数", 110, rightAlign: true, format: "#,##0;△#,##0"),
            Ui.Col("RowPercent", "増加率", 80, rightAlign: true),
            Ui.Col("KbDelta", "増えた大きさ", 120, rightAlign: true),
            Ui.Col("Reads", "期間中の読み取り", 130, rightAlign: true, format: "#,##0"),
            Ui.Col("Writes", "期間中の更新", 120, rightAlign: true, format: "#,##0"),
            Ui.Col("Reset", "注記", 220));

        /*--- ファイル ---*/
        _files.Columns.AddRange(
            Ui.Col("Name", "ファイル", 200),
            Ui.Col("Type", "種類", 80),
            Ui.Col("Size", "確保済み", 110, rightAlign: true),
            Ui.Col("Used", "使用", 110, rightAlign: true),
            Ui.Col("Free", "空き", 110, rightAlign: true),
            Ui.Col("Max", "上限", 110, rightAlign: true),
            Ui.Col("Path", "場所", 520));

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Ui.FontBase };
        tabs.TabPages.Add(Tab("2 つの記録の差", _growth));
        tabs.TabPages.Add(Tab("いまのファイル", _files));

        var bottom = Ui.Card();
        bottom.Dock = DockStyle.Fill;
        bottom.Controls.Add(tabs);

        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(bar);
        Controls.Add(header);

        Resize += (_, _) => Relayout();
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
        _top.Height = G9bLayout.Scale(h, 578, 220, 828, 260);
    }

    private static TabPage Tab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(8) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    private static Label Label(string text) => new()
    {
        Text = text, Font = Ui.FontBase, ForeColor = Ui.TextSub,
        AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() => _rows = Session.DbStat.ListSnapshots());

        FillSnapshots();
        FillFiles();
        FillChoices();
        FillChart();

        var latest = _rows.FirstOrDefault();
        _summary.Text = latest is null
            ? "まだ記録がありません。[いま記録する] を押してください。"
            : $"最新 {latest.TakenAt:yyyy/MM/dd HH:mm} ／ "
              + $"{latest.TotalRows:N0} 行 ／ {Ui.Size(latest.TotalKb)}"
              + $" ／ 記録 {_rows.Count} 件";

        _forecast.Text = Forecast();

        /* 開いた時点で、いちばん古い記録と最新の記録の差を出しておく。
           いちばん見たいのがそこなので、押させる手間を省く。
           比べた結果は _forecast に上書きするので、最後に呼ぶ */
        if (_rows.Count >= 2) Compare();
    }

    /// <summary>いちばん古い記録と最新の記録から、増え方をひとこと。</summary>
    private string Forecast()
    {
        if (_rows.Count < 2) return "記録が 2 件以上あると、増え方を出します。";

        var to = _rows.First();
        var from = _rows.Last();
        var days = Math.Max(0, (to.TakenAt.Date - from.TakenAt.Date).Days);
        if (days <= 0) return "同じ日の記録しかないため、増え方はまだ出せません。";

        var perDay = (to.TotalKb - from.TotalKb) / (decimal)days;
        if (perDay <= 0) return $"この {days} 日で、テーブルの合計は増えていません。";

        var until = to.DataFreeKb / perDay;
        return $"この {days} 日で 1 日あたり {Ui.Size((long)perDay)} 増えています"
             + $" (いまの空きだと約 {(int)until:N0} 日ぶん)";
    }

    private void FillSnapshots()
    {
        _snapshots.Rows.Clear();

        foreach (var s in _rows)
        {
            Ui.AddRow(_snapshots,
                s.SnapshotNo,
                s.TakenAt.ToString("yyyy/MM/dd HH:mm"),
                s.TakenByName,
                s.TableCount,
                s.TotalRows,
                Ui.Size(s.TotalKb),
                Ui.Size(s.DataSizeKb),
                $"{Ui.Size(s.DataUsedKb)} ({s.DataUsedPercent:0.0}%)",
                Ui.Size(s.DataFreeKb),
                $"{Ui.Size(s.LogSizeKb)} ({s.LogUsedPercent:0.0}%)",
                s.StatsAvailable ? s.TotalReads : 0,
                s.StatsAvailable ? s.TotalWrites : 0,
                s.TakenByUserName ?? "",
                s.Note ?? "");
        }
    }

    private void FillFiles()
    {
        _files.Rows.Clear();

        foreach (var f in Session.DbStat.Files())
        {
            Ui.AddRow(_files,
                f.Name,
                f.TypeDesc == "LOG" ? "ログ" : "データ",
                Ui.Size(f.SizeKb),
                Ui.Size(f.UsedKb),
                Ui.Size(f.FreeKb),
                f.Unlimited ? "無制限" : Ui.Size(f.MaxSizeKb),
                f.PhysicalName);
        }
    }

    private void FillChoices()
    {
        var oldFrom = _from.SelectedIndex;
        var oldTo = _to.SelectedIndex;

        _from.Items.Clear();
        _to.Items.Clear();

        foreach (var s in _rows)
        {
            var label = $"{s.TakenAt:yyyy/MM/dd HH:mm}  {s.SnapshotNo}";
            _from.Items.Add(label);
            _to.Items.Add(label);
        }

        if (_rows.Count >= 2)
        {
            /* 既定は「いちばん古い → 最新」。いちばん知りたいのがそこなので */
            _from.SelectedIndex = oldFrom >= 0 && oldFrom < _rows.Count ? oldFrom : _rows.Count - 1;
            _to.SelectedIndex = oldTo >= 0 && oldTo < _rows.Count ? oldTo : 0;
        }
    }

    private void FillChart()
    {
        /* 記録は新しい順に並んでいるので、グラフは古い順に直す */
        var ordered = _rows.AsEnumerable().Reverse().TakeLast(24).ToList();

        if (ordered.Count == 0)
        {
            _chart.Clear();
            return;
        }

        _chart.SetData(
            ordered.Select(s => s.TakenAt.ToString("MM/dd")),
            new ChartSeries("テーブル合計", ChartPanel.PaletteAt(0),
                            ordered.Select(s => Math.Round(s.TotalKb / 1024m, 1))) { AsLine = true },
            new ChartSeries("データファイル", ChartPanel.PaletteAt(1),
                            ordered.Select(s => Math.Round(s.DataSizeKb / 1024m, 1))) { AsLine = true });
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Take()
    {
        if (!TryRun(() => Session.DbStat.Take(Session.CurrentUser, _note.Text))) return;

        _note.Clear();
        ReloadData();
    }

    private void Compare()
    {
        if (_from.SelectedIndex < 0 || _to.SelectedIndex < 0)
        {
            Ui.Info(this, "比べる 2 つの記録を選んでください。");
            return;
        }

        if (_from.SelectedIndex == _to.SelectedIndex)
        {
            Ui.Info(this, "同じ記録どうしは比べられません。");
            return;
        }

        DbGrowthResult? result = null;
        if (!TryRun(() => result = Session.DbStat.Compare(
                _rows[_from.SelectedIndex].SnapshotId, _rows[_to.SelectedIndex].SnapshotId))) return;

        FillGrowth(result!);
    }

    private void FillGrowth(DbGrowthResult g)
    {
        _growth.Rows.Clear();

        foreach (var r in g.Rows)
        {
            var index = Ui.AddRow(_growth,
                r.CategoryName, r.FeatureName, r.Role,
                r.FromRows, r.ToRows, r.RowDelta,
                $"{r.RowPercent:0.0}%",
                SizeText.Delta(r.KbDelta),
                r.Reads, r.Writes,
                r.CounterReset ? "読み書きの回数が途中で 0 に戻っています" : "");

            if (r.RowDelta > 0) _growth.Rows[index].DefaultCellStyle.ForeColor = Ui.TextMain;
            else if (r.RowDelta < 0) _growth.Rows[index].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        var days = g.Days;
        var perDay = g.KbPerDay;
        var until = g.DaysUntilFull;

        _forecast.Text =
            $"{g.From.TakenAt:yyyy/MM/dd} → {g.To.TakenAt:yyyy/MM/dd} ({days} 日) ／ "
            + $"行 {g.RowDelta:+#,##0;△#,##0;±0} ／ {SizeText.Delta(g.KbDelta)}"
            + (perDay is null ? "" : $" ／ 1 日 {Ui.Size((long)perDay.Value)}")
            + (until is null ? "" : $" ／ 空きまで約 {until:N0} 日");
    }

    private void DeleteSelected()
    {
        if (_snapshots.CurrentRow is not { Index: >= 0 } row || row.Index >= _rows.Count) return;

        var target = _rows[row.Index];
        if (!Ui.Confirm(this, $"{target.SnapshotNo} ({target.TakenAt:yyyy/MM/dd HH:mm}) の記録を消します。"
                            + "\nよろしいですか?")) return;

        if (!TryRun(() => Session.DbStat.DeleteSnapshot(Session.CurrentUser, target.SnapshotId))) return;

        ReloadData();
    }

    private void ExportCsv()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"データベース使用状況_{DateTime.Now:yyyyMMdd_HHmm}.csv",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Run(() => Ui.ExportGridToCsv(_snapshots, dialog.FileName));
        Ui.Info(this, $"{dialog.FileName} に出力しました。");
    }
}
