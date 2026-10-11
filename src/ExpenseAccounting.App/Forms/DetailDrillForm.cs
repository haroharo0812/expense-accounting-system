using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 集計から明細へ降りるための画面。
///
/// 集計画面はどれも「会計年度・期間・科目・部門」で数字を出しているので、
/// その座標を渡せば、その数字を作っている仕訳明細が出る。
///
/// 合計が集計の数字と合うかを下に出し、その場で確かめられるようにしている。
/// 合わなければ、集計か明細のどちらかに漏れがあるということになる。
/// </summary>
public sealed class DetailDrillForm : Form
{
    private readonly Session _session;
    private readonly DetailFilter _filter;
    private readonly decimal? _expected;

    /// <summary>損益振替 (TRANSFER) の仕訳を含めるか。集計 (試算表の「決算振替を含む」) と揃える。</summary>
    private readonly bool _includeTransfer;

    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _foot = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
    };
    private readonly Label _range = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
    };
    private readonly CheckBox _showAll = new()
    {
        Text = "すべての伝票を見る (経費・請求・発注も含む)",
        AutoSize = true, Font = Ui.FontBase,
    };

    private List<DetailRow> _rows = new();

    /// <param name="expected">集計側の数字。渡すと突き合わせを表示する。</param>
    /// <param name="includeTransfer">
    /// 損益振替 (TRANSFER) の仕訳を含めるか。集計側の条件と同じにする (次期繰越 (CARRY) は集計と同じく常に除く)。
    /// </param>
    public DetailDrillForm(Session session, DetailFilter filter, string title, decimal? expected = null,
                           bool includeTransfer = true)
    {
        _session = session;
        _filter = filter;
        _expected = expected;
        _includeTransfer = includeTransfer;

        Text = $"明細 : {title}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1120, 640);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Ui.ApplyIcon(this);

        Build();
        Load += (_, _) => LoadRows();
    }

    private void Build()
    {
        _grid.Columns.AddRange(
            Ui.Col("SlipDate", "日付", 95),
            Ui.Col("SourceType", "種類", 85),
            Ui.Col("SlipNo", "伝票番号", 150),
            Ui.Col("Account", "科目", 140),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 160),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Description", "摘要", 300));

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);
        _grid.Dock = DockStyle.Fill;

        var top = new Panel
        {
            Dock = DockStyle.Top, Height = 34, BackColor = Ui.Surface,
            Padding = new Padding(12, 6, 12, 6),
        };
        _range.Location = new Point(14, 8);
        _showAll.Location = new Point(440, 7);
        _showAll.CheckedChanged += (_, _) => LoadRows();
        top.Controls.Add(_range);
        top.Controls.Add(_showAll);

        var bottom = new Panel
        {
            Dock = DockStyle.Bottom, Height = 46, BackColor = Ui.Surface,
            Padding = new Padding(12, 8, 12, 8),
        };
        _foot.Location = new Point(14, 14);
        bottom.Controls.Add(_foot);

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Location = new Point(860, 8);
        csv.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        csv.Click += (_, _) => ExportCsv();

        var close = Ui.PrimaryButton("閉じる", 100);
        close.Location = new Point(970, 8);
        close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        close.Click += (_, _) => Close();

        bottom.Controls.Add(csv);
        bottom.Controls.Add(close);

        /* Dock=Fill を最初に足す */
        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(top);

        CancelButton = close;
    }

    private void LoadRows()
    {
        try
        {
            /* 「すべての伝票」を選ぶと、経費や請求の明細まで広げる */
            _filter.Sources = _showAll.Checked
                ? new List<string>()
                : new List<string> { Codes.SrcJournal };

            DetailResult result = new();
            Ui.Busy(this, () => result = _session.DetailSearch.DrillDown(_filter, _includeTransfer));

            _rows = result.Rows;
            _grid.Rows.Clear();

            foreach (var r in _rows)
            {
                Ui.AddRow(_grid,
                    r.SlipDate.ToString("yyyy-MM-dd"), r.SourceTypeName, r.SlipNo,
                    r.AccountName, r.DeptName, r.PartnerName, r.Amount, r.Description);
            }

            _range.Text = $"{result.RangeFrom:yyyy-MM-dd} 〜 {result.RangeTo:yyyy-MM-dd}"
                + (_filter.AccountCode is null ? "" : $"　科目 {_filter.AccountCode}")
                + (_filter.DeptCode is null ? "" : $"　部門 {_filter.DeptCode}");

            var text = $"{result.Count:N0} 件 / 合計 {result.TotalAmount:N0} 円";
            if (result.HasMore) text += $"   (上限 {result.Limit:N0} 件まで表示)";

            if (_expected is decimal exp && !_showAll.Checked)
            {
                var diff = result.TotalAmount - exp;
                text += diff == 0m ? "　　集計と一致" : $"　　集計との差 {diff:N0} 円";
                _foot.ForeColor = diff == 0m ? Ui.Accent : Ui.Danger;
            }
            else
            {
                _foot.ForeColor = Ui.TextSub;
            }

            _foot.Text = text;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void ExportCsv()
    {
        if (_rows.Count == 0) return;

        using var dlg = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"明細_{DateTime.Today:yyyyMMdd}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var lines = new List<string>
            {
                "日付,種類,伝票番号,科目コード,科目,部門,取引先,金額,消費税,摘要",
            };

            foreach (var r in _rows)
            {
                lines.Add(string.Join(",", new[]
                {
                    r.SlipDate.ToString("yyyy-MM-dd"), Csv(r.SourceTypeName), Csv(r.SlipNo),
                    Csv(r.AccountCode), Csv(r.AccountName), Csv(r.DeptName), Csv(r.PartnerName),
                    r.Amount.ToString("0"), r.TaxAmount.ToString("0"), Csv(r.Description),
                }));
            }

            File.WriteAllLines(dlg.FileName, lines,
                System.Text.Encoding.GetEncoding("shift_jis"));

            Ui.Info(this, $"{_rows.Count:N0} 件を書き出しました。\n{dlg.FileName}");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>CSV の 1 項目。区切りや引用符が入っていたら囲む。</summary>
    private static string Csv(string? v)
    {
        var s = v ?? "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }
}
