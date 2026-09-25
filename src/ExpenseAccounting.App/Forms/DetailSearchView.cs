using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 明細検索。
///
/// 伝票の「明細行」を、種類をまたいで探す。
///   仕訳・経費・請求・発注・入金充当・支払充当・手形
///
/// 条件が多いので、先に件数だけを数えて「何件あるか」を出し、
/// 多すぎるときは絞ってもらってから一覧を出す。
/// いきなり数万件を描くと画面が固まるため。
/// </summary>
public sealed class DetailSearchView : ViewBase
{
    /// <summary>これを超えたら、いったん止めて絞ってもらう。</summary>
    private const int ConfirmOver = 2000;

    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _breakdown = Ui.Grid();

    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _account = Ui.Combo(220);
    private readonly ComboBox _dept = Ui.Combo(170);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly NumericUpDown _minAmount = Ui.Money(130);
    private readonly NumericUpDown _maxAmount = Ui.Money(130);
    private readonly TextBox _keyword = Ui.Text(200);
    private readonly ComboBox _limit = Ui.Combo(90);

    private readonly CheckedListBox _sources = new()
    {
        Font = Ui.FontBase,
        BorderStyle = BorderStyle.FixedSingle,
        CheckOnClick = true,
        Width = 150,
        Height = 130,
    };

    private readonly Label _counts = new()
    {
        Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true,
    };

    private List<Account> _accounts = new();
    private List<Department> _departments = new();
    private List<Partner> _partners = new();
    private List<DetailBreakdownRow> _breakdownRows = new();

    public DetailSearchView(Session session) : base(session)
    {
        var header = Ui.PageHeader("明細検索",
            "仕訳・経費・請求・発注・入金・支払の明細を、種類をまたいで探します。");

        var filter = FilterPanel();

        /*--- 種類ごとの内訳 ---*/
        _breakdown.Columns.AddRange(
            Ui.Col("Type", "種類", 140),
            Ui.Col("Count", "件数", 90, rightAlign: true),
            Ui.MoneyCol("Total", "金額", 150));
        _breakdown.SelectionChanged += (_, _) => NarrowBySource();

        var breakdownCard = Ui.Card("種類ごとの内訳");
        breakdownCard.Dock = DockStyle.Right;
        breakdownCard.Width = 420;
        breakdownCard.Controls.Add(_breakdown);
        _breakdown.Dock = DockStyle.Fill;

        /*--- 明細 ---*/
        _grid.Columns.AddRange(
            Ui.Col("SlipDate", "日付", 95),
            Ui.Col("SourceType", "種類", 85),
            Ui.Col("SlipNo", "伝票番号", 150),
            Ui.Col("Account", "科目", 140),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 160),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.MoneyCol("TaxAmount", "消費税", 100),
            Ui.Col("Description", "摘要", 300));

        var gridCard = Ui.Card();
        gridCard.Dock = DockStyle.Fill;
        gridCard.Controls.Add(_grid);
        _grid.Dock = DockStyle.Fill;

        var bar = new Panel
        {
            Dock = DockStyle.Top, Height = 34, BackColor = Ui.Surface,
            Padding = new Padding(12, 6, 12, 6),
        };
        _counts.Location = new Point(14, 8);
        bar.Controls.Add(_counts);

        Controls.Add(gridCard);
        Controls.Add(breakdownCard);
        Controls.Add(OutputBar(_grid, ReportCatalog.DetailSearch,
            () => "明細検索",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_account.Text}　{_dept.Text}　{_partner.Text}"));
        Controls.Add(bar);
        Controls.Add(filter);
        Controls.Add(header);
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private Panel FilterPanel()
    {
        var p = new Panel
        {
            Dock = DockStyle.Top, Height = 150, BackColor = Color.White,
            Padding = new Padding(12, 8, 12, 8),
        };
        p.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        int x = 14, y = 12;

        Add(p, Ui.Caption("日付"), x, y + 4);
        _from.Value = DateTime.Today.AddMonths(-3);
        Add(p, _from, x + 40, y);
        Add(p, Ui.Value("〜"), x + 182, y + 4);
        _to.Value = DateTime.Today;
        Add(p, _to, x + 204, y);

        Add(p, Ui.Caption("勘定科目"), x + 356, y + 4);
        Add(p, _account, x + 424, y);

        Add(p, Ui.Caption("部門"), x + 660, y + 4);
        Add(p, _dept, x + 700, y);

        y += 36;
        Add(p, Ui.Caption("取引先"), x, y + 4);
        Add(p, _partner, x + 56, y);

        Add(p, Ui.Caption("金額"), x + 270, y + 4);
        _minAmount.Maximum = 999_999_999_999m;
        Add(p, _minAmount, x + 310, y);
        Add(p, Ui.Value("〜"), x + 448, y + 4);
        _maxAmount.Maximum = 999_999_999_999m;
        Add(p, _maxAmount, x + 470, y);

        Add(p, Ui.Caption("最大件数"), x + 612, y + 4);
        _limit.Items.AddRange(new object[] { "500", "1000", "2000", "5000" });
        _limit.SelectedIndex = 0;
        Add(p, _limit, x + 680, y);

        y += 36;
        Add(p, Ui.Caption("摘要・伝票番号"), x, y + 4);
        _keyword.PlaceholderText = "含まれる文字";
        Add(p, _keyword, x + 110, y);

        var search = Ui.PrimaryButton("検索", 90);
        search.Location = new Point(x + 330, y - 1);
        search.Click += (_, _) => ReloadData();
        p.Controls.Add(search);

        var clear = Ui.NormalButton("条件をクリア", 110);
        clear.Location = new Point(x + 430, y - 1);
        clear.Click += (_, _) => ClearFilter();
        p.Controls.Add(clear);

        /*--- 探す種類 ---*/
        Add(p, Ui.Caption("探す明細"), x + 830, 12);
        foreach (var (_, label) in Codes.DetailSources) _sources.Items.Add(label, true);
        Add(p, _sources, x + 900, 10);

        return p;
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

    private void ClearFilter()
    {
        _from.Value = DateTime.Today.AddMonths(-3);
        _to.Value = DateTime.Today;
        _account.SelectedIndex = 0;
        _dept.SelectedIndex = 0;
        _partner.SelectedIndex = 0;
        _minAmount.Value = 0;
        _maxAmount.Value = 0;
        _keyword.Text = "";
        for (var i = 0; i < _sources.Items.Count; i++) _sources.SetItemChecked(i, true);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private DetailFilter CurrentFilter()
    {
        var picked = new List<string>();
        for (var i = 0; i < _sources.Items.Count; i++)
        {
            if (_sources.GetItemChecked(i)) picked.Add(Codes.DetailSources[i].Value);
        }

        return new DetailFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Sources = picked,
            AccountCode = _account.SelectedIndex > 0
                ? _accounts[_account.SelectedIndex - 1].AccountCode : null,
            DeptCode = _dept.SelectedIndex > 0
                ? _departments[_dept.SelectedIndex - 1].DeptCode : null,
            PartnerCode = _partner.SelectedIndex > 0
                ? _partners[_partner.SelectedIndex - 1].PartnerCode : null,
            MinAmount = _minAmount.Value > 0 ? _minAmount.Value : null,
            MaxAmount = _maxAmount.Value > 0 ? _maxAmount.Value : null,
            Keyword = string.IsNullOrWhiteSpace(_keyword.Text) ? null : _keyword.Text.Trim(),
            Limit = int.TryParse(_limit.Text, out var n) ? n : 500,
        };
    }

    public override void ReloadData()
    {
        LoadLookups();

        var filter = CurrentFilter();
        var total = (Count: 0, TotalAmount: 0m);

        Run(() =>
        {
            total = Session.DetailSearch.Count(filter);
            _breakdownRows = Session.DetailSearch.Breakdown(filter);
        });

        _breakdown.Rows.Clear();
        foreach (var b in _breakdownRows)
        {
            _breakdown.Rows.Add(b.SourceTypeName, b.Count, b.TotalAmount);
        }

        _counts.Text = $"見つかった件数 {total.Count:N0} 件 / 金額の合計 {total.TotalAmount:N0} 円";

        /*--- 多すぎるときは、出す前に確かめる ---*/
        if (total.Count > ConfirmOver)
        {
            _grid.Rows.Clear();
            if (!Ui.Confirm(this,
                $"この条件では {total.Count:N0} 件あります。\n\n" +
                $"上限 {filter.Limit:N0} 件まで表示します。続けますか。\n" +
                "期間・科目・取引先などで絞ると探しやすくなります。",
                "件数が多すぎます"))
            {
                _counts.Text += "   (一覧は表示していません)";
                return;
            }
        }

        var result = new DetailResult();
        Run(() => result = Session.DetailSearch.Search(filter));
        ShowRows(result);
    }

    private void ShowRows(DetailResult result)
    {
        _grid.Rows.Clear();
        foreach (var r in result.Rows)
        {
            Ui.AddRow(_grid,
                r.SlipDate.ToString("yyyy-MM-dd"), r.SourceTypeName, r.SlipNo,
                r.AccountName, r.DeptName, r.PartnerName,
                r.Amount, r.TaxAmount, r.Description);
        }

        if (result.HasMore)
            _counts.Text += $"   (上限 {result.Limit:N0} 件まで表示しています)";
    }

    private void LoadLookups()
    {
        if (_accounts.Count > 0) return;

        Run(() =>
        {
            _accounts = Session.Master.ListAccounts();
            _departments = Session.Master.ListDepartments();
            _partners = Session.Master.ListPartners();
        });

        _account.Items.Clear();
        _account.Items.Add("すべて");
        foreach (var a in _accounts) _account.Items.Add($"{a.AccountCode} {a.AccountName}");
        _account.SelectedIndex = 0;

        _dept.Items.Clear();
        _dept.Items.Add("すべて");
        foreach (var d in _departments) _dept.Items.Add($"{d.DeptCode} {d.DeptName}");
        _dept.SelectedIndex = 0;

        _partner.Items.Clear();
        _partner.Items.Add("すべて");
        foreach (var p in _partners) _partner.Items.Add($"{p.PartnerCode} {p.PartnerName}");
        _partner.SelectedIndex = 0;
    }

    /// <summary>内訳の行を選ぶと、その種類だけに絞り込む。</summary>
    private void NarrowBySource()
    {
        if (_breakdown.CurrentRow is not { Index: >= 0 and var i } || i >= _breakdownRows.Count) return;

        var type = _breakdownRows[i].SourceType;

        for (var n = 0; n < _sources.Items.Count; n++)
        {
            _sources.SetItemChecked(n, Codes.DetailSources[n].Value == type);
        }

        var filter = CurrentFilter();
        var result = new DetailResult();
        Run(() => result = Session.DetailSearch.Search(filter));
        ShowRows(result);

        _counts.Text = $"{_breakdownRows[i].SourceTypeName} : " +
                       $"{_breakdownRows[i].Count:N0} 件 / {_breakdownRows[i].TotalAmount:N0} 円";
    }
}
