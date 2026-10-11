using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 導入残高登録。
///
/// 前のシステムから移ってくるとき、使い始める日の朝の残高を入れる。
/// 科目 × 部門の残高だけでは足りないので、その下に補助明細を置く。
///
///   売掛金 1,000 万円 ── 誰にいくら請求中なのか
///   在庫   500 万円   ── 何がいくつあるのか
///   手形   300 万円   ── いつ期日が来るのか
///   工事              ── 受注・実行予算・累計原価・出来高の 4 つ
///   製造ロット        ── 材料費・労務費・経費の内訳
///
/// 入れ終わったら [検算] で、科目残高と補助明細の合計が一致しているかを見る。
/// 合わないまま確定すると、移行後に原因を探すことになる。
/// 確定すると期首残高 (試算表が読む表) と在庫に反映される。
/// </summary>
public sealed class OpeningView : ViewBase
{
    private readonly DataGridView _batches = Ui.Grid();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };
    private readonly DataGridView _check = Ui.Grid();

    private readonly DataGridView _accounts = Ui.Grid();
    private readonly DataGridView _ar = Ui.Grid();
    private readonly DataGridView _ap = Ui.Grid();
    private readonly DataGridView _stocks = Ui.Grid();
    private readonly DataGridView _notes = Ui.Grid();
    private readonly DataGridView _projects = Ui.Grid();
    private readonly DataGridView _lots = Ui.Grid();

    private readonly Label _state = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _balance = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _checkNote = new()
    {
        Font = Ui.FontSub, AutoSize = false, Dock = DockStyle.Top, Height = 32,
        Padding = new Padding(2, 6, 2, 0),
    };

    private List<OpeningBatch> _batchList = new();
    private OpeningBatch? _current;
    private OpeningDetail _detail = new();

    private List<Account> _accountMaster = new();
    private List<Department> _deptMaster = new();
    private List<Partner> _partnerMaster = new();
    private List<Product> _productMaster = new();
    private List<Store> _storeMaster = new();

    public OpeningView(Session session) : base(session)
    {
        var header = Ui.PageHeader("導入残高登録",
            "使い始める前の残高を入れます。科目 × 部門の残高と、売掛・買掛・在庫・手形・工事・仕掛の補助明細を"
            + "突き合わせてから確定してください。");

        /*--- 操作 ---*/
        var add = Ui.PrimaryButton("新規作成", 110);
        add.Click += (_, _) => Create();

        var save = Ui.PrimaryButton("この表を保存", 130);
        save.Click += (_, _) => SaveActiveTab();

        var check = Ui.NormalButton("検算", 90);
        check.Click += (_, _) => RunCheck();

        var fix = Ui.NormalButton("確定", 90);
        fix.Click += (_, _) => Fix();

        var unfix = Ui.NormalButton("確定を取消", 110);
        unfix.Click += (_, _) => Unfix();

        var delete = Ui.DangerButton("削除", 90);
        delete.Click += (_, _) => Delete();

        var reload = Ui.NormalButton("最新にする", 110);
        reload.Click += (_, _) => ReloadData();

        var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[] { add, save, check, fix, unfix, delete, reload });
        bar.Controls.Add(flow);

        var right = new Panel { Dock = DockStyle.Right, Width = 420, BackColor = Color.White };
        _state.Location = new Point(0, 4);
        _balance.Location = new Point(0, 24);
        right.Controls.Add(_state);
        right.Controls.Add(_balance);
        bar.Controls.Add(right);

        /* C# 版の不具合を修正: 状態の 2 行をボタンの段の右 (幅 420) に置いているため、
           メイン画面を最小 (中の幅 約 890) にするとボタンと重なっていた。
           広い窓では今までどおり右、入らないときはボタンの下の段へ下ろす。 */
        bar.Resize += (_, _) =>
        {
            var wide = bar.ClientSize.Width >= flow.PreferredSize.Width + right.Width;
            right.Dock = wide ? DockStyle.Right : DockStyle.Bottom;
            right.Height = 44;
            _state.Location = wide ? new Point(0, 4) : new Point(14, 2);
            _balance.Location = wide ? new Point(0, 24) : new Point(14, 22);
            bar.Height = wide ? 48 : 92;
        };

        /*--- 登録の一覧 ---*/
        _batches.Columns.AddRange(
            Ui.Col("No", "登録番号", 130),
            Ui.Col("Title", "名称", 230),
            Ui.Col("Year", "年度", 70, rightAlign: true),
            Ui.Col("Date", "基準日", 100),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Fixed", "確定日時", 140),
            Ui.Col("User", "作成者", 110));
        _batches.SelectionChanged += (_, _) => ShowSelected();

        var batchCard = Ui.Card("導入残高");
        batchCard.Dock = DockStyle.Top;
        batchCard.Height = 190;
        batchCard.Controls.Add(_batches);

        /*--- タブ ---*/
        BuildAccountsTab();
        BuildPartnerTab(_ar, "売掛金", "請求番号", "請求日");
        BuildPartnerTab(_ap, "買掛金", "仕入番号", "仕入日");
        BuildStockTab();
        BuildNoteTab();
        BuildProjectTab();
        BuildLotTab();

        var tabCard = Ui.Card("明細");
        tabCard.Dock = DockStyle.Fill;
        tabCard.Controls.Add(_tabs);

        /*--- 検算 ---*/
        _check.Columns.AddRange(
            Ui.Col("Section", "区分", 140),
            Ui.Col("Account", "科目", 200),
            Ui.MoneyCol("AccountAmount", "科目残高", 150),
            Ui.MoneyCol("DetailAmount", "補助明細の合計", 160),
            Ui.Col("Count", "明細数", 80, rightAlign: true, format: "#,##0"),
            Ui.MoneyCol("Diff", "差", 150),
            Ui.Col("Judge", "判定", 100));

        var checkCard = Ui.Card("検算 (科目残高と補助明細の突き合わせ)");
        checkCard.Dock = DockStyle.Bottom;
        checkCard.Height = 230;

        /* C# 版の不具合を修正: 一覧 190 と検算 230 で固定のため、メイン画面を最小 (中の高さ 約 610) にすると
           明細のタブがほとんど見えなかった。高さに合わせて一覧 130〜190、検算 150〜230 の間で縮める。 */
        Resize += (_, _) =>
        {
            var extra = Math.Clamp((Height - 610) * 60 / 250, 0, 60);
            batchCard.Height = 130 + extra;
            checkCard.Height = 150 + extra * 4 / 3;
        };
        checkCard.Controls.Add(_check);
        checkCard.Controls.Add(_checkNote);

        Controls.Add(tabCard);
        Controls.Add(checkCard);
        Controls.Add(batchCard);
        Controls.Add(bar);
        Controls.Add(header);
    }

    /*================================================================
     * タブの組み立て
     *==============================================================*/

    private TabPage AddTab(string title, DataGridView grid)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(6) };
        grid.Dock = DockStyle.Fill;
        grid.AllowUserToAddRows = true;
        grid.AllowUserToDeleteRows = true;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;

        /* 選択肢に無い値がセルに入ると、DataGridView は既定でエラーのダイアログを出す。
           マスタから消された科目や取引先が残っている導入残高を開いただけで
           ダイアログが積み上がって操作できなくなるため、黙って受け取る。
           値そのものは SetComboValue が選択肢へ足しているので消えない。 */
        grid.DataError += (_, e) => e.ThrowException = false;

        page.Controls.Add(grid);
        _tabs.TabPages.Add(page);
        return page;
    }

    /// <summary>
    /// 選択肢の列に値を入れる。選択肢に無ければ足してから入れる。
    /// マスタから消されたコードが明細に残っていても、値を落とさずに出すため。
    /// </summary>
    private static void SetComboValue(DataGridViewRow row, string column, string? value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? "" : value;

        if (row.DataGridView?.Columns[column] is DataGridViewComboBoxColumn col
            && text.Length > 0 && !col.Items.Contains(text))
        {
            col.Items.Add(text);
        }

        row.Cells[column].Value = text;
    }

    private static DataGridViewComboBoxColumn Combo(string name, string header, int width) => new()
    {
        Name = name, HeaderText = header, Width = width,
        FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
    };

    private void BuildAccountsTab()
    {
        _accounts.Columns.AddRange(
            Combo("Account", "科目", 220), Combo("Dept", "部門", 180),
            Ui.Col("Debit", "借方", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Credit", "貸方", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Remarks", "備考", 280));
        AddTab("科目残高", _accounts);
    }

    private void BuildPartnerTab(DataGridView grid, string title, string docLabel, string dateLabel)
    {
        grid.Columns.AddRange(
            Combo("Partner", "取引先", 200), Combo("Account", "科目", 180), Combo("Dept", "部門", 160),
            Ui.Col("DocNo", docLabel, 130),
            Ui.Col("DocDate", dateLabel, 110),
            Ui.Col("Due", "期日", 110),
            Ui.Col("Amount", "金額", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Remarks", "備考", 220));
        AddTab(title, grid);
    }

    private void BuildStockTab()
    {
        var state = Combo("State", "状態", 110);
        foreach (var s in new[] { Codes.StockMaterial, Codes.StockWip, Codes.StockSemi, Codes.StockFinished })
            state.Items.Add(Codes.StockStateName(s));

        _stocks.Columns.AddRange(
            Combo("Product", "品目", 240), state, Combo("Store", "置き場所", 160),
            Combo("Account", "科目", 160), Combo("Dept", "部門", 150),
            Ui.Col("Qty", "数量", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Cost", "単価", 120, rightAlign: true, format: "#,##0.00"),
            Ui.Col("Amount", "金額", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Remarks", "備考", 200));
        AddTab("在庫", _stocks);
    }

    private void BuildNoteTab()
    {
        var dir = Combo("Direction", "受取/支払", 100);
        dir.Items.Add("受取");
        dir.Items.Add("支払");

        var type = Combo("Type", "種類", 130);
        type.Items.Add("約束手形");
        type.Items.Add("小切手");
        type.Items.Add("電子記録債権");

        _notes.Columns.AddRange(
            dir, type,
            Ui.Col("NoteNo", "証書番号", 150),
            Combo("Partner", "取引先", 180), Combo("Account", "科目", 170), Combo("Dept", "部門", 150),
            Ui.Col("Issue", "振出日", 110),
            Ui.Col("Due", "期日", 110),
            Ui.Col("Bank", "銀行", 150),
            Ui.Col("Amount", "金額", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Remarks", "備考", 180));
        AddTab("手形・でんさい", _notes);
    }

    private void BuildProjectTab()
    {
        _projects.Columns.AddRange(
            Ui.Col("Code", "工事コード", 130),
            Ui.Col("Name", "工事名", 240),
            Combo("Partner", "発注者", 170), Combo("Type", "業種", 170), Combo("Dept", "部門", 150),
            Ui.Col("Start", "着工", 100),
            Ui.Col("End", "完成予定", 100),
            Ui.Col("Contract", "受注金額", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Budget", "実行予算", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Cost", "累計原価", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Progress", "計上済出来高", 150, rightAlign: true, format: "#,##0"),
            Ui.Col("Billed", "うち請求済", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Judge", "見かた", 200));
        _projects.Columns["Judge"]!.ReadOnly = true;
        _projects.CellEndEdit += (_, e) => { if (e.RowIndex >= 0) JudgeProject(e.RowIndex); };
        AddTab("工事", _projects);
    }

    private void BuildLotTab()
    {
        _lots.Columns.AddRange(
            Ui.Col("LotNo", "ロット番号", 150),
            Combo("Product", "品目", 240), Combo("Dept", "部門", 150),
            Ui.Col("Planned", "計画数", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Completed", "完成数", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Material", "材料費", 130, rightAlign: true, format: "#,##0"),
            Ui.Col("Labor", "労務費", 130, rightAlign: true, format: "#,##0"),
            Ui.Col("Overhead", "経費", 130, rightAlign: true, format: "#,##0"),
            Ui.Col("Total", "合計", 140, rightAlign: true, format: "#,##0"),
            Ui.Col("Start", "着手日", 110),
            Ui.Col("Remarks", "備考", 180));
        _lots.Columns["Total"]!.ReadOnly = true;
        _lots.CellEndEdit += (_, e) => { if (e.RowIndex >= 0) SumLot(e.RowIndex); };
        AddTab("製造ロット", _lots);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() =>
        {
            _accountMaster = Session.Master.ListAccounts();
            _deptMaster = Session.Master.ListDepartments();
            _partnerMaster = Session.Master.ListPartners();
            _productMaster = Session.Product.ListProducts();
            _storeMaster = Session.Spa.ListStores();
            _batchList = Session.Opening.ListBatches();
        });

        FillComboItems();

        _batches.Rows.Clear();
        foreach (var b in _batchList)
        {
            Ui.AddRow(_batches,
                b.OpeningNo, b.Title, b.FiscalYear, b.OpeningDate.ToString("yyyy/MM/dd"),
                b.StatusName,
                b.FixedAt?.ToString("yyyy/MM/dd HH:mm") ?? "", b.CreatedByName ?? "");
        }

        if (_batchList.Count > 0) _batches.Rows[0].Selected = true;
        ShowSelected();
    }

    private void FillComboItems()
    {
        void Fill(DataGridView grid, string column, IEnumerable<string> items, bool withEmpty = false)
        {
            if (!grid.Columns.Contains(column)) return;
            if (grid.Columns[column] is not DataGridViewComboBoxColumn col) return;

            col.Items.Clear();
            if (withEmpty) col.Items.Add("(指定しない)");
            foreach (var i in items) col.Items.Add(i);
        }

        var accounts = _accountMaster.Select(a => $"{a.AccountCode} {a.AccountName}").ToList();
        var depts = _deptMaster.Select(d => $"{d.DeptCode} {d.DeptName}").ToList();
        var partners = _partnerMaster.Select(p => $"{p.PartnerCode} {p.PartnerName}").ToList();
        var products = _productMaster.Select(p => $"{p.ProductCode} {p.ProductName}").ToList();
        var stores = _storeMaster.Select(s => $"{s.StoreCode} {s.StoreName}").ToList();

        foreach (var g in new[] { _accounts, _ar, _ap, _stocks, _notes })
        {
            Fill(g, "Account", accounts);
            Fill(g, "Dept", depts);
            Fill(g, "Partner", partners);
        }

        Fill(_projects, "Dept", depts);
        Fill(_projects, "Partner", partners, withEmpty: true);
        Fill(_lots, "Dept", depts);
        Fill(_stocks, "Product", products);
        Fill(_lots, "Product", products);
        Fill(_stocks, "Store", stores, withEmpty: true);

        if (_projects.Columns["Type"] is DataGridViewComboBoxColumn type)
        {
            type.Items.Clear();
            type.Items.Add("(指定しない)");
            foreach (var t in ConstructionDemoPresets.All)
                type.Items.Add($"{t.ConstTypeCode} {t.ConstTypeName}");
        }
    }

    private void ShowSelected()
    {
        var index = _batches.CurrentRow?.Index ?? -1;
        _current = index >= 0 && index < _batchList.Count ? _batchList[index] : null;

        ClearGrids();
        _check.Rows.Clear();
        _checkNote.Text = "";

        if (_current is null)
        {
            _state.Text = "導入残高はまだありません";
            _balance.Text = "[新規作成] から始めてください";
            return;
        }

        Run(() => _detail = Session.Opening.GetDetail(_current.OpeningId));

        FillAccounts();
        FillPartners(_ar, _detail.Receivables);
        FillPartners(_ap, _detail.Payables);
        FillStocks();
        FillNotes();
        FillProjects();
        FillLots();

        var editable = _current.IsEditable;
        foreach (var g in AllGrids())
        {
            g.ReadOnly = !editable;
            g.AllowUserToAddRows = editable;
            g.AllowUserToDeleteRows = editable;
        }
        if (editable)
        {
            _projects.Columns["Judge"]!.ReadOnly = true;
            _lots.Columns["Total"]!.ReadOnly = true;
        }

        /* 明細の件数は見出しの行には書かない。
           DataGridView はセルへの代入で選択が動くことがあり、
           SelectionChanged → ShowSelected → 代入 …… と止まらなくなる。
           件数は下の帯に出す。 */
        _state.Text = $"{_current.OpeningNo} {_current.Title} ({_current.StatusName})";
        _balance.Text = $"{_current.FiscalYear} 年度 ／ 基準日 {_current.OpeningDate:yyyy/MM/dd}"
            + $" ／ 明細 {_detail.TotalLineCount} 行";

        RunCheck();
    }

    private IEnumerable<DataGridView> AllGrids() =>
        new[] { _accounts, _ar, _ap, _stocks, _notes, _projects, _lots };

    private void ClearGrids()
    {
        foreach (var g in AllGrids()) g.Rows.Clear();
    }

    /*----------------------------------------------------------------
     * 表への流し込み
     *--------------------------------------------------------------*/

    private static string Label(string? code, string? name) =>
        string.IsNullOrWhiteSpace(code) ? "(指定しない)" : $"{code} {name}";

    private void FillAccounts()
    {
        foreach (var l in _detail.Accounts)
        {
            var i = _accounts.Rows.Add();
            var row = _accounts.Rows[i];
            SetComboValue(row, "Account", Label(l.AccountCode, l.AccountName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["Debit"].Value = l.DebitAmount;
            row.Cells["Credit"].Value = l.CreditAmount;
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }
    }

    private void FillPartners(DataGridView grid, List<OpeningPartnerLine> lines)
    {
        foreach (var l in lines)
        {
            var i = grid.Rows.Add();
            var row = grid.Rows[i];
            SetComboValue(row, "Partner", Label(l.PartnerCode, l.PartnerName));
            SetComboValue(row, "Account", Label(l.AccountCode, l.AccountName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["DocNo"].Value = l.DocumentNo ?? "";
            row.Cells["DocDate"].Value = l.DocumentDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["Due"].Value = l.DueDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["Amount"].Value = l.Amount;
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }
    }

    private void FillStocks()
    {
        foreach (var l in _detail.Stocks)
        {
            var i = _stocks.Rows.Add();
            var row = _stocks.Rows[i];
            SetComboValue(row, "Product", Label(l.ProductCode, l.ProductName));
            SetComboValue(row, "State", l.StockStateName);
            SetComboValue(row, "Store", string.IsNullOrWhiteSpace(l.StoreCode)
                ? "(指定しない)" : Label(l.StoreCode, l.StoreName));
            SetComboValue(row, "Account", Label(l.AccountCode, l.AccountName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["Qty"].Value = l.Quantity;
            row.Cells["Cost"].Value = l.UnitCost;
            row.Cells["Amount"].Value = l.Amount;
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }
    }

    private void FillNotes()
    {
        foreach (var l in _detail.Notes)
        {
            var i = _notes.Rows.Add();
            var row = _notes.Rows[i];
            SetComboValue(row, "Direction", l.DirectionName);
            SetComboValue(row, "Type", NoteTypeLabel(l.NoteType));
            row.Cells["NoteNo"].Value = l.NoteNo;
            SetComboValue(row, "Partner", Label(l.PartnerCode, l.PartnerName));
            SetComboValue(row, "Account", Label(l.AccountCode, l.AccountName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["Issue"].Value = l.IssueDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["Due"].Value = l.DueDate.ToString("yyyy/MM/dd");
            row.Cells["Bank"].Value = l.BankName ?? "";
            row.Cells["Amount"].Value = l.Amount;
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }
    }

    private void FillProjects()
    {
        foreach (var l in _detail.Projects)
        {
            var i = _projects.Rows.Add();
            var row = _projects.Rows[i];
            row.Cells["Code"].Value = l.ProjectCode;
            row.Cells["Name"].Value = l.ProjectName;
            SetComboValue(row, "Partner", Label(l.PartnerCode, l.PartnerName));
            SetComboValue(row, "Type", Label(l.ConstTypeCode, l.ConstTypeName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["Start"].Value = l.StartDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["End"].Value = l.EndDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["Contract"].Value = l.ContractAmount;
            row.Cells["Budget"].Value = l.BudgetAmount;
            row.Cells["Cost"].Value = l.CostToDate;
            row.Cells["Progress"].Value = l.ProgressAmount;
            row.Cells["Billed"].Value = l.BilledAmount;
            JudgeProject(i);
        }
    }

    private void FillLots()
    {
        foreach (var l in _detail.Lots)
        {
            var i = _lots.Rows.Add();
            var row = _lots.Rows[i];
            row.Cells["LotNo"].Value = l.LotNo;
            SetComboValue(row, "Product", Label(l.ProductCode, l.ProductName));
            SetComboValue(row, "Dept", Label(l.DeptCode, l.DeptName));
            row.Cells["Planned"].Value = l.PlannedQty;
            row.Cells["Completed"].Value = l.CompletedQty;
            row.Cells["Material"].Value = l.MaterialCost;
            row.Cells["Labor"].Value = l.LaborCost;
            row.Cells["Overhead"].Value = l.OverheadCost;
            row.Cells["Total"].Value = l.TotalCost;
            row.Cells["Start"].Value = l.StartDate?.ToString("yyyy/MM/dd") ?? "";
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }
    }

    /// <summary>工事の 4 つの数字から、読みかたを 1 行添える。</summary>
    private void JudgeProject(int rowIndex)
    {
        if (rowIndex >= _projects.Rows.Count) return;
        var row = _projects.Rows[rowIndex];
        if (row.IsNewRow) return;

        var line = new OpeningProjectLine
        {
            ContractAmount = Dec(row.Cells["Contract"].Value),
            BudgetAmount = Dec(row.Cells["Budget"].Value),
            CostToDate = Dec(row.Cells["Cost"].Value),
            ProgressAmount = Dec(row.Cells["Progress"].Value),
            BilledAmount = Dec(row.Cells["Billed"].Value),
        };

        var text = line.IsCostAhead
            ? $"原価 {line.CostRate:0.0}% > 出来高 {line.ProgressRate:0.0}%"
            : $"原価 {line.CostRate:0.0}% / 出来高 {line.ProgressRate:0.0}%";

        if (line.UnbilledAmount > 0) text += $" / 未請求 {line.UnbilledAmount:N0}";

        row.Cells["Judge"].Value = text;
        row.Cells["Judge"].Style.ForeColor = line.IsCostAhead ? Ui.Warning : Ui.TextSub;
    }

    private void SumLot(int rowIndex)
    {
        if (rowIndex >= _lots.Rows.Count) return;
        var row = _lots.Rows[rowIndex];
        if (row.IsNewRow) return;

        row.Cells["Total"].Value =
            Dec(row.Cells["Material"].Value) + Dec(row.Cells["Labor"].Value) + Dec(row.Cells["Overhead"].Value);
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void SaveActiveTab()
    {
        if (_current is null) { Ui.Warn(this, "導入残高を選んでください。"); return; }
        if (!_current.IsEditable) { Ui.Warn(this, "確定した導入残高は変更できません。"); return; }

        var id = _current.OpeningId;
        var actor = Session.CurrentUser;

        var ok = _tabs.SelectedIndex switch
        {
            0 => TryRun(() => Session.Opening.SaveAccounts(actor, id, ReadAccounts())),
            1 => TryRun(() => Session.Opening.SavePartnerLines(actor, id, Codes.OpeningAr, ReadPartners(_ar, Codes.OpeningAr))),
            2 => TryRun(() => Session.Opening.SavePartnerLines(actor, id, Codes.OpeningAp, ReadPartners(_ap, Codes.OpeningAp))),
            3 => TryRun(() => Session.Opening.SaveStocks(actor, id, ReadStocks())),
            4 => TryRun(() => Session.Opening.SaveNotes(actor, id, ReadNotes())),
            5 => TryRun(() => Session.Opening.SaveProjects(actor, id, ReadProjects())),
            6 => TryRun(() => Session.Opening.SaveLots(actor, id, ReadLots())),
            _ => false,
        };

        if (!ok) return;

        Run(() => _detail = Session.Opening.GetDetail(id));
        RunCheck();
    }

    private List<OpeningAccountLine> ReadAccounts() =>
        Rows(_accounts).Select(row => new OpeningAccountLine
        {
            AccountCode = Code(row, "Account"),
            DeptCode = Code(row, "Dept"),
            DebitAmount = Dec(row.Cells["Debit"].Value),
            CreditAmount = Dec(row.Cells["Credit"].Value),
            Remarks = Str(row, "Remarks"),
        }).ToList();

    private List<OpeningPartnerLine> ReadPartners(DataGridView grid, string section) =>
        Rows(grid).Select(row => new OpeningPartnerLine
        {
            Section = section,
            PartnerCode = Code(row, "Partner"),
            AccountCode = Code(row, "Account"),
            DeptCode = Code(row, "Dept"),
            DocumentNo = Str(row, "DocNo"),
            DocumentDate = Date(row, "DocDate"),
            DueDate = Date(row, "Due"),
            Amount = Dec(row.Cells["Amount"].Value),
            Remarks = Str(row, "Remarks"),
        }).ToList();

    private List<OpeningStockLine> ReadStocks() =>
        Rows(_stocks).Select(row => new OpeningStockLine
        {
            ProductCode = Code(row, "Product"),
            StockState = StockStateOf(Str(row, "State")),
            StoreCode = Code(row, "Store"),
            AccountCode = Code(row, "Account"),
            DeptCode = Code(row, "Dept"),
            Quantity = Dec(row.Cells["Qty"].Value),
            UnitCost = Dec(row.Cells["Cost"].Value),
            Amount = Dec(row.Cells["Amount"].Value),
            Remarks = Str(row, "Remarks"),
        }).ToList();

    private List<OpeningNoteLine> ReadNotes() =>
        Rows(_notes).Select(row => new OpeningNoteLine
        {
            NoteDirection = Str(row, "Direction") == "支払" ? Codes.NotePay : Codes.NoteReceive,
            NoteType = NoteTypeCode(Str(row, "Type")),
            NoteNo = Str(row, "NoteNo") ?? "",
            PartnerCode = Code(row, "Partner"),
            AccountCode = Code(row, "Account"),
            DeptCode = Code(row, "Dept"),
            IssueDate = Date(row, "Issue"),
            DueDate = Date(row, "Due") ?? _current!.OpeningDate,
            BankName = Str(row, "Bank"),
            Amount = Dec(row.Cells["Amount"].Value),
            Remarks = Str(row, "Remarks"),
        }).ToList();

    private List<OpeningProjectLine> ReadProjects() =>
        Rows(_projects).Select(row => new OpeningProjectLine
        {
            ProjectCode = Str(row, "Code") ?? "",
            ProjectName = Str(row, "Name") ?? "",
            PartnerCode = Code(row, "Partner"),
            ConstTypeCode = Code(row, "Type"),
            DeptCode = Code(row, "Dept"),
            StartDate = Date(row, "Start"),
            EndDate = Date(row, "End"),
            ContractAmount = Dec(row.Cells["Contract"].Value),
            BudgetAmount = Dec(row.Cells["Budget"].Value),
            CostToDate = Dec(row.Cells["Cost"].Value),
            ProgressAmount = Dec(row.Cells["Progress"].Value),
            BilledAmount = Dec(row.Cells["Billed"].Value),
            AccountCode = "1310",
        }).ToList();

    private List<OpeningLotLine> ReadLots() =>
        Rows(_lots).Select(row => new OpeningLotLine
        {
            LotNo = Str(row, "LotNo") ?? "",
            ProductCode = Code(row, "Product"),
            DeptCode = Code(row, "Dept"),
            PlannedQty = Dec(row.Cells["Planned"].Value),
            CompletedQty = Dec(row.Cells["Completed"].Value),
            MaterialCost = Dec(row.Cells["Material"].Value),
            LaborCost = Dec(row.Cells["Labor"].Value),
            OverheadCost = Dec(row.Cells["Overhead"].Value),
            StartDate = Date(row, "Start"),
            AccountCode = "1330",
        }).ToList();

    /*----------------------------------------------------------------
     * 表からの読み取り
     *--------------------------------------------------------------*/

    private static IEnumerable<DataGridViewRow> Rows(DataGridView grid) =>
        grid.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow);

    private static string? Str(DataGridViewRow row, string column)
    {
        var text = row.Cells[column].Value as string;
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>「コード 名前」からコードだけ取り出す。「(指定しない)」は空。</summary>
    private static string Code(DataGridViewRow row, string column)
    {
        var text = Str(row, column);
        if (text is null || text.StartsWith('(')) return "";
        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }

    private static decimal Dec(object? value) =>
        value is null ? 0 : decimal.TryParse(value.ToString(), out var v) ? v : 0;

    private static DateTime? Date(DataGridViewRow row, string column) =>
        Str(row, column) is { } text && DateTime.TryParse(text, out var d) ? d : null;

    private static string StockStateOf(string? name) => name switch
    {
        "材料" => Codes.StockMaterial,
        "仕掛品" => Codes.StockWip,
        "半製品" => Codes.StockSemi,
        _ => Codes.StockFinished,
    };

    private static string NoteTypeLabel(string code) => code switch
    {
        "CHECK" => "小切手",
        "DENSAI" => "電子記録債権",
        _ => "約束手形",
    };

    private static string NoteTypeCode(string? label) => label switch
    {
        "小切手" => "CHECK",
        "電子記録債権" => "DENSAI",
        _ => "PROMISSORY",
    };

    /*================================================================
     * 検算・確定
     *==============================================================*/

    private void RunCheck()
    {
        if (_current is null) return;

        OpeningCheckResult? result = null;
        if (!TryRun(() => result = Session.Opening.Check(_current.OpeningId))) return;

        _check.Rows.Clear();
        foreach (var r in result!.Rows)
        {
            var matched = r.IsMatched(result.Tolerance);
            var index = Ui.AddRow(_check,
                r.SectionName, r.AccountName, r.AccountAmount, r.DetailAmount, r.DetailCount,
                r.Diff, matched ? "一致" : "不一致");

            if (!matched) _check.Rows[index].Cells["Judge"].Style.ForeColor = Ui.Danger;
        }

        _checkNote.Text = $"借方 {Ui.Yen(result.TotalDebit)} ／ 貸方 {Ui.Yen(result.TotalCredit)}"
            + $" ／ {result.Summary}"
            + (result.Tolerance > 0 ? $" (許容差 {result.Tolerance:N0} 円)" : "");
        _checkNote.ForeColor = result.CanFix ? Ui.Accent : Ui.Danger;
    }

    private void Create()
    {
        using var form = new OpeningCreateForm(Session);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Fix()
    {
        if (_current is null) { Ui.Warn(this, "導入残高を選んでください。"); return; }

        if (!Ui.Confirm(this,
            $"{_current.OpeningNo} を確定します。\n\n"
            + $"・{_current.FiscalYear} 年度の期首残高として試算表に出ます\n"
            + "・在庫の明細を在庫数量に反映します\n\n"
            + "よろしいですか。"))
            return;

        OpeningCheckResult? result = null;
        if (!TryRun(() => result = Session.Opening.Fix(Session.CurrentUser, _current.OpeningId))) return;

        Ui.Info(this, $"確定しました。\n\n{result!.Summary}");
        ReloadData();
    }

    private void Unfix()
    {
        if (_current is null) { Ui.Warn(this, "導入残高を選んでください。"); return; }

        using var form = new ReasonForm("確定の取消", "取消の理由",
            "期首残高は消しますが、在庫への反映は戻しません。\n"
            + "使い始めたあとの入出庫が乗っているため、戻すと帳簿と現物が合わなくなります。");

        if (form.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Opening.Unfix(Session.CurrentUser, _current.OpeningId, form.Reason)))
            ReloadData();
    }

    private void Delete()
    {
        if (_current is null) { Ui.Warn(this, "導入残高を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{_current.OpeningNo} を削除しますか。明細もすべて消えます。")) return;

        if (TryRun(() => Session.Opening.DeleteBatch(Session.CurrentUser, _current.OpeningId)))
            ReloadData();
    }
}
