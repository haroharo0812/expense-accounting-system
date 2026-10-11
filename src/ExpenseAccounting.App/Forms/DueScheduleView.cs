using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 期日管理・資金繰り。
///
/// これから期日が来る入金と支払を 1 つに並べ、
/// 「いつ、いくら出入りするか」と「残高がどう動くか」を見る。
///
/// 上の集計で行を選ぶと、下にその内訳が出る (ドリルダウン)。
/// 集計と明細で条件を同じにしてあるので、合計は必ず一致する。
/// </summary>
public sealed class DueScheduleView : ViewBase
{
    private readonly TabControl _tabs = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, Padding = new Point(14, 5),
    };

    private readonly DataGridView _summary = Ui.Grid();
    private readonly DataGridView _partner = Ui.Grid();
    private readonly DataGridView _instrument = Ui.Grid();
    private readonly DataGridView _detail = Ui.Grid();

    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _unit = Ui.Combo(90);
    private readonly ComboBox _direction = Ui.Combo(120);
    private readonly ComboBox _partnerPick = Ui.Combo(200);
    private readonly NumericUpDown _opening = Ui.Money(150);

    private readonly Label _totals = new()
    {
        Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true,
    };
    private readonly Label _alert = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.Danger, AutoSize = true,
    };
    private readonly Label _detailHead = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
    };

    private List<DueSummaryRow> _summaryRows = new();
    private List<DuePartnerRow> _partnerRows = new();
    private List<DueInstrumentRow> _instrumentRows = new();
    private List<Partner> _partners = new();

    /// <summary>選んだ行による絞り込み。null なら期間全体。</summary>
    private DueFilter? _drill;

    /// <summary>合計と内訳の見出しの段。狭い窓では見出しを 3 段目へ下ろす。</summary>
    private Panel? _bar;
    private Button? _clear;

    public DueScheduleView(Session session) : base(session)
    {
        var header = Ui.PageHeader("期日管理・資金繰り",
            "これから期日が来る入金と支払を並べ、資金の出入りを見ます。集計の行を選ぶと、その内訳が下に出ます。");

        var filter = FilterPanel();

        /*--- 集計 (3 つのタブ) ---*/
        _summary.Columns.AddRange(
            Ui.Col("Bucket", "期", 120),
            Ui.Col("InCount", "入金件数", 80, rightAlign: true),
            Ui.MoneyCol("InAmount", "入金", 130),
            Ui.Col("OutCount", "支払件数", 80, rightAlign: true),
            Ui.MoneyCol("OutAmount", "支払", 130),
            Ui.MoneyCol("NetAmount", "差引", 130),
            Ui.MoneyCol("Balance", "残高の見込み", 140));
        _summary.SelectionChanged += (_, _) => DrillBySummary();

        _partner.Columns.AddRange(
            Ui.Col("Partner", "取引先", 220),
            Ui.Col("NextDue", "直近の期日", 110),
            Ui.Col("Count", "件数", 70, rightAlign: true),
            Ui.MoneyCol("InAmount", "入金", 130),
            Ui.MoneyCol("OutAmount", "支払", 130),
            Ui.MoneyCol("NetAmount", "差引", 130));
        _partner.SelectionChanged += (_, _) => DrillByPartner();

        _instrument.Columns.AddRange(
            Ui.Col("Direction", "区分", 80),
            Ui.Col("Instrument", "決済手段", 150),
            Ui.Col("Count", "件数", 70, rightAlign: true),
            Ui.MoneyCol("Amount", "金額", 140));
        _instrument.SelectionChanged += (_, _) => DrillByInstrument();

        AddTab("月別・週別", _summary);
        AddTab("取引先別", _partner);
        AddTab("決済手段別", _instrument);

        /*--- 明細 ---*/
        _detail.Columns.AddRange(
            Ui.Col("DueDate", "期日", 100),
            Ui.Col("Direction", "区分", 60),
            Ui.Col("SourceType", "種類", 70),
            Ui.Col("SourceNo", "伝票番号", 150),
            Ui.Col("Partner", "取引先", 190),
            Ui.Col("Instrument", "決済手段", 110),
            Ui.MoneyCol("Amount", "金額", 130),
            Ui.Col("Description", "内容", 260));

        var detailCard = Ui.Card("内訳");
        detailCard.Dock = DockStyle.Bottom;
        detailCard.Height = 250;

        /* C# 版の不具合を修正: 「内訳」が 250 で固定のため、メイン画面を最小 (中の高さ 約 610) にすると
           集計のタブがほとんど見えなかった。高さに合わせて 150〜250 の間で縮める (広い窓では今までどおり)。 */
        Resize += (_, _) => detailCard.Height = Math.Clamp((Height - 300) / 2, 150, 250);
        detailCard.Controls.Add(_detail);
        _detail.Dock = DockStyle.Fill;

        var tabCard = Ui.Card();
        tabCard.Dock = DockStyle.Fill;
        tabCard.Controls.Add(_tabs);

        var bar = SummaryBar();

        /* Dock=Fill を最初に足す */
        Controls.Add(tabCard);
        Controls.Add(detailCard);
        Controls.Add(OutputBar(_summary, ReportCatalog.DueSchedule,
            () => "期日管理・資金繰り",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_unit.Text}　{_direction.Text}"));
        Controls.Add(bar);
        Controls.Add(filter);
        Controls.Add(header);
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private void AddTab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(8) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
    }

    private Panel FilterPanel()
    {
        var p = new Panel
        {
            Dock = DockStyle.Top, Height = 58, BackColor = Color.White,
            Padding = new Padding(12, 8, 12, 8),
        };
        p.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        _from.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _to.Value = _from.Value.AddMonths(6);
        _unit.Items.AddRange(new object[] { "月別", "週別" });
        _unit.SelectedIndex = 0;
        _direction.Items.AddRange(new object[] { "入金と支払", "入金のみ", "支払のみ" });
        _direction.SelectedIndex = 0;
        _opening.Maximum = 999_999_999_999m;
        _opening.Minimum = -999_999_999_999m;

        var show = Ui.PrimaryButton("表示", 80);
        show.Click += (_, _) => { _drill = null; ReloadData(); };

        /* C# 版の不具合を修正: 1 段に並べると幅が 1240 ほど要り、メイン画面を最小 (中の幅 約 890) にすると
           「表示」ボタンがはみ出していた。座標は今までと同じまま、入らない組だけ次の段へ折り返す。 */
        new WrapRows(p, 58)
            .Add(342, (Ui.Caption("期間"), 0, 4), (_from, 40, 0), (Ui.Value("〜"), 178, 4), (_to, 200, 0))
            .Add(138, (Ui.Caption("単位"), 0, 4), (_unit, 38, 0))
            .Add(168, (Ui.Caption("区分"), 0, 4), (_direction, 38, 0))
            .Add(260, (Ui.Caption("取引先"), 0, 4), (_partnerPick, 50, 0))
            .Add(238, (Ui.Caption("期首の残高"), 0, 4), (_opening, 78, 0))
            .Add(80, (show, 0, -1))
            .Arrange();

        return p;
    }

    private Panel SummaryBar()
    {
        var p = new Panel
        {
            Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface,
            Padding = new Padding(12, 6, 12, 6),
        };

        _totals.Location = new Point(14, 6);
        _alert.Location = new Point(14, 25);
        p.Controls.Add(_totals);
        p.Controls.Add(_alert);

        var clear = Ui.NormalButton("絞り込みを解除", 130);
        clear.Location = new Point(p.Width - 150, 7);
        clear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        clear.Click += (_, _) => { _drill = null; LoadDetail(); };
        p.Controls.Add(clear);

        p.Controls.Add(_detailHead);

        _bar = p;
        _clear = clear;
        p.Resize += (_, _) => PlaceDetailHead();
        return p;
    }


    /// <summary>
    /// 内訳の見出しを置く。広い窓では今までどおり右から 420 の位置、
    /// 合計の文や解除ボタンに重なるときは 3 段目 (左端) へ下ろす。
    /// C# 版の不具合を修正: 狭い窓では見出しが合計の文に重なっていた。
    /// </summary>
    private void PlaceDetailHead()
    {
        if (_bar is null || _clear is null) return;

        var width = _detailHead.PreferredWidth;
        var x = _bar.Width - 420;
        var fits = x >= _totals.Left + _totals.PreferredWidth + 20 && x + width <= _clear.Left - 10;

        _detailHead.Location = fits ? new Point(x, 12) : new Point(14, 44);
        var height = fits ? 46 : 66;
        if (_bar.Height != height) _bar.Height = height;
    }

    /// <summary>Excel 出力・印刷・レイアウトのボタンを置く 1 段。</summary>
    private Panel OutputBar(DataGridView grid, string reportKey, Func<string> title, Func<string?> note)
    {
        var p = new Panel
        {
            Dock = DockStyle.Bottom, Height = 46, BackColor = Ui.Surface,
            Padding = new Padding(0, 8, 0, 0),
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface,
        };
        flow.Controls.AddRange(ReportOutput.Buttons(this, Session, grid, reportKey, title, note));

        p.Controls.Add(flow);
        return p;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    /// <summary>画面の条件から、集計に渡す絞り込みを作る。</summary>
    private DueFilter CurrentFilter() => new()
    {
        From = _from.Value.Date,
        To = _to.Value.Date,
        Direction = _direction.SelectedIndex switch
        {
            1 => Codes.DueIn,
            2 => Codes.DueOut,
            _ => null,
        },
        PartnerCode = _partnerPick.SelectedIndex > 0
            ? _partners[_partnerPick.SelectedIndex - 1].PartnerCode : null,
        Unit = _unit.SelectedIndex == 1 ? "WEEK" : "MONTH",
        OpeningBalance = _opening.Value,
    };

    public override void ReloadData()
    {
        Run(() =>
        {
            if (_partners.Count == 0)
            {
                _partners = Session.Master.ListPartners();
                _partnerPick.Items.Clear();
                _partnerPick.Items.Add("すべて");
                foreach (var p in _partners) _partnerPick.Items.Add($"{p.PartnerCode} {p.PartnerName}");
                _partnerPick.SelectedIndex = 0;
            }

            var f = CurrentFilter();
            _summaryRows = Session.DueSchedule.Summary(f);
            _partnerRows = Session.DueSchedule.ByPartner(f);
            _instrumentRows = Session.DueSchedule.ByInstrument(f);
        });

        /*--- 月別・週別 ---*/
        _summary.Rows.Clear();
        foreach (var s in _summaryRows)
        {
            _summary.Rows.Add(s.BucketName, s.InCount, s.InAmount, s.OutCount, s.OutAmount,
                              s.NetAmount, s.Balance);
        }

        /*--- 取引先別 ---*/
        _partner.Rows.Clear();
        foreach (var p in _partnerRows)
        {
            _partner.Rows.Add(p.PartnerName, p.NextDueDate.ToString("yyyy-MM-dd"), p.Count,
                              p.InAmount, p.OutAmount, p.NetAmount);
        }

        /*--- 決済手段別 ---*/
        _instrument.Rows.Clear();
        foreach (var i in _instrumentRows)
        {
            _instrument.Rows.Add(i.DirectionName, i.InstrumentName, i.Count, i.Amount);
        }

        var inTotal = _summaryRows.Sum(s => s.InAmount);
        var outTotal = _summaryRows.Sum(s => s.OutAmount);
        _totals.Text = $"入金の予定 {inTotal:N0} 円 / 支払の予定 {outTotal:N0} 円 / " +
                       $"差引 {inTotal - outTotal:N0} 円 / " +
                       $"期末の見込み残高 {_opening.Value + inTotal - outTotal:N0} 円";
        PlaceDetailHead();

        ShowAlerts();
        LoadDetail();
    }

    /// <summary>期日が近いもの・過ぎたものを、上に一言で出す。</summary>
    private void ShowAlerts()
    {
        List<DueScheduleRow> alerts = new();
        Run(() => alerts = Session.DueSchedule.Alerts(DateTime.Today, Session.Notes.AlertDays()));

        var overdue = alerts.Where(a => a.IsOverdue).ToList();
        var soon = alerts.Where(a => !a.IsOverdue).ToList();

        if (overdue.Count == 0 && soon.Count == 0)
        {
            _alert.Text = "";
            return;
        }

        var parts = new List<string>();
        if (overdue.Count > 0)
            parts.Add($"期日を過ぎています : {overdue.Count} 件 ({overdue.Sum(a => a.Amount):N0} 円)");
        if (soon.Count > 0)
            parts.Add($"まもなく期日 : {soon.Count} 件 ({soon.Sum(a => a.Amount):N0} 円)");

        _alert.Text = string.Join("　　", parts);
        _alert.ForeColor = overdue.Count > 0 ? Ui.Danger : Ui.TextSub;
    }

    /*================================================================
     * ドリルダウン
     *==============================================================*/

    private void DrillBySummary()
    {
        if (_tabs.SelectedIndex != 0) return;
        if (_summary.CurrentRow is not { Index: >= 0 and var i } || i >= _summaryRows.Count) return;

        var s = _summaryRows[i];
        var f = CurrentFilter();
        f.From = s.Bucket;
        f.To = s.Unit == "WEEK" ? s.Bucket.AddDays(6) : s.Bucket.AddMonths(1).AddDays(-1);

        _drill = f;
        LoadDetail($"{s.BucketName} の内訳");
    }

    private void DrillByPartner()
    {
        if (_tabs.SelectedIndex != 1) return;
        if (_partner.CurrentRow is not { Index: >= 0 and var i } || i >= _partnerRows.Count) return;

        var p = _partnerRows[i];
        var f = CurrentFilter();
        f.PartnerCode = p.PartnerCode;

        _drill = f;
        LoadDetail($"{p.PartnerName} の内訳");
    }

    private void DrillByInstrument()
    {
        if (_tabs.SelectedIndex != 2) return;
        if (_instrument.CurrentRow is not { Index: >= 0 and var i } || i >= _instrumentRows.Count) return;

        var r = _instrumentRows[i];
        var f = CurrentFilter();
        f.Direction = r.Direction;
        f.InstrumentType = r.InstrumentType;

        _drill = f;
        LoadDetail($"{r.DirectionName} / {r.InstrumentName} の内訳");
    }

    private void LoadDetail(string? head = null)
    {
        var rows = new List<DueScheduleRow>();
        Run(() => rows = Session.DueSchedule.List(_drill ?? CurrentFilter()));

        _detail.Rows.Clear();
        foreach (var r in rows)
        {
            var i = Ui.AddRow(_detail,
                r.DueDate.ToString("yyyy-MM-dd"), r.DirectionName, r.SourceTypeName,
                r.SourceNo, r.PartnerName, r.InstrumentName,
                r.Amount, r.Description);

            if (r.IsOverdue) _detail.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        _detailHead.Text = _drill is null
            ? $"この期間の明細 {rows.Count} 件"
            : $"{head ?? "選んだ行"} — {rows.Count} 件 / 合計 {rows.Sum(r => r.Amount):N0} 円";
        PlaceDetailHead();
    }
}
