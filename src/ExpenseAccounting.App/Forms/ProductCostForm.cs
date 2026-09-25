using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 製造ロットの原価を、商品の標準原価へ引き継ぐ。
///
/// 完成したロットには実際にかかった原価が付いている。
/// それを商品の原価に反映しないと、店で売ったときの粗利が
/// いつまでも標準原価のまま計算され、実際とずれ続ける。
///
/// 引き継ぎ方は 2 つ。
///   直近ロット : いちばん新しいロットの単価をそのまま使う (材料費の動きに追いつく)
///   加重平均   : 完成したロット全体の平均を使う (1 本の特異なロットに振り回されない)
/// どちらが正しいということはないので、選べるようにしてある。
/// </summary>
public sealed class ProductCostForm : Form
{
    private readonly Session _session;

    private readonly ComboBox _method = Ui.Combo(160);
    private readonly DataGridView _candidates = Ui.Grid();
    private readonly DataGridView _history = Ui.Grid();
    private readonly Label _note = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
        Dock = DockStyle.Top, Height = 32, Padding = new Padding(2, 6, 2, 0),
    };

    private List<ProductCostCandidate> _list = new();
    private bool _applied;

    private static readonly (string Value, string Label)[] Methods =
    {
        (Codes.CostMethodLatest,  "直近ロット"),
        (Codes.CostMethodAverage, "加重平均"),
    };

    public ProductCostForm(Session session)
    {
        _session = session;

        Text = "製造原価を商品原価へ反映";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1080, 640);
        MinimumSize = new Size(900, 560);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildBar());
        Controls.Add(Ui.PageHeader("製造原価を商品原価へ反映",
            "完成したロットの単価を、商品の標準原価として引き継ぎます。差が無い商品は出ません。"));

        LoadData();
    }

    private Panel BuildBar()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.White, Padding = new Padding(14, 8, 14, 0) };

        foreach (var (_, label) in Methods) _method.Items.Add(label);
        var current = _session.Spa.CostMethod;
        _method.SelectedIndex = Math.Max(0, Array.FindIndex(Methods, m => m.Value == current));
        _method.SelectedIndexChanged += (_, _) => LoadData();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[]
        {
            new Label { Text = "引き継ぎ方", Font = Ui.FontBase, ForeColor = Ui.TextSub,
                        AutoSize = true, Margin = new Padding(0, 8, 4, 0) },
            _method,
        });
        bar.Controls.Add(flow);

        return bar;
    }

    private Control BuildBody()
    {
        _candidates.Columns.AddRange(
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 240),
            Ui.Col("Lots", "完成ロット", 90, rightAlign: true, format: "#,##0"),
            Ui.Col("Qty", "完成数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Before", "いまの原価", 110, rightAlign: true, format: "#,##0.00"),
            Ui.Col("After", "引き継ぎ後", 110, rightAlign: true, format: "#,##0.00"),
            Ui.Col("Diff", "差", 110, rightAlign: true, format: "#,##0.00"),
            Ui.Col("Rate", "変化率", 80, rightAlign: true),
            Ui.Col("Lot", "直近ロット", 130),
            Ui.Col("Finish", "完成日", 100));
        _candidates.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Apply(); };

        var candidateCard = Ui.Card("引き継げる商品 (行を選んで [反映する])");
        candidateCard.Dock = DockStyle.Fill;
        candidateCard.Controls.Add(_candidates);
        candidateCard.Controls.Add(_note);

        _history.Columns.AddRange(
            Ui.Col("At", "反映日時", 140),
            Ui.Col("Name", "商品", 240),
            Ui.Col("Before", "前の原価", 110, rightAlign: true, format: "#,##0.00"),
            Ui.Col("After", "後の原価", 110, rightAlign: true, format: "#,##0.00"),
            Ui.Col("Rate", "変化率", 80, rightAlign: true),
            Ui.Col("Method", "引き継ぎ方", 110),
            Ui.Col("Lot", "もとのロット", 130),
            Ui.Col("User", "実施者", 110));

        var historyCard = Ui.Card("これまでの反映");
        historyCard.Dock = DockStyle.Bottom;
        historyCard.Height = 220;
        historyCard.Controls.Add(_history);

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };
        body.Controls.Add(candidateCard);
        body.Controls.Add(historyCard);
        return body;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var apply = Ui.PrimaryButton("反映する", 110);
        apply.Click += (_, _) => Apply();

        var all = Ui.NormalButton("すべて反映", 120);
        all.Click += (_, _) => ApplyAll();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = _applied ? DialogResult.OK : DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { apply, all, close });
        bottom.Controls.Add(flow);

        return bottom;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private string Method() => Methods[Math.Max(0, _method.SelectedIndex)].Value;

    private void LoadData()
    {
        var method = Method();

        try
        {
            Ui.Busy(this, () => _list = _session.Spa.ListCostCandidates(method));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _candidates.Rows.Clear();
        foreach (var c in _list)
        {
            var after = c.NewCostFor(method);
            var diff = c.DiffFor(method);
            var rate = c.StandardCost == 0 ? 0 : Math.Round(diff * 100m / c.StandardCost, 1);

            var index = Ui.AddRow(_candidates,
                c.ProductCode, c.ProductName, c.LotCount, c.CompletedQty,
                c.StandardCost, after, diff,
                c.StandardCost == 0 ? "-" : $"{rate:0.0}%",
                c.LatestLotNo ?? "", c.LatestFinishDate?.ToString("yyyy/MM/dd") ?? "");

            // 原価が上がる (粗利が減る) 行は目立たせる
            if (diff > 0) _candidates.Rows[index].Cells["Diff"].Style.ForeColor = Ui.Danger;
        }

        _note.Text = _list.Count == 0
            ? "引き継ぐものはありません。完成したロットが無いか、既に同じ原価になっています。"
            : $"{_list.Count} 件の商品で、いまの標準原価と完成ロットの単価が違います。";

        LoadHistory();
    }

    private void LoadHistory()
    {
        _history.Rows.Clear();

        List<ProductCostApply> rows = new();
        try
        {
            Ui.Busy(this, () => rows = _session.Spa.ListCostHistory());
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        foreach (var h in rows)
        {
            Ui.AddRow(_history,
                h.AppliedAt.ToString("yyyy/MM/dd HH:mm"), h.ProductName ?? h.ProductCode,
                h.BeforeCost, h.AfterCost,
                h.BeforeCost == 0 ? "-" : $"{h.DiffRate:0.0}%",
                h.MethodName, h.LotNo ?? "", h.AppliedByName ?? "");
        }
    }

    /*================================================================
     * 反映
     *==============================================================*/

    private void Apply()
    {
        var index = _candidates.CurrentRow?.Index ?? -1;
        if (index < 0 || index >= _list.Count) { Ui.Warn(this, "商品を選んでください。"); return; }

        var c = _list[index];
        var method = Method();

        if (!Ui.Confirm(this,
            $"{c.ProductName} の標準原価を {c.StandardCost:N2} → {c.NewCostFor(method):N2} に変えます。よろしいですか。"))
            return;

        try
        {
            Ui.Busy(this, () => _session.Spa.ApplyCost(_session.CurrentUser, c.ProductCode, method));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _applied = true;
        LoadData();
    }

    private void ApplyAll()
    {
        if (_list.Count == 0) { Ui.Warn(this, "引き継ぐものがありません。"); return; }

        var method = Method();
        if (!Ui.Confirm(this, $"{_list.Count} 件すべての標準原価を、{Codes.CostMethodName(method)} で書き換えます。よろしいですか。"))
            return;

        var failed = new List<string>();

        try
        {
            Ui.Busy(this, () =>
            {
                foreach (var c in _list.ToList())
                {
                    try
                    {
                        _session.Spa.ApplyCost(_session.CurrentUser, c.ProductCode, method);
                    }
                    catch (BusinessException ex)
                    {
                        // 1 件で止めると、どこまで済んだのか分からなくなる。
                        // 続けて、最後にまとめて知らせる
                        failed.Add($"{c.ProductName} : {ex.Message}");
                    }
                }
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _applied = true;

        if (failed.Count > 0)
            Ui.Warn(this, "反映できなかったものがあります。\n\n" + string.Join("\n", failed));

        LoadData();
    }
}
