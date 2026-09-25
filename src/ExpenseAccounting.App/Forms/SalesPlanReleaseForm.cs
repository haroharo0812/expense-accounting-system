using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 販売計画を生産計画へ展開する。
///
/// 押す前に、作る数と<b>その数になった理由</b>を見せる。
/// 「計画 300 − 在庫 80 + 安全在庫 20」のように並べておかないと、
/// 出てきた数が正しいかどうかを誰も確かめられない。
/// </summary>
public sealed class SalesPlanReleaseForm : Form
{
    private readonly Session _session;
    private readonly SalesPlan _plan;

    private readonly ComboBox _dept = Ui.Combo(260);
    private readonly DataGridView _net = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _note = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
        Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(2, 6, 2, 0),
    };

    private List<Department> _depts = new();
    private List<SalesPlanNetLine> _lines = new();

    public SalesPlanReleaseForm(Session session, SalesPlan plan)
    {
        _session = session;
        _plan = plan;

        Text = "生産計画へ展開";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1080, 600);
        MinimumSize = new Size(900, 520);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("生産計画へ展開",
            "在庫でまかなえる行は飛ばします。作る数はロットの単位へ切り上げます。"));

        LoadMasters();
        Calculate();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        Add(top, Ui.Caption("販売計画"), 16, 14);
        Add(top, Ui.Value($"{_plan.PlanNo} {_plan.Title}"), 100, 14);
        Add(top, Ui.Caption("作る部門"), 16, 40);
        Add(top, _dept, 100, 36);
        Add(top, _summary, 420, 40);

        return top;
    }

    private Control BuildBody()
    {
        _net.Columns.AddRange(
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 230),
            Ui.Col("Month", "対象月", 90),
            Ui.Col("Plan", "計画数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Warehouse", "本部在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Store", "店舗在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Safety", "安全在庫", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Lot", "ロット単位", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Net", "作る数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Reason", "計算の内訳", 300));

        var card = Ui.Card("正味所要量");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_net);
        card.Controls.Add(_note);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var run = Ui.PrimaryButton("生産計画を作る", 150);
        run.Click += (_, _) => Release();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { run, cancel });
        bottom.Controls.Add(flow);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 表示
     *==============================================================*/

    private void LoadMasters()
    {
        _depts = _session.Master.ListDepartments();
        _dept.Items.Clear();
        foreach (var d in _depts) _dept.Items.Add($"{d.DeptCode} {d.DeptName}");
        if (_depts.Count > 0) _dept.SelectedIndex = 0;
    }

    private void Calculate()
    {
        try
        {
            Ui.Busy(this, () => _lines = _session.Spa.CalculateNet(_plan.PlanId));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _net.Rows.Clear();
        foreach (var n in _lines)
        {
            var index = Ui.AddRow(_net,
                n.ProductCode, n.ProductName ?? "", n.TargetMonth,
                n.PlanQty, n.WarehouseQty, n.StoreQty, n.SafetyStock, n.LotSize, n.NetQty, n.Reason);

            if (n.IsCovered) _net.Rows[index].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var make = _lines.Where(n => !n.IsCovered).ToList();
        _summary.Text = $"作る行 {make.Count} 件 / 合計 {make.Sum(n => n.NetQty):N0} 個";

        _note.Text = _plan.Status != Codes.PlanFixed
            ? "この計画はまだ確定していません。確定してから展開してください。"
            : _plan.IsReleased
                ? $"この計画は既に生産計画 {_plan.ProductionPlanNo} へ展開済みです。"
                : "在庫でまかなえる行 (薄い文字) は生産計画に入りません。";
        _note.ForeColor = _plan.Status != Codes.PlanFixed || _plan.IsReleased ? Ui.Warning : Ui.TextSub;
    }

    private void Release()
    {
        if (_dept.SelectedIndex < 0) { Ui.Warn(this, "作る部門を選んでください。"); return; }

        var make = _lines.Count(n => !n.IsCovered);
        if (!Ui.Confirm(this, $"{make} 行 ({_lines.Where(n => !n.IsCovered).Sum(n => n.NetQty):N0} 個) の生産計画を作ります。よろしいですか。"))
            return;

        SalesPlanReleaseResult? result = null;
        try
        {
            Ui.Busy(this, () => result = _session.Spa.ReleaseToProduction(
                _session.CurrentUser, _plan.PlanId, _depts[_dept.SelectedIndex].DeptCode));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this,
            $"生産計画 {result!.ProductionPlanNo} を作りました。\n"
            + $"作る行 {result.CreatedLineCount} 件 / 在庫でまかなえた行 {result.SkippedLineCount} 件\n"
            + $"合計 {result.TotalQty:N0} 個\n\n"
            + "作った生産計画は「生産計画」の画面で確認し、確定してください。");

        DialogResult = DialogResult.OK;
        Close();
    }
}
