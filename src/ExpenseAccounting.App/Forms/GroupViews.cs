using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/*====================================================================
 * グループ会社
 *==================================================================*/

/// <summary>
/// グループ会社の一覧。会社ごとにデータベースが分かれているので、
/// どの会社がどのデータベースを使っていて、いま繋がるかどうかを出す。
/// </summary>
public sealed class GroupCompanyView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private List<Company> _rows = new();

    public GroupCompanyView(Session session) : base(session)
    {
        var header = Ui.PageHeader("グループ会社",
            "業務データは会社ごとに別のデータベースに分かれています。ここではその対応と、接続できるかどうかを確認します。");

        var card = Ui.Card("会社一覧");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("Code", "会社コード", 90),
            Ui.Col("Name", "会社名", 220),
            Ui.Col("Parent", "親会社", 90),
            Ui.Col("Ratio", "持株比率", 80, rightAlign: true),
            Ui.Col("Scope", "連結", 70),
            Ui.Col("Db", "データベース", 220),
            Ui.Col("Fiscal", "決算月", 70, rightAlign: true),
            Ui.Col("State", "接続", 260));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(header);
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var add = Ui.PrimaryButton("会社を追加", 110);
        add.Click += (_, _) => Edit(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit();

        var test = Ui.NormalButton("接続を確認", 110);
        test.Click += (_, _) => ReloadData();

        var create = Ui.NormalButton("データベースを作成", 150);
        create.Click += (_, _) => CreateDatabase();

        var x = 0;
        foreach (var b in new[] { add, edit, test, create })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
            _bottomGroups.Add(new RowWrap.Item[] { new(b, b.Width + 8, 0) });
        }

        _summary.Location = new Point(x + 12, 14);
        bottom.Controls.Add(_summary);
        // 説明は最後のボタンの 12px 右。狭いと次の段へ回す
        _bottomGroups.Add(new RowWrap.Item[] { new(new Label { Width = 12 }, 12, 0), new(_summary, 0, 8) });
        _bottom = bottom;
        _summary.SizeChanged += (_, _) => PerformLayout();
        return bottom;
    }

    private Panel? _bottom;
    private readonly List<IReadOnlyList<RowWrap.Item>> _bottomGroups = new();

    /// <summary>
    /// 狭い画面では、会社数の説明をボタンの下の段へ回す
    /// (C# 版の不具合を修正: 固定位置で、狭いと右端が切れていた)。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_bottom is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var lines = RowWrap.Place(0, 6, width, 38, 0, _bottomGroups);
            RowWrap.Height(_bottom, 10 + lines * 38);
        }
        base.OnLayout(e);
    }

    public override void ReloadData()
    {
        _rows = Session.Companies.ListWithStatus();
        _grid.Rows.Clear();

        foreach (var c in _rows)
        {
            var i = Ui.AddRow(_grid, 
                c.CompanyCode, c.CompanyName,
                c.IsParent ? "親会社" : c.ParentCompanyCode ?? "",
                $"{c.OwnershipRatio:0.##}%", c.ScopeName, c.DatabaseName,
                $"{c.FiscalMonth}月",
                c.ConnectionError is null ? "接続できます" : c.ConnectionError);

            _grid.Rows[i].Tag = c.CompanyCode;

            if (c.ConnectionError is not null)
                _grid.Rows[i].Cells["State"].Style.ForeColor = Ui.Danger;
            else
                _grid.Rows[i].Cells["State"].Style.ForeColor = Ui.Accent;

            if (c.IsParent) _grid.Rows[i].Cells["Parent"].Style.Font = Ui.FontBold;
            if (!c.IsActive) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var ok = _rows.Count(c => c.ConnectionError is null);
        _summary.Text = $"{Session.Companies.GroupName} : {_rows.Count} 社 / 接続できる会社 {ok} 社" +
                        (Session.CurrentCompany is { } cur ? $" ／ いま開いている会社 : {cur.CompanyName}" : "");
    }

    private Company? Selected() =>
        _grid.CurrentRow?.Tag is string code ? _rows.FirstOrDefault(c => c.CompanyCode == code) : null;

    /// <summary>
    /// 選んでいる会社のデータベースを作る。
    ///
    /// 会社を足しただけでは中身が無い。ここで同じスキーマと初期マスタを入れて、
    /// ログインできる状態にする。DbSetup (setup-database.cmd) と同じ手順を通る。
    /// </summary>
    private void CreateDatabase()
    {
        var company = Selected();
        if (company is null)
        {
            Ui.Warn(this, "会社を選んでください。");
            return;
        }

        var provisioner = Session.Provisioner;

        var missing = provisioner.MissingScripts();
        if (missing.Count > 0)
        {
            Ui.Warn(this,
                "データベースを作るスクリプトが見つかりません。\n\n" +
                $"探した場所 : {provisioner.ScriptsDirectory}\n" +
                $"足りないもの : {string.Join(" / ", missing)}");
            return;
        }

        var ready = provisioner.IsReady(company);
        if (ready)
        {
            if (!Ui.Confirm(this,
                $"{company.CompanyCode} {company.CompanyName} のデータベース\n" +
                $"'{company.DatabaseName}' には、もうテーブルがあります。\n\n" +
                "作り直すと、この会社の業務データはすべて消えます。\n" +
                "続けますか。"))
            {
                return;
            }
        }
        else
        {
            if (!Ui.Confirm(this,
                $"{company.CompanyCode} {company.CompanyName} のデータベースを作ります。\n\n" +
                $"サーバー     : {company.ServerName ?? "(いまの接続と同じ)"}\n" +
                $"データベース : {company.DatabaseName}\n\n" +
                "初期マスタ (勘定科目・部門・利用者など) まで入ります。\n" +
                "デモデータは入りません。"))
            {
                return;
            }
        }

        try
        {
            Ui.Busy(this, () => provisioner.Provision(company, recreate: ready));
            Ui.Info(this,
                $"{company.CompanyCode} {company.CompanyName} のデータベースを作りました。\n" +
                "ログイン画面で会社を選べるようになります。");
        }
        catch (BusinessException ex)
        {
            Ui.Warn(this, ex.Message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }

        ReloadData();
    }

    private void Edit(bool isNew = false)
    {
        var company = isNew ? new Company { DisplayOrder = (_rows.Count + 1) * 10 } : Selected();
        if (company is null)
        {
            Ui.Warn(this, "会社を選んでください。");
            return;
        }

        using var f = new CompanyEditForm(Session, company, isNew);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }
}

/// <summary>グループ会社の登録・編集。</summary>
public sealed class CompanyEditForm : Form
{
    private readonly Session _session;
    private readonly Company _company;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(120);
    private readonly TextBox _name = Ui.Text(320);
    private readonly TextBox _short = Ui.Text(160);
    private readonly TextBox _db = Ui.Text(320);
    private readonly TextBox _server = Ui.Text(220);
    private readonly ComboBox _parent = Ui.Combo(220);
    private readonly CheckBox _isParent = new() { Text = "この会社を連結の頂点 (親会社) にする", Font = Ui.FontBase, AutoSize = true };
    private readonly NumericUpDown _ratio = new() { Width = 100, DecimalPlaces = 2, Maximum = 100, Minimum = 0.01m, Value = 100, Font = Ui.FontBase };
    private readonly ComboBox _scope = Ui.Combo(140);
    private readonly NumericUpDown _fiscal = new() { Width = 70, Maximum = 12, Minimum = 1, Value = 3, Font = Ui.FontBase };
    private readonly TextBox _corp = Ui.Text(180);
    private readonly TextBox _invoice = Ui.Text(180);
    private readonly NumericUpDown _order = new() { Width = 80, Maximum = 9999, Font = Ui.FontBase };
    private readonly CheckBox _active = new() { Text = "使用する", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly Label _state = new() { Font = Ui.FontSub, AutoSize = false, Width = 420, Height = 34 };

    private List<Company> _all = new();

    /// <summary>データベース名を利用者が自分で直したか。直したら自動生成しない。</summary>
    private bool _dbEdited;

    public CompanyEditForm(Session session, Company company, bool isNew)
    {
        _session = session;
        _company = company;
        _isNew = isNew;

        Text = isNew ? "グループ会社の追加" : $"グループ会社の編集 - {company.CompanyName}";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(700, 560);
        BackColor = Color.White;

        var y = 20;
        void Row(string caption, Control c, string? hint = null)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(160, y);
            Controls.Add(c);

            if (hint is not null)
            {
                var h = new Label
                {
                    Text = hint, Font = Ui.FontSub, ForeColor = Ui.TextSub,
                    AutoSize = false, Width = 500, Height = 16,
                    Location = new Point(160, y + c.Height + 2),
                };
                Controls.Add(h);
                y += c.Height + 22;
            }
            else
            {
                y += c.Height + 12;
            }
        }

        Row("会社コード", _code, "登録後は変えないでください。連結や分散処理がこのコードで会社を指します。");

        // 新規のときは、会社コードからデータベース名を組み立てて入れておく。
        // 空のままだと命名がばらけ、規則から外れた名前になりやすい。
        if (isNew)
        {
            _code.TextChanged += (_, _) =>
            {
                if (_dbEdited) return;
                var code = _code.Text.Trim();
                _db.Text = code.Length == 0
                    ? ""
                    : $"{CompanyProvisioner.DefaultDatabaseName}_{code}";
            };
            _db.TextChanged += (_, _) =>
            {
                // 利用者が自分で直したら、以降は上書きしない
                var expected = $"{CompanyProvisioner.DefaultDatabaseName}_{_code.Text.Trim()}";
                if (_db.Text.Trim() != expected && _db.Text.Trim().Length > 0) _dbEdited = true;
            };
        }
        Row("会社名", _name);
        Row("略称", _short);
        Row("データベース", _db,
            "この会社の業務データが入るデータベース。会社ごとに別の名前にします。"
            + " 保存したあと、一覧の [データベースを作成] で中身を作ります。");
        Row("サーバー", _server, "空欄なら、いまの接続と同じインスタンスを使います。");
        Row("親会社", _parent);
        Row("", _isParent);
        Row("持株比率 (%)", _ratio, "親会社から見た議決権の比率。100 未満だと非支配株主持分が計上されます。");
        Row("連結の範囲", _scope);
        Row("決算月", _fiscal);
        Row("法人番号", _corp);
        Row("登録番号", _invoice);
        Row("表示順", _order);
        Row("", _active);

        _state.Location = new Point(160, y);
        Controls.Add(_state);

        var test = Ui.NormalButton("接続を確認", 110);
        test.Location = new Point(24, y);
        test.Click += (_, _) => TestConnection();
        Controls.Add(test);

        // C# 版の不具合を修正: ClientSize 700×560 固定で、行を積むと [接続を確認] が下端からはみ出していた。
        // はみ出す分だけ高さを足す (幅と並びはそのまま)
        ClientSize = new Size(700, Math.Max(560, y + test.Height + 56));

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) => Save();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
        Load += (_, _) => Fill();
    }

    private void Fill()
    {
        _all = _session.Companies.ListCompanies(activeOnly: false);

        _scope.Items.AddRange(new object[] { "連結 (全部連結)", "持分法", "連結対象外" });
        _parent.Items.Add("(なし)");
        foreach (var c in _all.Where(c => c.CompanyCode != _company.CompanyCode))
            _parent.Items.Add($"{c.CompanyCode} {c.CompanyName}");

        _code.Text = _company.CompanyCode;
        _code.Enabled = _isNew;
        _name.Text = _company.CompanyName;
        _short.Text = _company.ShortName;
        _db.Text = _company.DatabaseName;
        _server.Text = _company.ServerName ?? "";
        _isParent.Checked = _company.IsParent;
        _ratio.Value = Math.Clamp(_company.OwnershipRatio, 0.01m, 100m);
        _fiscal.Value = _company.FiscalMonth;
        _corp.Text = _company.CorporateNumber ?? "";
        _invoice.Text = _company.InvoiceRegNo ?? "";
        _order.Value = Math.Clamp(_company.DisplayOrder, 0, 9999);
        _active.Checked = _company.IsActive;

        _scope.SelectedIndex = _company.ConsolidationScope switch
        {
            Codes.ConsolEquity => 1,
            Codes.ConsolNone => 2,
            _ => 0,
        };

        var pi = _all.FindIndex(c => c.CompanyCode == _company.ParentCompanyCode);
        _parent.SelectedIndex = pi >= 0 && _company.ParentCompanyCode is not null
            ? _all.Where(c => c.CompanyCode != _company.CompanyCode)
                  .ToList().FindIndex(c => c.CompanyCode == _company.ParentCompanyCode) + 1
            : 0;
        if (_parent.SelectedIndex < 0) _parent.SelectedIndex = 0;
    }

    private Company Collect()
    {
        var others = _all.Where(c => c.CompanyCode != _company.CompanyCode).ToList();

        return new Company
        {
            CompanyCode = _code.Text.Trim(),
            CompanyName = _name.Text.Trim(),
            ShortName = string.IsNullOrWhiteSpace(_short.Text) ? _name.Text.Trim() : _short.Text.Trim(),
            DatabaseName = _db.Text.Trim(),
            ServerName = string.IsNullOrWhiteSpace(_server.Text) ? null : _server.Text.Trim(),
            ParentCompanyCode = _parent.SelectedIndex > 0 && _parent.SelectedIndex - 1 < others.Count
                ? others[_parent.SelectedIndex - 1].CompanyCode : null,
            IsParent = _isParent.Checked,
            OwnershipRatio = _ratio.Value,
            ConsolidationScope = _scope.SelectedIndex switch
            {
                1 => Codes.ConsolEquity,
                2 => Codes.ConsolNone,
                _ => Codes.ConsolFull,
            },
            CorporateNumber = string.IsNullOrWhiteSpace(_corp.Text) ? null : _corp.Text.Trim(),
            InvoiceRegNo = string.IsNullOrWhiteSpace(_invoice.Text) ? null : _invoice.Text.Trim(),
            FiscalMonth = (int)_fiscal.Value,
            DisplayOrder = (int)_order.Value,
            IsActive = _active.Checked,
        };
    }

    private void TestConnection()
    {
        try
        {
            var error = _session.Companies.TestCompany(Collect());
            _state.Text = error ?? "接続できます。";
            _state.ForeColor = error is null ? Ui.Accent : Ui.Danger;
        }
        catch (Exception ex)
        {
            _state.Text = ex.Message;
            _state.ForeColor = Ui.Danger;
        }
    }

    private void Save()
    {
        try
        {
            _session.Companies.Save(Collect());
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (BusinessException ex)
        {
            Ui.Warn(this, ex.Message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}

/*====================================================================
 * 連結パッケージ
 *==================================================================*/

/// <summary>
/// 連結決算の本体。各社の残高を取り込み、内部取引を照合し、
/// 消去仕訳を作るところまでを 1 つの画面で行う。
///
/// 各社の取込は分散処理のジョブとして流すので、会社が増えても
/// 同じ手順のまま速さを保てる。
/// </summary>
public sealed class ConsolidationView : ViewBase
{
    private readonly DataGridView _list = Ui.Grid();
    private readonly DataGridView _companies = Ui.Grid();
    private readonly DataGridView _interco = Ui.Grid();
    private readonly DataGridView _elims = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _progress = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false, Width = 420, Height = 18 };

    private List<Consolidation> _rows = new();
    private Consolidation? _current;

    public ConsolidationView(Session session) : base(session)
    {
        var header = Ui.PageHeader("連結パッケージ",
            "各社の残高を取り込み、内部取引を消去して連結を組みます。取込は会社ごとに分けて並行で流します。");

        _list.Columns.AddRange(
            Ui.Col("No", "連結番号", 130),
            Ui.Col("Period", "対象", 140),
            Ui.Col("Title", "件名", 220),
            Ui.Col("Base", "決算日", 100),
            Ui.Col("Status", "状態", 100),
            Ui.Col("Companies", "対象会社", 80, rightAlign: true));
        _list.SelectionChanged += (_, _) => ShowDetail();

        var left = Ui.Card("連結パッケージ");
        left.Dock = DockStyle.Left;
        left.Width = 820;
        _left = left;
        left.Controls.Add(_list);

        _companies.Columns.AddRange(
            Ui.Col("Code", "会社", 80),
            Ui.Col("Name", "会社名", 190),
            Ui.Col("Ratio", "持株", 60, rightAlign: true),
            Ui.Col("Status", "取込", 80),
            Ui.Col("Count", "科目数", 70, rightAlign: true),
            Ui.MoneyCol("Debit", "借方", 120),
            Ui.MoneyCol("Credit", "貸方", 120),
            Ui.Col("Error", "メモ", 200));

        _interco.Columns.AddRange(
            Ui.Col("Type", "種類", 90),
            Ui.Col("From", "計上", 70),
            Ui.Col("To", "相手", 70),
            Ui.Col("Account", "科目", 160),
            Ui.MoneyCol("Amount", "自社計上", 120),
            Ui.MoneyCol("Counter", "相手計上", 120),
            Ui.MoneyCol("Diff", "差額", 110));

        _elims.Columns.AddRange(
            Ui.Col("No", "No", 50, rightAlign: true),
            Ui.Col("Type", "種類", 150),
            Ui.Col("Desc", "内容", 300),
            Ui.MoneyCol("Debit", "借方計", 120),
            Ui.MoneyCol("Credit", "貸方計", 120),
            Ui.Col("Auto", "作成", 70));
        _elims.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditElimination(); };

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Ui.FontBase };
        tabs.TabPages.Add(Tab("対象会社と取込", _companies));
        tabs.TabPages.Add(Tab("内部取引の照合", _interco));
        tabs.TabPages.Add(Tab("消去仕訳", _elims));

        var right = Ui.Card("内訳");
        right.Dock = DockStyle.Fill;
        right.Controls.Add(tabs);

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(BuildBottom());
        Controls.Add(header);
    }

    private static TabPage Tab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(6) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 78, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var create = Ui.PrimaryButton("新規作成", 100);
        create.Click += (_, _) => CreatePackage();

        var import = Ui.PrimaryButton("各社の残高を取込", 150);
        import.Click += (_, _) => ImportBalances();

        var interco = Ui.NormalButton("内部取引を抽出", 130);
        interco.Click += (_, _) => ExtractInterco();

        var auto = Ui.NormalButton("消去仕訳を自動作成", 150);
        auto.Click += (_, _) => GenerateAuto();

        var add = Ui.NormalButton("消去仕訳を追加", 130);
        add.Click += (_, _) => EditElimination(isNew: true);

        var fix = Ui.NormalButton("確定", 90);
        fix.Click += (_, _) => Fix();

        var del = Ui.DangerButton("削除", 90);
        del.Click += (_, _) => DeletePackage();

        var x = 0;
        foreach (var b in new[] { create, import, interco, auto, add, fix, del })
        {
            b.Location = new Point(x, 4);
            bottom.Controls.Add(b);
            x += b.Width + 8;
            _buttonGroups.Add(new RowWrap.Item[] { new(b, b.Width + 8, 0) });
        }

        _progress.Location = new Point(0, 38);
        bottom.Controls.Add(_progress);

        _summary.Location = new Point(0, 58);
        bottom.Controls.Add(_summary);
        _bottom = bottom;
        return bottom;
    }

    private Panel? _left;
    private Panel? _bottom;
    private readonly List<IReadOnlyList<RowWrap.Item>> _buttonGroups = new();

    /// <summary>
    /// 狭い画面への対応 (C# 版の不具合を修正: 左の一覧を 820px に固定していて、狭いと右の内訳が潰れ、
    /// ボタンも右端で切れていた)。一覧は幅の 55% までにし、ボタンは折り返す。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_left is not null && _bottom is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            RowWrap.Width(_left, Math.Max(360, Math.Min(820, width * 55 / 100)));
            var lines = RowWrap.Place(0, 4, width, 34, 0, _buttonGroups);
            var top = 4 + lines * 34;
            RowWrap.Move(_progress, 0, top);
            RowWrap.Move(_summary, 0, top + 20);
            RowWrap.Height(_bottom, top + 40);
        }
        base.OnLayout(e);
    }

    public override void ReloadData()
    {
        var keep = _current?.ConsolidationId;
        _rows = Session.Consolidation.ListConsolidations();
        _list.Rows.Clear();

        foreach (var c in _rows)
        {
            var i = Ui.AddRow(_list, c.ConsolNo, c.PeriodText, c.Title,
                c.BaseDate.ToString("yyyy/MM/dd"), c.StatusName, "");
            _list.Rows[i].Tag = c.ConsolidationId;

            _list.Rows[i].Cells["Status"].Style.ForeColor = c.Status switch
            {
                Codes.CnsFixed => Ui.Accent,
                Codes.CnsDraft => Ui.TextSub,
                _ => Ui.Primary,
            };
        }

        if (keep is { } id)
        {
            foreach (DataGridViewRow row in _list.Rows)
                if (row.Tag is int t && t == id) { row.Selected = true; break; }
        }
        else if (_list.Rows.Count > 0)
        {
            _list.Rows[0].Selected = true;
        }

        ShowDetail();
        _summary.Text = $"連結パッケージ {_rows.Count} 件";
    }

    private void ShowDetail()
    {
        _current = _list.CurrentRow?.Tag is int id ? Session.Consolidation.Get(id) : null;

        _companies.Rows.Clear();
        _interco.Rows.Clear();
        _elims.Rows.Clear();

        if (_current is null) return;

        foreach (var c in _current.Companies)
        {
            var i = Ui.AddRow(_companies, c.CompanyCode, c.CompanyName, $"{c.OwnershipRatio:0.##}%",
                c.ImportStatusName, c.AccountCount, c.TotalDebit, c.TotalCredit,
                c.ErrorMessage ?? (c.AccountCount > 0 && !c.IsBalanced ? "借方と貸方が一致していません" : ""));

            _companies.Rows[i].Cells["Status"].Style.ForeColor = c.ImportStatus switch
            {
                Codes.ImpDone => Ui.Accent,
                Codes.ImpFailed => Ui.Danger,
                _ => Ui.TextSub,
            };
            if (c.IsParent) _companies.Rows[i].Cells["Name"].Style.Font = Ui.FontBold;
        }

        foreach (var x in Session.Consolidation.ListInterco(_current.ConsolidationId))
        {
            var i = Ui.AddRow(_interco, x.TypeName, x.CompanyCode, x.CounterCompanyCode,
                x.ConsolAccountName ?? x.ConsolAccountCode, x.Amount, x.CounterAmount, x.Difference);
            if (x.NeedsCheck) _interco.Rows[i].Cells["Diff"].Style.ForeColor = Ui.Danger;
        }

        foreach (var e in Session.Consolidation.ListEliminations(_current.ConsolidationId))
        {
            var i = Ui.AddRow(_elims, e.ElimNo, e.TypeName, e.Description,
                e.TotalDebit, e.TotalCredit, e.IsAuto ? "自動" : "手入力");
            _elims.Rows[i].Tag = e.ElimId;
            if (!e.IsBalanced) _elims.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        foreach (DataGridViewRow row in _list.Rows)
            if (row.Tag is int t && t == _current.ConsolidationId)
                row.Cells["Companies"].Value = _current.Companies.Count;
    }

    private void CreatePackage()
    {
        using var f = new ConsolidationCreateForm(Session);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Consolidation.Create(
                Session.CurrentUser, f.FiscalYear, f.PeriodNo, f.EntryTitle, f.BaseDate)))
        {
            ReloadData();
        }
    }

    /// <summary>
    /// 各社の残高を取り込む。会社ごとに 1 シャードのジョブにして、
    /// この PC の空いている分だけ並行して処理する。
    /// 他の PC で同じジョブを開いていれば、そちらも一緒に処理する。
    /// </summary>
    private void ImportBalances()
    {
        if (_current is not { } c) { Ui.Warn(this, "連結パッケージを選んでください。"); return; }
        if (!c.IsEditable) { Ui.Warn(this, "確定済みの連結は取り込み直せません。"); return; }

        var targets = c.Companies
            .Where(x => x.ConsolidationScope != Codes.ConsolNone)
            .Select(x => (Key: x.CompanyCode, Label: x.CompanyName))
            .ToList();

        if (targets.Count == 0) { Ui.Warn(this, "取り込む会社がありません。"); return; }

        Run(() =>
        {
            var runner = new DistributedJobRunner(Session.Cluster)
            {
                Progress = (done, total, label) => UpdateProgress($"取込 {done}/{total} : {label}"),
            };

            var result = runner.CreateAndRun(
                Codes.JobConsolImport,
                $"{c.ConsolNo} 各社残高の取込",
                null, targets,
                shard => ShardOutcome.Rows(
                    Session.Consolidation.ImportOneCompany(c.ConsolidationId, shard.ShardKey)),
                Session.CurrentUser.LoginId);

            Session.Consolidation.FinishImport(Session.CurrentUser, c.ConsolidationId);
            UpdateProgress(result.Summary);

            if (!result.Success)
                throw new BusinessException("取り込めなかった会社があります。" +
                    Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        });

        ReloadData();
    }

    private void ExtractInterco()
    {
        if (_current is not { } c) { Ui.Warn(this, "連結パッケージを選んでください。"); return; }

        var targets = c.Companies
            .Where(x => x.ConsolidationScope != Codes.ConsolNone)
            .Select(x => (Key: x.CompanyCode, Label: x.CompanyName))
            .ToList();

        Run(() =>
        {
            var runner = new DistributedJobRunner(Session.Cluster)
            {
                Progress = (done, total, label) => UpdateProgress($"内部取引 {done}/{total} : {label}"),
            };

            var result = runner.CreateAndRun(
                Codes.JobConsolInterco,
                $"{c.ConsolNo} 内部取引の抽出",
                null, targets,
                shard => ShardOutcome.Rows(
                    Session.Consolidation.ExtractIntercoFor(c.ConsolidationId, shard.ShardKey)),
                Session.CurrentUser.LoginId);

            Session.Consolidation.MatchInterco(c.ConsolidationId);
            UpdateProgress(result.Summary);
        });

        ShowDetail();
    }

    private void GenerateAuto()
    {
        if (_current is not { } c) { Ui.Warn(this, "連結パッケージを選んでください。"); return; }

        if (!Ui.Confirm(this, "自動で作った消去仕訳を作り直します。\n手で入力した消去仕訳はそのまま残ります。"))
            return;

        var made = 0;
        if (TryRun(() => made = Session.Consolidation.GenerateAutoEliminations(Session.CurrentUser, c.ConsolidationId)))
        {
            // 作れなかったものは黙って飲み込まない。数だけ出すと、
            // 足りていないことに気づかないまま連結を締めてしまう。
            var warnings = Session.Consolidation.LastWarnings;
            var note = warnings.Count == 0
                ? ""
                : Environment.NewLine + Environment.NewLine + "作れなかったもの"
                  + Environment.NewLine + "  ・"
                  + string.Join(Environment.NewLine + "  ・", warnings);

            Ui.Info(this, $"消去仕訳を {made} 件作成しました。" + note);
            ReloadData();
        }
    }

    private void EditElimination(bool isNew = false)
    {
        if (_current is not { } c) { Ui.Warn(this, "連結パッケージを選んでください。"); return; }
        if (!c.IsEditable) { Ui.Warn(this, "確定済みの連結は変更できません。"); return; }

        ConsolElimination target;
        if (isNew)
        {
            target = new ConsolElimination { ConsolidationId = c.ConsolidationId };
        }
        else
        {
            if (_elims.CurrentRow?.Tag is not int elimId) { Ui.Warn(this, "消去仕訳を選んでください。"); return; }
            target = Session.Consolidation.ListEliminations(c.ConsolidationId)
                         .First(e => e.ElimId == elimId);
        }

        using var f = new ConsolEliminationForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Fix()
    {
        if (_current is not { } c) return;
        if (!Ui.Confirm(this, $"{c.ConsolNo} を確定します。確定後は変更できません。")) return;

        if (TryRun(() => Session.Consolidation.Fix(Session.CurrentUser, c.ConsolidationId)))
            ReloadData();
    }

    private void DeletePackage()
    {
        if (_current is not { } c) return;
        if (!Ui.Confirm(this, $"{c.ConsolNo} を削除します。取り込んだ残高と消去仕訳もすべて消えます。")) return;

        if (TryRun(() => Session.Consolidation.Delete(Session.CurrentUser, c.ConsolidationId)))
        {
            _current = null;
            ReloadData();
        }
    }

    private void UpdateProgress(string text)
    {
        if (_progress.InvokeRequired) _progress.BeginInvoke(() => _progress.Text = text);
        else _progress.Text = text;
    }
}

/// <summary>連結パッケージの新規作成。</summary>
public sealed class ConsolidationCreateForm : Form
{
    private readonly NumericUpDown _year = new() { Width = 100, Maximum = 2999, Minimum = 2000, Font = Ui.FontBase };
    private readonly ComboBox _period = Ui.Combo(160);
    private readonly TextBox _title = Ui.Text(360);
    private readonly DateTimePicker _base = Ui.DatePicker(150);

    public int FiscalYear => (int)_year.Value;
    public int PeriodNo => _period.SelectedIndex == 0 ? 13 : _period.SelectedIndex;
    public string EntryTitle => _title.Text.Trim();
    public DateTime BaseDate => _base.Value.Date;

    public ConsolidationCreateForm(Session session)
    {
        base.Text = "連結パッケージの新規作成";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 250);
        BackColor = Color.White;

        var y = 24;
        void Row(string caption, Control c)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(140, y);
            Controls.Add(c);
            y += c.Height + 14;
        }

        _period.Items.AddRange(new object[] { "通期 (年度末)", "第1期", "第2期", "第3期", "第4期",
            "第5期", "第6期", "第7期", "第8期", "第9期", "第10期", "第11期", "第12期" });
        _period.SelectedIndex = 0;

        _year.Value = session.CurrentFiscalYear;
        _base.Value = new DateTime(session.CurrentFiscalYear + 1, 3, 31);
        _title.Text = $"{session.CurrentFiscalYear}年度 連結決算";

        Row("会計年度", _year);
        Row("対象", _period);
        Row("件名", _title);
        Row("連結決算日", _base);

        var ok = Ui.PrimaryButton("作成", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_title.Text)) { Ui.Warn(this, "件名を入力してください。"); return; }
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}

/// <summary>消去仕訳の入力。</summary>
public sealed class ConsolEliminationForm : Form
{
    private readonly Session _session;
    private readonly ConsolElimination _elim;
    private readonly ComboBox _type = Ui.Combo(200);
    private readonly TextBox _desc = Ui.Text(420);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _balance = new() { Font = Ui.FontBold, AutoSize = true };
    private List<ConsolAccount> _accounts = new();

    public ConsolEliminationForm(Session session, ConsolElimination elim)
    {
        _session = session;
        _elim = elim;

        Text = elim.ElimId > 0 ? $"消去仕訳の編集 - No.{elim.ElimNo}" : "消去仕訳の追加";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(900, 520);
        BackColor = Color.White;

        var y = 20;
        var l1 = Ui.Caption("種類");
        l1.Location = new Point(20, y + 4);
        Controls.Add(l1);
        _type.Location = new Point(110, y);
        Controls.Add(_type);
        y += 38;

        var l2 = Ui.Caption("内容");
        l2.Location = new Point(20, y + 4);
        Controls.Add(l2);
        _desc.Location = new Point(110, y);
        Controls.Add(_desc);
        y += 40;

        _grid.Location = new Point(20, y);
        _grid.Size = new Size(860, 340);
        _grid.AllowUserToAddRows = true;
        _grid.ReadOnly = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;

        var drcr = new DataGridViewComboBoxColumn
        {
            Name = "DrCr", HeaderText = "貸借", Width = 70,
            DataSource = new[] { "借方", "貸方" },
            FlatStyle = FlatStyle.Flat,
        };
        var account = new DataGridViewComboBoxColumn
        {
            Name = "Account", HeaderText = "連結科目", Width = 260, FlatStyle = FlatStyle.Flat,
        };
        _grid.Columns.Add(drcr);
        _grid.Columns.Add(account);
        _grid.Columns.Add(Ui.MoneyCol("Amount", "金額", 150));
        _grid.Columns.Add(Ui.Col("Desc", "摘要", 300));
        _grid.Columns["Amount"]!.ReadOnly = false;
        _grid.CellValueChanged += (_, _) => UpdateBalance();
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        Controls.Add(_grid);

        _balance.Location = new Point(20, ClientSize.Height - 42);
        Controls.Add(_balance);

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) => Save();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        CancelButton = cancel;
        Load += (_, _) => Fill();
    }

    private static readonly (string Code, string Name)[] Types =
    {
        (Codes.ElimInterco, "内部取引高の消去"),
        (Codes.ElimReceivable, "内部債権債務の消去"),
        (Codes.ElimCapital, "投資と資本の消去"),
        (Codes.ElimUnrealized, "未実現利益の消去"),
        (Codes.ElimDividend, "受取配当金の消去"),
        (Codes.ElimOther, "その他"),
    };

    private void Fill()
    {
        _accounts = _session.Consolidation.ListAccounts();
        var items = _accounts.Select(a => $"{a.ConsolAccountCode} {a.ConsolAccountName}").ToArray();
        ((DataGridViewComboBoxColumn)_grid.Columns["Account"]!).DataSource = items;

        foreach (var (_, name) in Types) _type.Items.Add(name);
        var ti = Array.FindIndex(Types, t => t.Code == _elim.ElimType);
        _type.SelectedIndex = ti >= 0 ? ti : Types.Length - 1;

        _desc.Text = _elim.Description;

        foreach (var l in _elim.Lines)
        {
            var acc = _accounts.FirstOrDefault(a => a.ConsolAccountCode == l.ConsolAccountCode);
            Ui.AddRow(_grid, l.IsDebit ? "借方" : "貸方",
                acc is null ? null : $"{acc.ConsolAccountCode} {acc.ConsolAccountName}",
                l.Amount, l.Description);
        }

        UpdateBalance();
    }

    private void UpdateBalance()
    {
        decimal dr = 0, cr = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            if (!decimal.TryParse(row.Cells["Amount"].Value?.ToString(), out var amount)) continue;
            if ((row.Cells["DrCr"].Value as string) == "貸方") cr += amount; else dr += amount;
        }

        _balance.Text = $"借方 {dr:N0} / 貸方 {cr:N0}" + (dr == cr ? "  (一致)" : "  ★不一致");
        _balance.ForeColor = dr == cr && dr > 0 ? Ui.Accent : Ui.Danger;
    }

    private void Save()
    {
        try
        {
            _elim.ElimType = Types[Math.Max(0, _type.SelectedIndex)].Code;
            _elim.Description = _desc.Text.Trim();
            _elim.Lines.Clear();

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                var accText = row.Cells["Account"].Value as string;
                if (string.IsNullOrWhiteSpace(accText)) continue;
                if (!decimal.TryParse(row.Cells["Amount"].Value?.ToString(), out var amount) || amount <= 0) continue;

                _elim.Lines.Add(new ConsolElimLine
                {
                    DrCr = (row.Cells["DrCr"].Value as string) == "貸方" ? 'C' : 'D',
                    ConsolAccountCode = accText.Split(' ')[0],
                    Amount = amount,
                    Description = row.Cells["Desc"].Value?.ToString(),
                });
            }

            _session.Consolidation.SaveElimination(_session.CurrentUser, _elim);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (BusinessException ex)
        {
            Ui.Warn(this, ex.Message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
