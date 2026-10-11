using System.Text;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 経営事項審査。完成工事高と技術職員を集計し、評点を試算する。
/// 工事経歴書などの提出用の資料も、ここから出す。
///
/// 評点の換算表は設定で持っているため、告示が改正されても
/// 表の数値を入れ替えるだけで済む。
/// </summary>
public sealed class KeishinView : ViewBase
{
    private readonly DataGridView _list = Ui.Grid();
    private readonly DataGridView _works = Ui.Grid();
    private readonly DataGridView _engineers = Ui.Grid();
    private readonly DataGridView _roster = Ui.Grid();
    private readonly DataGridView _projects = Ui.Grid();
    private readonly DataGridView _rules = Ui.Grid();
    // C# 版の不具合を修正: 評点は位置指定なし (0, 0) に幅 1200 で置いていたため、カードの見出し「評点」を覆っていた。
    // 注意書きも幅 1200 固定で、狭い窓では切れていた。どちらも入れ物いっぱいに置き、幅で折り返す。
    private readonly Label _scores = new() { Font = Ui.FontBase, AutoSize = false, Dock = DockStyle.Fill };
    private readonly Label _warning = new() { Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false, Dock = DockStyle.Fill };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Keishin> _rows = new();
    private Keishin? _current;

    public KeishinView(Session session) : base(session)
    {
        var header = Ui.PageHeader("経営事項審査",
            "完成工事高と技術職員を集計し、総合評定値 P を試算します。提出用の資料も出力できます。");

        _list.Columns.AddRange(
            Ui.Col("No", "申請番号", 130),
            Ui.Col("Base", "審査基準日", 110),
            Ui.Col("Year", "対象年度", 90),
            Ui.Col("Title", "件名", 200),
            Ui.Col("P", "総合評定値 P", 110, rightAlign: true),
            Ui.Col("Status", "状態", 80));
        _list.SelectionChanged += (_, _) => ShowDetail();

        var left = Ui.Card("経審の申請");
        left.Dock = DockStyle.Left;
        left.Width = 760;
        left.Controls.Add(_list);
        // 狭い窓では一覧の幅を半分までにして、右の内訳が潰れないようにする (右に 500 以上残る広い窓では今までと同じ 760)
        Layout += (_, _) =>
        {
            var inner = DisplayRectangle.Width;
            if (inner <= 0) return;
            var w = inner >= 1260 ? 760 : Math.Max(360, inner / 2);
            if (left.Width != w) left.Width = w;
        };

        /*--- 明細タブ ---*/
        _works.Columns.AddRange(
            Ui.Col("Type", "工事種別", 180),
            Ui.Col("Year", "年度", 70, rightAlign: true),
            Ui.MoneyCol("Public", "元請 (公共)", 130),
            Ui.MoneyCol("Private", "元請 (民間)", 130),
            Ui.MoneyCol("Sub", "下請", 130),
            Ui.MoneyCol("Total", "合計", 140),
            Ui.Col("Count", "件数", 60, rightAlign: true),
            Ui.Col("Manual", "入力", 60));

        _engineers.Columns.AddRange(
            Ui.Col("Type", "工事種別", 180),
            Ui.Col("Grade", "区分", 140),
            Ui.Col("Count", "人数", 70, rightAlign: true),
            Ui.Col("Unit", "1人あたり", 90, rightAlign: true),
            Ui.Col("Total", "点数", 90, rightAlign: true));

        _roster.Columns.AddRange(
            Ui.Col("Name", "氏名", 140),
            Ui.Col("Grade", "区分", 140),
            Ui.Col("Qual", "資格", 220),
            Ui.Col("Type1", "業種 (主)", 140),
            Ui.Col("Type2", "業種 (従)", 140),
            Ui.Col("Hire", "入社日", 100),
            Ui.Col("Age", "年齢", 60, rightAlign: true),
            Ui.Col("Cpd", "CPD", 70, rightAlign: true),
            Ui.Col("State", "状態", 80));
        _roster.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditEngineer(); };

        _projects.Columns.AddRange(
            Ui.Col("Code", "工事番号", 110),
            Ui.Col("Name", "工事名", 240),
            Ui.Col("Partner", "発注者", 160),
            Ui.Col("Type", "工事種別", 130),
            Ui.Col("Order", "元下", 60),
            Ui.Col("Public", "区分", 60),
            Ui.Col("Jv", "JV", 50),
            Ui.Col("Site", "現場", 180),
            Ui.Col("Start", "着工", 90),
            Ui.Col("End", "完成", 90),
            Ui.MoneyCol("Amount", "請負金額", 130),
            Ui.Col("Engineer", "配置技術者", 130),
            Ui.Col("Role", "区分", 100));

        _rules.Columns.AddRange(
            Ui.Col("Type", "区分", 110),
            Ui.Col("Key", "キー", 70),
            Ui.Col("Lower", "下限", 130, rightAlign: true),
            Ui.Col("Upper", "上限", 130, rightAlign: true),
            Ui.Col("Slope", "傾き", 120, rightAlign: true),
            Ui.Col("Intercept", "切片", 100, rightAlign: true),
            Ui.Col("Desc", "説明", 360));

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Ui.FontBase };
        tabs.TabPages.Add(Tab("完成工事高", _works));
        tabs.TabPages.Add(Tab("技術職員 (集計)", _engineers));
        tabs.TabPages.Add(Tab("技術職員名簿", _roster));
        tabs.TabPages.Add(Tab("工事経歴", _projects));
        tabs.TabPages.Add(Tab("評点の換算表", _rules));

        var right = Ui.Card("内訳");
        right.Dock = DockStyle.Fill;
        right.Controls.Add(tabs);

        var scoreCard = Ui.Card("評点");
        scoreCard.Dock = DockStyle.Bottom;
        scoreCard.Height = 120;
        scoreCard.Controls.Add(_scores);

        var warnPanel = new Panel { Dock = DockStyle.Bottom, Height = 36, BackColor = Ui.Surface };
        warnPanel.Controls.Add(_warning);

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(BuildBottom());
        Controls.Add(warnPanel);
        Controls.Add(scoreCard);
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
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 84, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var create = Ui.PrimaryButton("新規作成", 100);
        create.Click += (_, _) => Create();

        var collectWorks = Ui.NormalButton("完成工事高を集計", 140);
        collectWorks.Click += (_, _) => CollectWorks();

        var collectEng = Ui.NormalButton("技術職員を集計", 130);
        collectEng.Click += (_, _) => CollectEngineers();

        var calc = Ui.PrimaryButton("評点を試算", 110);
        calc.Click += (_, _) => Calculate();

        var addEng = Ui.NormalButton("技術者を追加", 120);
        addEng.Click += (_, _) => EditEngineer(isNew: true);

        var export = Ui.NormalButton("帳票を出力", 110);
        export.Click += (_, _) => ExportReports();

        var del = Ui.DangerButton("削除", 90);
        del.Click += (_, _) => Delete();

        var x = 0;
        foreach (var b in new[] { create, collectWorks, collectEng, calc, addEng, export, del })
        {
            b.Location = new Point(x, 4);
            bottom.Controls.Add(b);
            x += b.Width + 6;   // 以前は 8。最小幅 (890) でも「削除」まで収まるよう少し詰める
        }

        _summary.Location = new Point(0, 44);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        var keep = _current?.KeishinId;
        _rows = Session.Keishin.ListKeishin();
        _list.Rows.Clear();

        foreach (var k in _rows)
        {
            var i = Ui.AddRow(_list, k.KeishinNo, k.BaseDate.ToString("yyyy/MM/dd"),
                $"{k.FiscalYear}年度", k.Title,
                k.ScoreP == 0 ? "" : k.ScoreP.ToString("N0"), k.StatusName);
            _list.Rows[i].Tag = k.KeishinId;

            if (k.ScoreP > 0) _list.Rows[i].Cells["P"].Style.Font = Ui.FontBold;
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
        LoadRoster();
        LoadRules();

        var provisional = Session.Keishin.CountProvisionalRules();
        _warning.Text = provisional > 0
            ? $"評点の換算表に、告示の数値へ入れ替えていない行が {provisional} 件あります。" +
              "この画面で出る評点は仮の値です。申請の前に「評点の換算表」タブで最新の告示の数値へ置き換えてください。"
            : "";

        _summary.Text = $"経審の申請 {_rows.Count} 件 ／ 技術職員 {_roster.Rows.Count} 名";
    }

    private void ShowDetail()
    {
        _current = _list.CurrentRow?.Tag is int id ? Session.Keishin.Get(id) : null;

        _works.Rows.Clear();
        _engineers.Rows.Clear();
        _projects.Rows.Clear();
        _scores.Text = "";

        if (_current is not { } k) return;

        foreach (var w in k.Works)
        {
            Ui.AddRow(_works, w.ConstTypeName ?? w.ConstTypeCode, w.FiscalYear,
                w.PrimePublicAmount, w.PrimePrivateAmount, w.SubAmount, w.TotalAmount,
                w.ProjectCount, w.IsManual ? "手入力" : "自動");
        }

        foreach (var e in k.Engineers)
        {
            Ui.AddRow(_engineers, e.ConstTypeName ?? e.ConstTypeCode, e.GradeName,
                e.PersonCount, e.UnitPoint.ToString("0.#"), e.TotalPoint.ToString("0.#"));
        }

        foreach (var p in Session.Keishin.GetProjectHistory(k.FiscalYear))
        {
            Ui.AddRow(_projects, p.ProjectCode, p.ProjectName, p.PartnerName ?? "",
                p.ConstTypeName ?? "", p.OrderTypeName, p.PublicText, p.JvText,
                p.SiteAddress ?? "", p.StartDate?.ToString("yyyy/MM/dd") ?? "",
                p.ActualEndDate?.ToString("yyyy/MM/dd") ?? "", p.ContractAmount,
                p.ChiefEngineerName ?? "", p.EngineerRoleName);
        }

        RenderScores(k);
    }

    private void RenderScores(Keishin k)
    {
        if (k.ScoreP == 0)
        {
            _scores.Text = "まだ試算していません。完成工事高と技術職員を集計してから「評点を試算」を押してください。";
            _scores.ForeColor = Ui.TextSub;
            return;
        }

        _scores.Text =
            $"X1 完成工事高 {k.ScoreX1:N0}　(平均完成工事高 {k.TotalSales:N0} 円 / {k.AverageYears}年平均)" +
            $"　　X2 自己資本額・利益額 {k.ScoreX2:N0}" +
            Environment.NewLine +
            $"Y 経営状況 {k.ScoreY:N0} (A点 {k.AnalysisScoreA:0.##})　　" +
            $"Z 技術力 {k.ScoreZ:N0} (技術職員数値 {k.EngineerPoints:0.#} 点 / 元請完工高 {k.PrimeSales:N0} 円)　　" +
            $"W その他 {k.ScoreW:N0}" +
            Environment.NewLine +
            $"総合評定値 P = 0.25×X1 + 0.15×X2 + 0.20×Y + 0.25×Z + 0.15×W = {k.ScoreP:N0}";

        _scores.ForeColor = Ui.TextMain;
    }

    private void LoadRoster()
    {
        _roster.Rows.Clear();
        var baseDate = _current?.BaseDate ?? DateTime.Today;

        foreach (var e in Session.Keishin.ListEngineers(activeOnly: false))
        {
            var state = e.IsRetired ? "退職" : !e.IsActive ? "無効"
                      : e.IsEligibleAt(baseDate) ? "対象" : "在籍6か月未満";

            var i = Ui.AddRow(_roster, e.EngineerName, e.GradeName, e.QualificationName ?? "",
                e.ConstTypeName1 ?? "", e.ConstTypeName2 ?? "",
                e.HireDate?.ToString("yyyy/MM/dd") ?? "",
                e.AgeAt(baseDate)?.ToString() ?? "", e.CpdUnits.ToString("0.#"), state);

            _roster.Rows[i].Tag = e.EngineerId;
            if (state != "対象") _roster.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            if (e.IsYoungAt(baseDate)) _roster.Rows[i].Cells["Age"].Style.ForeColor = Ui.Accent;
        }
    }

    private void LoadRules()
    {
        if (_rules.Rows.Count > 0) return;

        foreach (var r in Session.Keishin.ListScoreRules())
        {
            var i = Ui.AddRow(_rules, r.RuleType, r.RuleKey ?? "",
                r.LowerBound.ToString("N0"), r.UpperBound?.ToString("N0") ?? "(上限なし)",
                r.Slope.ToString("0.########"), r.Intercept.ToString("0.##"), r.Description ?? "");

            if (r.IsProvisional) _rules.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
        }
    }

    private void Create()
    {
        var year = Session.CurrentFiscalYear;
        using var f = new KeishinCreateForm(year);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Keishin.Create(Session.CurrentUser, f.FiscalYear, f.BaseDate, f.Title2)))
            ReloadData();
    }

    private void CollectWorks()
    {
        if (_current is not { } k) { Ui.Warn(this, "経審の申請を選んでください。"); return; }

        var n = 0;
        if (TryRun(() => n = Session.Keishin.CollectWorks(Session.CurrentUser, k.KeishinId)))
        {
            Ui.Info(this, $"完成工事高を {n} 件集計しました。\n" +
                          "工事マスタの「工事種別」「元請/下請」「完成年度」が入っている工事だけが対象です。");
            ReloadData();
        }
    }

    private void CollectEngineers()
    {
        if (_current is not { } k) { Ui.Warn(this, "経審の申請を選んでください。"); return; }

        var n = 0;
        if (TryRun(() => n = Session.Keishin.CollectEngineers(Session.CurrentUser, k.KeishinId)))
        {
            Ui.Info(this, $"技術職員を {n} 区分に集計しました。");
            ReloadData();
        }
    }

    private void Calculate()
    {
        if (_current is not { } k) { Ui.Warn(this, "経審の申請を選んでください。"); return; }

        KeishinBreakdown? b = null;
        if (!TryRun(() => b = Session.Keishin.Calculate(Session.CurrentUser, k.KeishinId))) return;

        ReloadData();

        if (b is { Notes.Count: > 0 })
            Ui.Warn(this, string.Join(Environment.NewLine + Environment.NewLine, b.Notes), "試算しました");
    }

    private void EditEngineer(bool isNew = false)
    {
        Engineer target;
        if (isNew)
        {
            target = new Engineer();
        }
        else
        {
            if (_roster.CurrentRow?.Tag is not int id) { Ui.Warn(this, "技術者を選んでください。"); return; }
            target = Session.Keishin.GetEngineer(id)!;
        }

        using var f = new EngineerEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Delete()
    {
        if (_current is not { } k) return;
        if (!Ui.Confirm(this, $"{k.KeishinNo} を削除します。")) return;

        if (TryRun(() => Session.Keishin.Delete(Session.CurrentUser, k.KeishinId)))
        {
            _current = null;
            ReloadData();
        }
    }

    /// <summary>工事経歴書・工事施工金額・技術職員名簿を CSV で出す。</summary>
    private void ExportReports()
    {
        if (_current is not { } k) { Ui.Warn(this, "経審の申請を選んでください。"); return; }

        using var dlg = new FolderBrowserDialog { Description = "帳票の出力先フォルダを選んでください。" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var folder = dlg.SelectedPath;
        var stamp = DateTime.Today.ToString("yyyyMMdd");
        var files = new List<string>();

        Run(() =>
        {
            // 1. 工事経歴書 (様式第二号の元データ)
            var p1 = Path.Combine(folder, $"工事経歴書_{k.KeishinNo}_{stamp}.csv");
            Ui.ExportGridToCsv(_projects, p1);
            files.Add(p1);

            // 2. 直前3年の各事業年度における工事施工金額 (様式第三号の元データ)
            var p2 = Path.Combine(folder, $"工事施工金額_{k.KeishinNo}_{stamp}.csv");
            WriteWorkAmounts(p2, k);
            files.Add(p2);

            // 3. 技術職員名簿
            var p3 = Path.Combine(folder, $"技術職員名簿_{k.KeishinNo}_{stamp}.csv");
            Ui.ExportGridToCsv(_roster, p3);
            files.Add(p3);

            // 4. 評点の内訳
            var p4 = Path.Combine(folder, $"経審評点内訳_{k.KeishinNo}_{stamp}.csv");
            WriteScores(p4, k);
            files.Add(p4);
        });

        Ui.Info(this, "次のファイルを出力しました。" + Environment.NewLine +
                      string.Join(Environment.NewLine, files.Select(Path.GetFileName)) +
                      Environment.NewLine + Environment.NewLine +
                      "様式そのものではなく、様式に転記するための集計データです。");
    }

    private void WriteWorkAmounts(string path, Keishin k)
    {
        var sb = new StringBuilder();
        var years = k.TargetYears.ToList();

        sb.AppendLine("直前3年の各事業年度における工事施工金額");
        sb.AppendLine($"審査基準日,{k.BaseDate:yyyy/MM/dd}");
        sb.AppendLine();
        sb.Append("工事種別");
        foreach (var y in years) sb.Append($",{y}年度 元請(公共),{y}年度 元請(民間),{y}年度 下請,{y}年度 合計");
        sb.AppendLine();

        foreach (var type in k.Works.Select(w => (w.ConstTypeCode, w.ConstTypeName)).Distinct())
        {
            sb.Append(Csv(type.ConstTypeName ?? type.ConstTypeCode));
            foreach (var y in years)
            {
                var w = k.Works.FirstOrDefault(x => x.ConstTypeCode == type.ConstTypeCode && x.FiscalYear == y);
                sb.Append($",{w?.PrimePublicAmount ?? 0},{w?.PrimePrivateAmount ?? 0}," +
                          $"{w?.SubAmount ?? 0},{w?.TotalAmount ?? 0}");
            }
            sb.AppendLine();
        }

        sb.Append("合計");
        foreach (var y in years)
        {
            var target = k.Works.Where(w => w.FiscalYear == y).ToList();
            sb.Append($",{target.Sum(w => w.PrimePublicAmount)},{target.Sum(w => w.PrimePrivateAmount)}," +
                      $"{target.Sum(w => w.SubAmount)},{target.Sum(w => w.TotalAmount)}");
        }
        sb.AppendLine();

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private void WriteScores(string path, Keishin k)
    {
        var sb = new StringBuilder();
        sb.AppendLine("経営事項審査 評点の内訳 (試算)");
        sb.AppendLine($"申請番号,{k.KeishinNo}");
        sb.AppendLine($"審査基準日,{k.BaseDate:yyyy/MM/dd}");
        sb.AppendLine($"対象年度,{k.FiscalYear}年度");
        sb.AppendLine();
        sb.AppendLine("区分,内容,数値,評点,重み");
        sb.AppendLine($"X1,平均完成工事高,{k.TotalSales},{k.ScoreX1},0.25");
        sb.AppendLine($"X2,自己資本額,{k.EquityAmount},{k.ScoreX2},0.15");
        sb.AppendLine($"X2,平均利益額,{k.AverageProfit},,");
        sb.AppendLine($"Y,経営状況分析 A点,{k.AnalysisScoreA},{k.ScoreY},0.20");
        sb.AppendLine($"Z,技術職員数値,{k.EngineerPoints},{k.ScoreZ},0.25");
        sb.AppendLine($"Z,元請完成工事高,{k.PrimeSales},,");
        sb.AppendLine($"W,その他審査項目,,{k.ScoreW},0.15");
        sb.AppendLine($"P,総合評定値,,{k.ScoreP},");
        sb.AppendLine();
        sb.AppendLine("※ 評点の換算表が最新の告示と一致しているかを確認してから使用してください。");

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static string Csv(string s) =>
        s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

/// <summary>経審の新規作成。</summary>
public sealed class KeishinCreateForm : Form
{
    private readonly NumericUpDown _year = new() { Width = 100, Maximum = 2999, Minimum = 2000, Font = Ui.FontBase };
    private readonly DateTimePicker _base = Ui.DatePicker(150);
    private readonly TextBox _title = Ui.Text(360);

    public int FiscalYear => (int)_year.Value;
    public DateTime BaseDate => _base.Value.Date;
    public string Title2 => _title.Text.Trim();

    public KeishinCreateForm(int fiscalYear)
    {
        Text = "経営事項審査の新規作成";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 220);
        BackColor = Color.White;

        _year.Value = fiscalYear;
        _base.Value = new DateTime(fiscalYear + 1, 3, 31);
        _title.Text = $"{fiscalYear}年度 経営事項審査";

        var y = 24;
        void Row(string caption, Control c)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(150, y);
            Controls.Add(c);
            y += c.Height + 14;
        }

        Row("対象年度", _year);
        Row("審査基準日", _base);
        Row("件名", _title);

        var hint = new Label
        {
            Text = "審査基準日は、通常は直前の決算日です。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(150, y),
        };
        Controls.Add(hint);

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

/// <summary>技術職員の登録・編集。</summary>
public sealed class EngineerEditForm : Form
{
    private readonly Session _session;
    private readonly Engineer _engineer;

    private readonly TextBox _name = Ui.Text(220);
    private readonly TextBox _kana = Ui.Text(220);
    private readonly TextBox _empCode = Ui.Text(140);
    private readonly DateTimePicker _birth = Ui.DatePicker(140);
    private readonly CheckBox _hasBirth = new() { Text = "生年月日あり", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly DateTimePicker _hire = Ui.DatePicker(140);
    private readonly CheckBox _hasHire = new() { Text = "入社日あり", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly ComboBox _grade = Ui.Combo(220);
    private readonly TextBox _qual = Ui.Text(320);
    private readonly ComboBox _type1 = Ui.Combo(240);
    private readonly ComboBox _type2 = Ui.Combo(240);
    private readonly NumericUpDown _cpd = new() { Width = 100, DecimalPlaces = 1, Maximum = 999, Font = Ui.FontBase };
    private readonly CheckBox _retired = new() { Text = "退職", Font = Ui.FontBase, AutoSize = true };
    private readonly TextBox _remarks = Ui.Text(420);

    private List<ConstructionType> _types = new();

    private static readonly string[] Grades =
        { Codes.GradeL1, Codes.GradeL2, Codes.GradeL3, Codes.GradeL4, Codes.GradeL5, Codes.GradeL6 };

    public EngineerEditForm(Session session, Engineer engineer)
    {
        _session = session;
        _engineer = engineer;

        Text = engineer.EngineerId > 0 ? $"技術職員 - {engineer.EngineerName}" : "技術職員の追加";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(680, 520);
        BackColor = Color.White;

        var y = 20;
        void Row(string caption, params Control[] controls)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);

            var x = 150;
            foreach (var c in controls)
            {
                c.Location = new Point(x, c is CheckBox ? y + 4 : y);
                Controls.Add(c);
                x += c.Width + 12;
            }
            y += 34;
        }

        Row("氏名", _name);
        Row("カナ", _kana);
        Row("社員番号", _empCode);
        Row("生年月日", _birth, _hasBirth);
        Row("入社日", _hire, _hasHire);
        Row("区分", _grade);
        Row("資格", _qual);
        Row("業種 (主)", _type1);
        Row("業種 (従)", _type2);
        Row("CPD 単位", _cpd);
        Row("", _retired);
        Row("備考", _remarks);

        var hint = new Label
        {
            Text = "審査基準日に在籍が 6 か月を超えている人だけが評価の対象になります。" +
                   Environment.NewLine + "1 人につき評価できる業種は 2 つまでです。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
            Width = 500, Height = 36, Location = new Point(150, y + 4),
        };
        Controls.Add(hint);

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) => Save();
        Controls.Add(ok);

        var del = Ui.DangerButton("削除", 90);
        del.Location = new Point(24, ClientSize.Height - 48);
        del.Visible = engineer.EngineerId > 0;
        del.Click += (_, _) => Delete();
        Controls.Add(del);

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
        _types = _session.Keishin.ListConstructionTypes();

        foreach (var g in Grades) _grade.Items.Add(Codes.EngineerGradeName(g));
        _type1.Items.Add("(なし)");
        _type2.Items.Add("(なし)");
        foreach (var t in _types)
        {
            _type1.Items.Add(t.Display);
            _type2.Items.Add(t.Display);
        }

        _name.Text = _engineer.EngineerName;
        _kana.Text = _engineer.EngineerKana ?? "";
        _empCode.Text = _engineer.EmployeeCode ?? "";
        _hasBirth.Checked = _engineer.BirthDate is not null;
        if (_engineer.BirthDate is { } b) _birth.Value = b;
        _hasHire.Checked = _engineer.HireDate is not null;
        if (_engineer.HireDate is { } h) _hire.Value = h;
        _grade.SelectedIndex = Math.Max(0, Array.IndexOf(Grades, _engineer.GradeCode));
        _qual.Text = _engineer.QualificationName ?? "";
        _cpd.Value = Math.Clamp(_engineer.CpdUnits, 0, 999);
        _retired.Checked = _engineer.IsRetired;
        _remarks.Text = _engineer.Remarks ?? "";

        var i1 = _types.FindIndex(t => t.ConstTypeCode == _engineer.ConstTypeCode1);
        _type1.SelectedIndex = i1 >= 0 ? i1 + 1 : 0;
        var i2 = _types.FindIndex(t => t.ConstTypeCode == _engineer.ConstTypeCode2);
        _type2.SelectedIndex = i2 >= 0 ? i2 + 1 : 0;
    }

    private void Save()
    {
        try
        {
            _engineer.EngineerName = _name.Text.Trim();
            _engineer.EngineerKana = string.IsNullOrWhiteSpace(_kana.Text) ? null : _kana.Text.Trim();
            _engineer.EmployeeCode = string.IsNullOrWhiteSpace(_empCode.Text) ? null : _empCode.Text.Trim();
            _engineer.BirthDate = _hasBirth.Checked ? _birth.Value.Date : null;
            _engineer.HireDate = _hasHire.Checked ? _hire.Value.Date : null;
            _engineer.GradeCode = Grades[Math.Max(0, _grade.SelectedIndex)];
            _engineer.QualificationName = string.IsNullOrWhiteSpace(_qual.Text) ? null : _qual.Text.Trim();
            _engineer.ConstTypeCode1 = _type1.SelectedIndex > 0 ? _types[_type1.SelectedIndex - 1].ConstTypeCode : null;
            _engineer.ConstTypeCode2 = _type2.SelectedIndex > 0 ? _types[_type2.SelectedIndex - 1].ConstTypeCode : null;
            _engineer.CpdUnits = _cpd.Value;
            _engineer.IsRetired = _retired.Checked;
            _engineer.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

            _session.Keishin.SaveEngineer(_session.CurrentUser, _engineer);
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

    private void Delete()
    {
        if (!Ui.Confirm(this, $"{_engineer.EngineerName} を削除します。")) return;

        try
        {
            _session.Keishin.DeleteEngineer(_session.CurrentUser, _engineer.EngineerId);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (BusinessException ex)
        {
            Ui.Warn(this, ex.Message);
        }
    }
}
