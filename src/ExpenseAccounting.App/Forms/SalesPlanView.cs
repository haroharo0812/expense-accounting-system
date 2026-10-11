using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 販売計画。
///
/// 店舗 × 商品 × 月で「いくつ売るつもりか」を立て、
/// そこから<b>いくつ作ればよいか</b>を出して生産計画へ渡す。
///
/// 計画数をそのまま作ると作りすぎになる。
/// いま持っている在庫 (本部と店舗の合計) を引き、
/// 安全在庫を足したものが正味の所要量になる。
/// その内訳を画面に出さないと、なぜその数なのかが誰にも分からない。
/// </summary>
public sealed class SalesPlanView : ViewBase
{
    private readonly DataGridView _plans = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private readonly DataGridView _net = Ui.Grid();

    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _netNote = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly Panel _planCard;
    private readonly Panel _netCard;

    private List<SalesPlan> _planList = new();
    private SalesPlan? _current;

    public SalesPlanView(Session session) : base(session)
    {
        var header = Ui.PageHeader("販売計画",
            "店舗 × 商品 × 月の販売計画を立てます。"
            + "[生産計画へ展開] を押すと、在庫を差し引いた正味の所要量で生産計画を作ります。");

        /*--- 操作 ---*/
        var add = Ui.PrimaryButton("新規作成", 110);
        add.Click += (_, _) => Edit(null);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit(_current?.PlanId);

        var fix = Ui.NormalButton("確定", 90);
        fix.Click += (_, _) => Fix();

        var release = Ui.PrimaryButton("生産計画へ展開", 150);
        release.Click += (_, _) => Release();

        var delete = Ui.DangerButton("削除", 90);
        delete.Click += (_, _) => Delete();

        var reload = Ui.NormalButton("最新にする", 110);
        reload.Click += (_, _) => ReloadData();

        // 集計はボタン列の続きに並べ、幅が足りなければ次の行へ折り返す (右端に固定すると狭い窓で重なる)
        var bar = G5bLayout.WrapBar(DockStyle.Top, Color.White, new Padding(0, 8, 0, 4));
        _summary.Margin = new Padding(12, 12, 4, 0);
        bar.Controls.AddRange(new Control[] { add, edit, fix, release, delete, reload, _summary });

        /*--- 計画の一覧 ---*/
        _plans.Columns.AddRange(
            Ui.Col("No", "計画番号", 130),
            Ui.Col("Title", "名称", 240),
            Ui.Col("From", "開始", 100),
            Ui.Col("To", "終了", 100),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Lines", "明細", 70, rightAlign: true, format: "#,##0"),
            Ui.Col("Qty", "計画数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.MoneyCol("Amount", "計画金額", 130),
            Ui.Col("Mps", "展開先の生産計画", 160),
            Ui.Col("Created", "作成者", 110));
        _plans.SelectionChanged += (_, _) => ShowSelected();

        _planCard = Ui.Card("販売計画");
        _planCard.Dock = DockStyle.Top;
        _planCard.Height = 240;
        _planCard.Controls.Add(_plans);

        /*--- 明細 ---*/
        _lines.Columns.AddRange(
            Ui.Col("No", "行", 50, rightAlign: true),
            Ui.Col("Store", "店舗", 160),
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 240),
            Ui.Col("Month", "対象月", 90),
            Ui.Col("Qty", "計画数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Price", "計画売価", 110, rightAlign: true, format: "#,##0"),
            Ui.MoneyCol("Amount", "計画金額", 130),
            Ui.Col("Released", "展開数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Remarks", "備考", 220));

        var lineCard = Ui.Card("明細 (店舗 × 商品 × 月)");
        lineCard.Dock = DockStyle.Fill;
        lineCard.Controls.Add(_lines);

        /*--- 正味所要量 ---*/
        _net.Columns.AddRange(
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 220),
            Ui.Col("Month", "対象月", 90),
            Ui.Col("Plan", "計画数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Warehouse", "本部在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Store", "店舗在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Safety", "安全在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Lot", "ロット単位", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Net", "作る数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Reason", "計算の内訳", 320));

        _netCard = Ui.Card("正味所要量 (この数で生産計画を作ります)");
        _netCard.Dock = DockStyle.Bottom;
        _netCard.Height = 240;
        _netNote.Dock = DockStyle.Bottom;
        _netCard.Controls.Add(_net);
        _netCard.Controls.Add(_netNote);

        Controls.Add(lineCard);
        Controls.Add(_netCard);
        Controls.Add(_planCard);
        Controls.Add(bar);
        Controls.Add(header);
    }


    /// <summary>窓が狭い・低いときだけ、カードの幅・高さを配分し直す (広いときは今までと同じ)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_planCard is not null) G5bLayout.FitHeights(this, 140, new Control[] { _planCard, _netCard }, new[] { 240, 240 });
        base.OnLayout(e);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() => _planList = Session.Spa.ListPlans());

        _plans.Rows.Clear();
        foreach (var p in _planList)
        {
            var lines = Session.Spa.ListPlanLines(p.PlanId);
            p.Lines = lines;

            Ui.AddRow(_plans,
                p.PlanNo, p.Title, p.PlanFrom.ToString("yyyy/MM/dd"), p.PlanTo.ToString("yyyy/MM/dd"),
                p.StatusName, lines.Count, p.TotalQty, p.TotalAmount,
                p.ProductionPlanNo ?? "", p.CreatedByName ?? "");
        }

        _summary.Text = $"計画 {_planList.Count} 本 ／ 確定 {_planList.Count(p => p.Status == Codes.PlanFixed)} 本"
            + $" ／ 展開済 {_planList.Count(p => p.IsReleased)} 本";

        if (_planList.Count > 0) _plans.Rows[0].Selected = true;
        ShowSelected();
    }

    private void ShowSelected()
    {
        var index = _plans.CurrentRow?.Index ?? -1;
        _current = index >= 0 && index < _planList.Count ? _planList[index] : null;

        _lines.Rows.Clear();
        _net.Rows.Clear();
        _netNote.Text = "";

        if (_current is null) return;

        foreach (var l in _current.Lines)
        {
            Ui.AddRow(_lines,
                l.LineNo, l.StoreLabel, l.ProductCode, l.ProductName ?? "", l.TargetMonth,
                l.PlanQty, l.PlanPrice, l.PlanAmount, l.ReleasedQty, l.Remarks ?? "");
        }

        ShowNet();
    }

    private void ShowNet()
    {
        if (_current is null) return;

        List<SalesPlanNetLine> net = new();
        Run(() => net = Session.Spa.CalculateNet(_current.PlanId));

        foreach (var n in net)
        {
            var index = Ui.AddRow(_net,
                n.ProductCode, n.ProductName ?? "", n.TargetMonth,
                n.PlanQty, n.WarehouseQty, n.StoreQty, n.SafetyStock, n.LotSize, n.NetQty, n.Reason);

            // 作らなくてよい行は薄く出す。押し間違いで作ってしまうのを防ぐ
            if (n.IsCovered) _net.Rows[index].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var make = net.Count(n => !n.IsCovered);
        _netNote.Text = Session.Spa.UseSafetyStock
            ? $"作る行 {make} / 全 {net.Count} 行。安全在庫を上乗せしています (設定 SPA_PLAN_USE_SAFETY)。"
            : $"作る行 {make} / 全 {net.Count} 行。安全在庫は上乗せしていません。";
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Edit(int? planId)
    {
        using var form = new SalesPlanEditForm(Session, planId);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Fix()
    {
        if (_current is null) { Ui.Warn(this, "計画を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{_current.PlanNo} を確定しますか。確定すると明細は変更できません。")) return;

        if (TryRun(() => Session.Spa.FixPlan(Session.CurrentUser, _current.PlanId))) ReloadData();
    }

    private void Release()
    {
        if (_current is null) { Ui.Warn(this, "計画を選んでください。"); return; }

        using var form = new SalesPlanReleaseForm(Session, _current);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Delete()
    {
        if (_current is null) { Ui.Warn(this, "計画を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{_current.PlanNo} を削除しますか。")) return;

        if (TryRun(() => Session.Spa.DeletePlan(Session.CurrentUser, _current.PlanId))) ReloadData();
    }
}
