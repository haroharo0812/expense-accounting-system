using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 分析用データのコピー。
/// 集計を業務用のデータベースで回すと入力と取り合いになるため、
/// 分析に要るテーブルとビューを別のインスタンス (または別のデータベース) へ写す。
/// </summary>
public sealed class BiExportView : ViewBase
{
    private readonly DataGridView _snapshots = Ui.Grid();
    private readonly DataGridView _tables = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(130);
    private readonly Label _target = new() { Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _progress = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<BiSnapshot> _rows = new();

    public BiExportView(Session session) : base(session)
    {
        _summary.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        _target.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        var header = Ui.PageHeader("分析用データのコピー",
            "分析に使うテーブルとビューを、別のインスタンスへ写します。コピー先は毎回作り直します。");

        var card = Ui.Card("実行履歴");
        card.Dock = DockStyle.Fill;

        _snapshots.Columns.AddRange(
            Ui.Col("Started", "開始", 140),
            Ui.Col("Target", "コピー先", 300),
            Ui.Col("Year", "対象年度", 80),
            Ui.Col("Tables", "対象数", 70, rightAlign: true),
            Ui.Col("Rows", "行数", 100, rightAlign: true),
            Ui.Col("Elapsed", "所要", 80, rightAlign: true),
            Ui.Col("Status", "結果", 70),
            Ui.Col("User", "実行者", 110),
            Ui.Col("Error", "エラー", 320));
        _snapshots.SelectionChanged += (_, _) => LoadTables();
        card.Controls.Add(_snapshots);

        var tableCard = Ui.Card("対象ごとの結果");
        tableCard.Dock = DockStyle.Bottom;
        tableCard.Height = 240;

        _tables.Columns.AddRange(
            Ui.Col("Name", "対象", 240),
            Ui.Col("Rows", "行数", 110, rightAlign: true),
            Ui.Col("Ms", "所要 (ms)", 100, rightAlign: true),
            Ui.Col("Error", "エラー", 500));
        tableCard.Controls.Add(_tables);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(tableCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var label = Ui.Caption("コピー先");
        label.Location = new Point(12, 12);
        panel.Controls.Add(label);

        _target.Location = new Point(80, 12);
        panel.Controls.Add(_target);

        var yearLabel = Ui.Caption("対象年度");
        _yearLabel = yearLabel;
        _filter = panel;
        yearLabel.Location = new Point(12, 40);
        panel.Controls.Add(yearLabel);

        _year.Location = new Point(80, 36);
        panel.Controls.Add(_year);

        _progress.Location = new Point(230, 42);
        panel.Controls.Add(_progress);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var run = Ui.PrimaryButton("コピーを実行", 130);
        run.Click += (_, _) => Run();

        var test = Ui.NormalButton("接続を確認", 110);
        test.Click += (_, _) => TestConnection();

        var refresh = Ui.NormalButton("再表示", 90);
        refresh.Click += (_, _) => ReloadData();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { run, test, refresh, csv });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 620, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        _bottom = bottom;
        _buttons = flow;
        _right = right;
        return bottom;
    }

    private Panel? _filter;
    private Label? _yearLabel;
    private Panel? _bottom;
    private Control? _buttons;
    private Panel? _right;

    /// <summary>
    /// 狭い画面への対応 (C# 版の不具合を修正: コピー先の説明を 1 行で出していて、対象が多いと右端で切れていた)。
    /// コピー先の説明は幅に合わせて折り返し、直近の実行の説明はボタンの下の段へ回す。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_filter is not null && _yearLabel is not null && _bottom is not null && _right is not null && _buttons is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var room = Math.Max(200, width - 80 - 14);
            if (_target.MaximumSize.Width != room) _target.MaximumSize = new Size(room, 0);
            var extra = Math.Max(0, _target.Height - _yearLabel.Height);
            RowWrap.Move(_yearLabel, 12, 40 + extra);
            RowWrap.Move(_year, 80, 36 + extra);
            RowWrap.Move(_progress, 230, 42 + extra);
            RowWrap.Height(_filter, 70 + extra);

            var narrow = RowWrap.Stack(_bottom, _right, 620, _summary.Width, _buttons, 48, 32, width);
            RowWrap.Move(_summary, 0, narrow ? 6 : 16);
        }
        base.OnLayout(e);
    }

    public override void ReloadData()
    {
        var target = Session.BiExport.LoadTarget();
        _target.Text = $"{target.Description}   対象 {target.Tables.Count} 件 : {string.Join(", ", target.Tables)}";

        if (_year.Items.Count == 0)
        {
            _year.Items.Add("すべての年度");
            foreach (var y in Session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y))
                _year.Items.Add(y);
            _year.SelectedIndex = 0;
        }

        _rows = Ui.BusyResult(this, () => Session.BiExport.ListSnapshots());

        _snapshots.Rows.Clear();
        foreach (var s in _rows)
        {
            var i = _snapshots.Rows.Add(
                s.StartedAt.ToString("yyyy/MM/dd HH:mm"), s.TargetText,
                s.FiscalYear?.ToString() ?? "すべて", s.TableCount, $"{s.RowCountTotal:N0}",
                s.ElapsedText, s.StatusName, s.CreatedByName ?? "", s.ErrorMessage ?? "");

            _snapshots.Rows[i].Tag = s.SnapshotId;

            if (!s.IsSuccess && s.Status != Codes.SnapRunning)
                _snapshots.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        _summary.Text = _rows.Count == 0
            ? "まだコピーを実行していません。「コピーを実行」を押します。"
            : $"直近の実行 : {_rows[0].StartedAt:yyyy/MM/dd HH:mm} {_rows[0].StatusName} "
              + $"({_rows[0].TableCount} 件 / {_rows[0].RowCountTotal:N0} 行 / {_rows[0].ElapsedText})";
        PerformLayout();

        LoadTables();
    }

    private void LoadTables()
    {
        _tables.Rows.Clear();
        if (_snapshots.CurrentRow?.Tag is not int id) return;

        var snapshot = Session.BiExport.GetSnapshot(id);
        if (snapshot is null) return;

        foreach (var t in snapshot.Tables)
        {
            var i = _tables.Rows.Add(t.TableName, $"{t.RowCountCopied:N0}", t.ElapsedMs, t.ErrorMessage ?? "");
            if (!t.IsSuccess) _tables.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }
    }

    private void TestConnection()
    {
        var target = Session.BiExport.LoadTarget();
        var (ok, message) = Ui.BusyResult(this, () => Session.BiExport.TestConnection(target));

        if (ok) Ui.Info(this, message);
        else Ui.Error(this, message);
    }

    private void Run()
    {
        if (!BiExportService.CanRun(Session.CurrentUser))
        {
            Ui.Warn(this, "分析用データのコピーは経理・システム管理者だけが実行できます。");
            return;
        }

        var target = Session.BiExport.LoadTarget();
        var year = _year.SelectedItem is int y ? (int?)y : null;

        if (!Ui.Confirm(this,
            $"次の場所へデータをコピーします。\n\n{target.Description}\n"
            + $"対象 : {string.Join(", ", target.Tables)}\n"
            + $"年度 : {(year is null ? "すべて" : $"{year}年度")}\n\n"
            + "コピー先の同名テーブルは作り直されます。よろしいですか?"))
        {
            return;
        }

        try
        {
            _progress.Text = "コピーを開始しています ...";
            Application.DoEvents();

            var snapshot = Ui.BusyResult(this, () => Session.BiExport.Export(
                Session.CurrentUser, target, year,
                progress: text =>
                {
                    _progress.Text = text;
                    Application.DoEvents();
                }));

            _progress.Text = "";
            ReloadData();

            if (snapshot.IsSuccess)
            {
                Ui.Info(this,
                    $"コピーが完了しました。\n\n"
                    + $"コピー先 : {snapshot.TargetText}\n"
                    + $"対象 {snapshot.TableCount} 件 / {snapshot.RowCountTotal:N0} 行 / {snapshot.ElapsedText}");
            }
            else
            {
                Ui.Warn(this, $"一部の対象でエラーが発生しました。\n\n{snapshot.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            _progress.Text = "";
            ReloadData();
            Ui.ShowException(this, ex);
        }
    }

    private void Export()
    {
        if (_rows.Count == 0)
        {
            Ui.Warn(this, "出力する履歴がありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"分析用データのコピー履歴_{DateTime.Today:yyyyMMdd}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_snapshots, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}
