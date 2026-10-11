using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 積算の一覧。確定した積算は、販売見積 (提出用) と工事実行予算 (原価の目標)
/// のどちらにも渡せる。
/// </summary>
public sealed class EstimateListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Estimate> _rows = new();

    public EstimateListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("積算",
            "内訳書を作って工事価格を求めます。確定すると、見積と実行予算へそのまま渡せます。");

        _grid.Columns.AddRange(
            Ui.Col("No", "積算番号", 130),
            Ui.Col("Date", "積算日", 100),
            Ui.Col("Title", "件名", 260),
            Ui.Col("Partner", "発注者", 160),
            Ui.Col("Type", "工事種別", 120),
            Ui.MoneyCol("Direct", "直接工事費", 130),
            Ui.MoneyCol("Net", "工事価格(税抜)", 140),
            Ui.MoneyCol("Total", "工事費(税込)", 140),
            Ui.Col("Margin", "予定粗利率", 110, rightAlign: true),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Link", "連携", 120));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };

        var card = Ui.Card("積算一覧");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };
        var x = 0;
        void Add(Control c, int width)
        {
            c.Location = new Point(x, 10);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("状態"), 40);
        _status.Items.AddRange(new object[] { "すべて", "作成中", "確定", "取消" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_status, 134);

        Add(Ui.Caption("積算日"), 52);
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(_from, 138);
        Add(Ui.Value("〜"), 22);
        _to.Value = DateTime.Today;
        Add(_to, 142);

        var keywordCaption = Ui.Caption("キーワード");
        Add(keywordCaption, 70);
        _keyword.PlaceholderText = "件名・積算番号";
        Add(_keyword, 190);

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        panel.Controls.Add(search);

        // 狭い窓では「キーワード」から後ろを 2 段目へ回す
        G6Layout.WrapRow(panel, new Control[] { keywordCaption, _keyword, search }, 0, 36);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var add = Ui.PrimaryButton("新規作成", 100);
        add.Click += (_, _) => Edit(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit();

        var copy = Ui.NormalButton("複写して新規", 120);
        copy.Click += (_, _) => Copy();

        var fix = Ui.NormalButton("確定", 90);
        fix.Click += (_, _) => Fix();

        var toQuote = Ui.NormalButton("見積へ", 100);
        toQuote.Click += (_, _) => ToSalesQuote();

        var toBudget = Ui.NormalButton("実行予算へ", 110);
        toBudget.Click += (_, _) => ToBudget();

        var del = Ui.DangerButton("削除", 90);
        del.Click += (_, _) => Delete();

        var x = 0;
        foreach (var b in new[] { add, edit, copy, fix, toQuote, toBudget, del })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        _summary.Location = new Point(x + 12, 14);
        bottom.Controls.Add(_summary);
        // 狭い窓では集計をボタンの下の段へ回す (幅は集計の文字が収まる大きさ)
        _summary.AutoSize = false;
        _summary.Size = new Size(360, 22);
        G6Layout.WrapRow(bottom, new Control[] { _summary }, 0, 30);
        return bottom;
    }

    public override void ReloadData()
    {
        var filter = new EstimateFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = _status.SelectedIndex switch
            {
                1 => Codes.EstDraft,
                2 => Codes.EstFixed,
                3 => Codes.EstCanceled,
                _ => null,
            },
            Keyword = _keyword.Text.Trim(),
        };

        _rows = Session.Estimates.Search(filter);
        _grid.Rows.Clear();

        foreach (var e in _rows)
        {
            var link = e.SalesQuotationId is not null && e.ProjectBudgetId is not null ? "見積・予算"
                     : e.SalesQuotationId is not null ? "見積"
                     : e.ProjectBudgetId is not null ? "予算" : "";

            var i = Ui.AddRow(_grid, e.EstimateNo, e.EstimateDate.ToString("yyyy/MM/dd"), e.Title,
                e.PartnerName ?? "", e.ConstTypeName ?? "", e.DirectCost, e.NetAmount, e.TotalAmount,
                $"{e.GrossMarginRate:0.0}%", e.StatusName, link);

            _grid.Rows[i].Tag = e.EstimateId;
            _grid.Rows[i].Cells["Status"].Style.ForeColor = e.Status switch
            {
                Codes.EstFixed => Ui.Accent,
                Codes.EstCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
            if (e.GrossMarginRate < 5m && e.NetAmount > 0)
                _grid.Rows[i].Cells["Margin"].Style.ForeColor = Ui.Danger;
        }

        _summary.Text = $"{_rows.Count} 件 ／ 工事価格の合計 {_rows.Sum(e => e.NetAmount):N0} 円";
    }

    private Estimate? Selected() =>
        _grid.CurrentRow?.Tag is int id ? _rows.FirstOrDefault(e => e.EstimateId == id) : null;

    private void Edit(bool isNew = false)
    {
        Estimate target;
        if (isNew)
        {
            var (ct, sm, ga) = Session.Estimates.DefaultRates();
            target = new Estimate
            {
                DeptCode = Session.CurrentUser.DeptCode,
                EstimateDate = DateTime.Today,
                CommonTempRate = ct,
                SiteMgmtRate = sm,
                GeneralAdminRate = ga,
                TaxCode = "T10",
            };
        }
        else
        {
            if (Selected() is not { } s) { Ui.Warn(this, "積算を選んでください。"); return; }
            target = Session.Estimates.Get(s.EstimateId)!;
        }

        using var f = new EstimateEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Copy()
    {
        if (Selected() is not { } s) { Ui.Warn(this, "複写する積算を選んでください。"); return; }

        var src = Session.Estimates.Get(s.EstimateId)!;
        var copy = new Estimate
        {
            ProjectId = null,
            PartnerCode = src.PartnerCode,
            DeptCode = src.DeptCode,
            Title = src.Title + " (複写)",
            ConstTypeCode = src.ConstTypeCode,
            SiteAddress = src.SiteAddress,
            EstimateDate = DateTime.Today,
            CommonTempRate = src.CommonTempRate,
            SiteMgmtRate = src.SiteMgmtRate,
            GeneralAdminRate = src.GeneralAdminRate,
            TaxCode = src.TaxCode,
            Remarks = src.Remarks,
            Lines = src.Lines.Select(l => new EstimateLine
            {
                ItemLevel = l.ItemLevel,
                CostItemCode = l.CostItemCode,
                CompositeCode = l.CompositeCode,
                PriceCode = l.PriceCode,
                ItemName = l.ItemName,
                Spec = l.Spec,
                CostType = l.CostType,
                UnitName = l.UnitName,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                Remarks = l.Remarks,
            }).ToList(),
        };

        using var f = new EstimateEditForm(Session, copy);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Fix()
    {
        if (Selected() is not { } s) { Ui.Warn(this, "積算を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{s.EstimateNo} を確定します。確定後は内容を変えられません。")) return;

        if (TryRun(() => Session.Estimates.Fix(Session.CurrentUser, s.EstimateId))) ReloadData();
    }

    /// <summary>積算から販売見積を作る。大科目ごとに 1 行にまとめて、原価の内訳は出さない。</summary>
    private void ToSalesQuote()
    {
        if (Selected() is not { } s) { Ui.Warn(this, "積算を選んでください。"); return; }
        if (s.Status != Codes.EstFixed) { Ui.Warn(this, "確定した積算だけ見積へ出せます。"); return; }
        if (string.IsNullOrWhiteSpace(s.PartnerCode))
        {
            Ui.Warn(this, "発注者が設定されていません。積算を編集して発注者を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{s.EstimateNo} から販売見積を作ります。\n" +
                              "明細は大科目ごとに 1 行へまとめます (原価の内訳は出しません)。")) return;

        var quoteId = 0;
        if (!TryRun(() =>
        {
            var quote = Session.Estimates.BuildSalesQuote(s.EstimateId);
            quoteId = Session.SalesQuote.Save(Session.CurrentUser, quote);
            Session.Estimates.LinkSalesQuote(Session.CurrentUser, s.EstimateId, quoteId);
        })) return;

        Ui.Info(this, $"販売見積を作成しました。\n「販売見積」の画面で内容を確認し、提出してください。");
        ReloadData();
    }

    /// <summary>積算から工事実行予算を作る。原価区分ごとにまとめる。</summary>
    private void ToBudget()
    {
        if (Selected() is not { } s) { Ui.Warn(this, "積算を選んでください。"); return; }
        if (s.Status != Codes.EstFixed) { Ui.Warn(this, "確定した積算だけ実行予算へ出せます。"); return; }
        if (s.ProjectId is null)
        {
            Ui.Warn(this, "工事が紐づいていません。積算を編集して工事を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{s.EstimateNo} から工事実行予算を作ります。")) return;

        var budgetId = 0;
        if (!TryRun(() =>
        {
            var lines = Session.Estimates.BuildBudgetLines(s.EstimateId);
            var budget = new ProjectBudget
            {
                ProjectId = s.ProjectId!.Value,
                Title = $"{s.EstimateNo} から作成",
                BudgetDate = DateTime.Today,
                Status = Codes.BudgetDraft,
                Lines = lines,
            };
            budgetId = Session.ProjectBudget.SaveBudget(Session.CurrentUser, budget);
            Session.Estimates.LinkProjectBudget(Session.CurrentUser, s.EstimateId, budgetId);
        })) return;

        Ui.Info(this, "工事実行予算を作成しました。\n「工事管理」の画面で確認し、確定してください。");
        ReloadData();
    }

    private void Delete()
    {
        if (Selected() is not { } s) { Ui.Warn(this, "積算を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{s.EstimateNo} を削除します。")) return;

        if (TryRun(() => Session.Estimates.Delete(Session.CurrentUser, s.EstimateId))) ReloadData();
    }
}

/// <summary>
/// 積算書の編集。明細は階層 (大科目 / 中科目 / 細目) を持ち、
/// 細目だけが金額を持つ。単価は単価マスタか複合単価から引ける。
/// </summary>
public sealed class EstimateEditForm : Form
{
    private readonly Session _session;
    private readonly Estimate _estimate;

    private readonly TextBox _title = Ui.Text(420);
    private readonly CodePickerBox _partner;
    private readonly CodePickerBox _dept;
    private readonly CodePickerBox _project;
    private readonly ComboBox _constType = Ui.Combo(220);
    private readonly TextBox _site = Ui.Text(420);
    private readonly DateTimePicker _date = Ui.DatePicker(150);
    private readonly NumericUpDown _ctRate = Rate();
    private readonly NumericUpDown _smRate = Rate();
    private readonly NumericUpDown _gaRate = Rate();
    private readonly NumericUpDown _quoted = new() { Width = 150, Maximum = 999999999999m, ThousandsSeparator = true, Font = Ui.FontNumber };
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _totals = new() { Font = Ui.FontBase, AutoSize = false, Width = 1100, Height = 56 };

    private List<ConstructionType> _types = new();
    private List<Project> _projects = new();

    /// <summary>
    /// 行が引いてきた元のコード (積算科目・複合単価・単価マスタ)。行の Tag に持たせる。
    /// C# 版の不具合を修正: Collect はこれらを引き継がず、保存すると複合単価コードなどが落ちていた。
    /// </summary>
    private sealed record LineCodes(string? CostItemCode, string? CompositeCode, string? PriceCode);

    private static NumericUpDown Rate() =>
        new() { Width = 90, DecimalPlaces = 2, Maximum = 100, Minimum = 0, Font = Ui.FontBase };

    public EstimateEditForm(Session session, Estimate estimate)
    {
        _session = session;
        _estimate = estimate;

        _partner = new CodePickerBox { Width = 280, PlaceholderText = "発注者" };
        _dept = new CodePickerBox { Width = 220, PlaceholderText = "部門", AllowEmpty = false };
        _project = new CodePickerBox { Width = 280, PlaceholderText = "工事 (任意)" };

        Text = estimate.EstimateId > 0 ? $"積算 - {estimate.EstimateNo}" : "積算の新規作成";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(1240, 760);
        BackColor = Color.White;
        MinimumSize = new Size(1100, 600);

        Controls.Add(BuildGrid());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeaderPanel());

        Load += (_, _) => Fill();
    }

    private Panel BuildHeaderPanel()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 210, BackColor = Color.White, Padding = new Padding(16, 12, 16, 8) };

        var y = 8;
        void Row(params (string Caption, Control Control, int Gap)[] items)
        {
            var x = 16;
            foreach (var (caption, control, gap) in items)
            {
                var l = Ui.Caption(caption);
                l.Location = new Point(x, y + 4);
                panel.Controls.Add(l);
                x += 84;
                control.Location = new Point(x, y);
                panel.Controls.Add(control);
                x += control.Width + gap;
            }
            y += 32;
        }

        Row(("件名", _title, 24), ("積算日", _date, 24));
        Row(("発注者", _partner, 24), ("部門", _dept, 24));
        Row(("工事", _project, 24), ("工事種別", _constType, 24));
        Row(("現場", _site, 24));
        Row(("共通仮設費%", _ctRate, 16), ("現場管理費%", _smRate, 16),
            ("一般管理費%", _gaRate, 16), ("提出金額", _quoted, 16));

        foreach (var c in new[] { _ctRate, _smRate, _gaRate })
            c.ValueChanged += (_, _) => Recalculate();
        _quoted.ValueChanged += (_, _) => Recalculate();

        var hint = new Label
        {
            Text = "提出金額は値引き後の税込金額です。0 のままなら値引きなしとして扱います。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(16, y + 4),
        };
        panel.Controls.Add(hint);

        return panel;
    }

    private Control BuildGrid()
    {
        var card = Ui.Card("内訳 (大科目 / 中科目 / 細目)");
        card.Dock = DockStyle.Fill;

        _grid.AllowUserToAddRows = true;
        _grid.ReadOnly = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;

        var level = new DataGridViewComboBoxColumn
        {
            Name = "Level", HeaderText = "階層", Width = 80, FlatStyle = FlatStyle.Flat,
            DataSource = new[] { "大科目", "中科目", "細目" },
        };
        var costType = new DataGridViewComboBoxColumn
        {
            Name = "CostType", HeaderText = "原価区分", Width = 90, FlatStyle = FlatStyle.Flat,
            DataSource = new[] { "材料費", "労務費", "外注費", "機械経費", "経費" },
        };

        _grid.Columns.Add(level);
        _grid.Columns.Add(Ui.Col("Name", "名称", 260));
        _grid.Columns.Add(Ui.Col("Spec", "規格", 180));
        _grid.Columns.Add(costType);
        _grid.Columns.Add(Ui.Col("Unit", "単位", 60));
        _grid.Columns.Add(Ui.Col("Qty", "数量", 90, rightAlign: true));
        _grid.Columns.Add(Ui.MoneyCol("Price", "単価", 110));
        _grid.Columns.Add(Ui.MoneyCol("Amount", "金額", 130));
        _grid.Columns.Add(Ui.Col("Remarks", "備考", 200));
        _grid.Columns["Amount"]!.ReadOnly = true;

        _grid.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) Recalculate(); };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        card.Controls.Add(_grid);
        return card;
    }

    private Panel BuildBottom()
    {
        // C# 版の不具合を修正: 下段の幅が既定 (200) のまま右寄せ (Anchor = Right) のボタンを置いていたため、
        // 下段が広がるとボタンが画面の外へ押し出され、「保存」「キャンセル」が見えなかった。最初から画面の幅にしておく。
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 124, Width = ClientSize.Width, BackColor = Ui.Surface, Padding = new Padding(16, 8, 16, 8) };

        _totals.Location = new Point(16, 8);
        bottom.Controls.Add(_totals);

        var fromPrice = Ui.NormalButton("単価マスタから", 130);
        fromPrice.Location = new Point(16, 72);
        fromPrice.Click += (_, _) => PickUnitPrice();
        bottom.Controls.Add(fromPrice);

        var fromComposite = Ui.NormalButton("複合単価から", 130);
        fromComposite.Location = new Point(154, 72);
        fromComposite.Click += (_, _) => PickComposite();
        bottom.Controls.Add(fromComposite);

        var delRow = Ui.NormalButton("行を削除", 100);
        delRow.Location = new Point(292, 72);
        delRow.Click += (_, _) =>
        {
            if (_grid.CurrentRow is { IsNewRow: false } row) _grid.Rows.Remove(row);
            Recalculate();
        };
        bottom.Controls.Add(delRow);

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 256, 72);
        ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += (_, _) => Save();
        bottom.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 140, 72);
        cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bottom.Controls.Add(cancel);

        CancelButton = cancel;
        return bottom;
    }

    private void Fill()
    {
        _partner.SetSource(_session.Master.ListPartners().Select(CodeItem.From));
        _dept.SetSource(_session.Master.ListDepartments().Select(CodeItem.From));

        _projects = _session.Projects.Search(new ProjectFilter());
        _project.SetSource(_projects.Select(p => new CodeItem(p.ProjectCode, p.ProjectName)));

        _types = _session.Keishin.ListConstructionTypes();
        _constType.Items.Add("(指定しない)");
        foreach (var t in _types) _constType.Items.Add(t.Display);

        _title.Text = _estimate.Title;
        _date.Value = _estimate.EstimateDate;
        _partner.SelectByCode(_estimate.PartnerCode);
        _dept.SelectByCode(_estimate.DeptCode);
        _project.SelectByCode(_estimate.ProjectCode);
        _site.Text = _estimate.SiteAddress ?? "";
        _ctRate.Value = Math.Clamp(_estimate.CommonTempRate, 0, 100);
        _smRate.Value = Math.Clamp(_estimate.SiteMgmtRate, 0, 100);
        _gaRate.Value = Math.Clamp(_estimate.GeneralAdminRate, 0, 100);
        _quoted.Value = Math.Clamp(_estimate.QuotedAmount, 0, _quoted.Maximum);

        var ti = _types.FindIndex(t => t.ConstTypeCode == _estimate.ConstTypeCode);
        _constType.SelectedIndex = ti >= 0 ? ti + 1 : 0;

        foreach (var l in _estimate.Lines.OrderBy(l => l.LineNo))
        {
            var i = Ui.AddRow(_grid,
                l.ItemLevel switch { 1 => "大科目", 2 => "中科目", _ => "細目" },
                l.ItemName, l.Spec, Codes.CostTypeName(l.CostType), l.UnitName,
                l.Quantity == 0 ? "" : l.Quantity.ToString("0.####"),
                l.UnitPrice == 0 ? null : l.UnitPrice, l.Amount, l.Remarks);
            _grid.Rows[i].Tag = new LineCodes(l.CostItemCode, l.CompositeCode, l.PriceCode);
        }

        Recalculate();
    }

    private static string CostTypeCodeOf(string? name) => name switch
    {
        "労務費" => Codes.CostLabor,
        "外注費" => Codes.CostSubcon,
        "機械経費" => Codes.CostMachine,
        "経費" => Codes.CostExpense,
        _ => Codes.CostMaterial,
    };

    private Estimate Collect()
    {
        var e = new Estimate
        {
            EstimateId = _estimate.EstimateId,
            EstimateNo = _estimate.EstimateNo,
            Status = _estimate.Status,
            Title = _title.Text.Trim(),
            EstimateDate = _date.Value.Date,
            PartnerCode = _partner.SelectedCode,
            DeptCode = _dept.SelectedCode ?? "",
            SiteAddress = string.IsNullOrWhiteSpace(_site.Text) ? null : _site.Text.Trim(),
            CommonTempRate = _ctRate.Value,
            SiteMgmtRate = _smRate.Value,
            GeneralAdminRate = _gaRate.Value,
            QuotedAmount = _quoted.Value,
            TaxCode = _estimate.TaxCode ?? "T10",
            Remarks = _estimate.Remarks,
        };

        if (_constType.SelectedIndex > 0 && _constType.SelectedIndex - 1 < _types.Count)
            e.ConstTypeCode = _types[_constType.SelectedIndex - 1].ConstTypeCode;

        if (_project.SelectedCode is { } projectCode)
            e.ProjectId = _projects.FirstOrDefault(p => p.ProjectCode == projectCode)?.ProjectId;

        var no = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            var name = row.Cells["Name"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(name)) continue;

            no++;
            decimal.TryParse(row.Cells["Qty"].Value?.ToString(), out var qty);
            decimal.TryParse(row.Cells["Price"].Value?.ToString(), out var price);

            e.Lines.Add(new EstimateLine
            {
                LineNo = no,
                ItemLevel = (row.Cells["Level"].Value as string) switch
                {
                    "大科目" => 1, "中科目" => 2, _ => 3,
                },
                ItemName = name.Trim(),
                Spec = row.Cells["Spec"].Value?.ToString(),
                CostType = CostTypeCodeOf(row.Cells["CostType"].Value as string),
                UnitName = row.Cells["Unit"].Value?.ToString(),
                Quantity = qty,
                UnitPrice = price,
                Remarks = row.Cells["Remarks"].Value?.ToString(),
                CostItemCode = (row.Tag as LineCodes)?.CostItemCode,
                CompositeCode = (row.Tag as LineCodes)?.CompositeCode,
                PriceCode = (row.Tag as LineCodes)?.PriceCode,
            });
        }

        return e;
    }

    private void Recalculate()
    {
        try
        {
            var e = Collect();
            e.Recalculate(0.10m);

            // 計算後の金額を画面へ戻す
            var i = 0;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (string.IsNullOrWhiteSpace(row.Cells["Name"].Value?.ToString())) continue;
                if (i < e.Lines.Count) row.Cells["Amount"].Value = e.Lines[i].Amount;
                i++;
            }

            _totals.Text =
                $"直接工事費 {e.DirectCost:N0}　(材料 {e.MaterialCost:N0} / 労務 {e.LaborCost:N0} / " +
                $"外注 {e.SubconCost:N0} / 機械 {e.MachineCost:N0} / 経費 {e.OtherCost:N0})" +
                Environment.NewLine +
                $"共通仮設費 {e.CommonTempCost:N0}　現場管理費 {e.SiteMgmtCost:N0}　" +
                $"工事原価 {e.ConstructionCost:N0}　一般管理費等 {e.GeneralAdminCost:N0}" +
                Environment.NewLine +
                $"工事価格 (税抜) {e.NetAmount:N0}　消費税 {e.TaxAmount:N0}　工事費 (税込) {e.TotalAmount:N0}" +
                (e.Discount > 0 ? $"　値引 {e.Discount:N0} → 提出 {e.SubmitAmount:N0}" : "") +
                $"　予定粗利率 {e.GrossMarginRate:0.0}%";

            _totals.ForeColor = e.GrossMarginRate < 5m && e.NetAmount > 0 ? Ui.Danger : Ui.TextMain;
        }
        catch (Exception)
        {
            /* 入力の途中は計算できないことがあるので無視する */
        }
    }

    private void PickUnitPrice()
    {
        using var f = new UnitPricePickerForm(_session);
        if (f.ShowDialog(this) != DialogResult.OK || f.Selected is not { } p) return;

        var i = Ui.AddRow(_grid, "細目", p.PriceName, p.Spec, p.CostTypeName, p.UnitName, "1", p.Price, p.Price, "");
        _grid.Rows[i].Tag = new LineCodes(null, null, p.PriceCode);
        Recalculate();
    }

    private void PickComposite()
    {
        using var f = new CompositePickerForm(_session);
        if (f.ShowDialog(this) != DialogResult.OK || f.Selected is not { } c) return;

        var line = _session.Estimates.ExpandComposite(c, 1m);
        var i = Ui.AddRow(_grid, "細目", line.ItemName, line.Spec, Codes.CostTypeName(line.CostType),
            line.UnitName, "1", line.UnitPrice, line.Amount, line.Remarks);
        _grid.Rows[i].Tag = new LineCodes(null, line.CompositeCode, null);
        Recalculate();
    }

    private void Save()
    {
        try
        {
            var e = Collect();
            if (string.IsNullOrWhiteSpace(e.Title)) { Ui.Warn(this, "件名を入力してください。"); return; }
            if (string.IsNullOrWhiteSpace(e.DeptCode)) { Ui.Warn(this, "部門を選んでください。"); return; }

            _session.Estimates.Save(_session.CurrentUser, e);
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

/// <summary>単価マスタから 1 件選ぶ。</summary>
public sealed class UnitPricePickerForm : Form
{
    private readonly Session _session;
    private readonly DataGridView _grid = Ui.Grid();
    private readonly TextBox _keyword = Ui.Text(240);
    private List<UnitPrice> _rows = new();

    public UnitPrice? Selected { get; private set; }

    public UnitPricePickerForm(Session session)
    {
        _session = session;

        Text = "単価マスタ";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(900, 520);
        BackColor = Color.White;

        _grid.Columns.AddRange(
            Ui.Col("Code", "コード", 120),
            Ui.Col("Name", "名称", 260),
            Ui.Col("Spec", "規格", 200),
            Ui.Col("Type", "原価区分", 90),
            Ui.Col("Unit", "単位", 60),
            Ui.MoneyCol("Price", "単価", 110),
            Ui.Col("Source", "出典", 150));
        _grid.Dock = DockStyle.Fill;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Choose(); };
        Controls.Add(_grid);

        var top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface, Padding = new Padding(10, 8, 10, 8) };
        _keyword.Location = new Point(10, 9);
        _keyword.PlaceholderText = "名称・コード・規格";
        top.Controls.Add(_keyword);

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(262, 8);
        search.Click += (_, _) => Load2();
        top.Controls.Add(search);
        Controls.Add(top);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(10) };
        var ok = Ui.PrimaryButton("選択", 110);
        ok.Location = new Point(ClientSize.Width - 246, 10);
        ok.Click += (_, _) => Choose();
        bottom.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 130, 10);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bottom.Controls.Add(cancel);
        Controls.Add(bottom);

        AcceptButton = search;
        CancelButton = cancel;
        Load += (_, _) => Load2();
    }

    private void Load2()
    {
        _rows = _session.Estimates.ListUnitPrices(_keyword.Text.Trim());
        _grid.Rows.Clear();
        foreach (var p in _rows)
        {
            var i = Ui.AddRow(_grid, p.PriceCode, p.PriceName, p.Spec ?? "", p.CostTypeName,
                p.UnitName, p.Price, p.SourceName ?? "");
            _grid.Rows[i].Tag = p.UnitPriceId;
        }
    }

    private void Choose()
    {
        if (_grid.CurrentRow?.Tag is not int id) return;
        Selected = _rows.FirstOrDefault(p => p.UnitPriceId == id);
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>複合単価 (歩掛) から 1 件選ぶ。内訳も見せる。</summary>
public sealed class CompositePickerForm : Form
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private List<CompositePrice> _rows = new();

    public CompositePrice? Selected { get; private set; }

    public CompositePickerForm(Session session)
    {
        Text = "複合単価 (歩掛)";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(940, 560);
        BackColor = Color.White;

        _grid.Columns.AddRange(
            Ui.Col("Code", "コード", 130),
            Ui.Col("Name", "名称", 240),
            Ui.Col("Spec", "規格", 160),
            Ui.Col("Unit", "単位", 60),
            Ui.MoneyCol("Material", "材料", 100),
            Ui.MoneyCol("Labor", "労務", 100),
            Ui.MoneyCol("Machine", "機械", 100),
            Ui.MoneyCol("Total", "合計単価", 120));
        _grid.Dock = DockStyle.Fill;
        _grid.SelectionChanged += (_, _) => ShowLines();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Choose(); };

        var top = Ui.Card("複合単価");
        top.Dock = DockStyle.Fill;
        top.Controls.Add(_grid);

        _lines.Columns.AddRange(
            Ui.Col("Name", "内訳", 240),
            Ui.Col("Type", "区分", 90),
            Ui.Col("Unit", "単位", 60),
            Ui.Col("Qty", "歩掛", 90, rightAlign: true),
            Ui.MoneyCol("Price", "単価", 110),
            Ui.MoneyCol("Amount", "金額", 110));
        _lines.Dock = DockStyle.Fill;

        var bottomCard = Ui.Card("内訳 (1 単位あたり)");
        bottomCard.Dock = DockStyle.Bottom;
        bottomCard.Height = 220;
        bottomCard.Controls.Add(_lines);

        Controls.Add(top);
        Controls.Add(bottomCard);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface };
        var ok = Ui.PrimaryButton("選択", 110);
        ok.Location = new Point(ClientSize.Width - 246, 10);
        ok.Click += (_, _) => Choose();
        bottom.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 130, 10);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bottom.Controls.Add(cancel);
        Controls.Add(bottom);

        CancelButton = cancel;

        Load += (_, _) =>
        {
            _rows = session.Estimates.ListComposites(withLines: true);
            foreach (var c in _rows)
            {
                var i = Ui.AddRow(_grid, c.CompositeCode, c.CompositeName, c.Spec ?? "", c.UnitName,
                    c.MaterialCost, c.LaborCost, c.MachineCost, c.TotalCost);
                _grid.Rows[i].Tag = c.CompositeId;
            }
            ShowLines();
        };
    }

    private void ShowLines()
    {
        _lines.Rows.Clear();
        if (_grid.CurrentRow?.Tag is not int id) return;

        var c = _rows.FirstOrDefault(x => x.CompositeId == id);
        if (c is null) return;

        foreach (var l in c.Lines)
            Ui.AddRow(_lines, l.ItemName, l.CostTypeName, l.UnitName ?? "",
                l.Quantity.ToString("0.####"), l.UnitPrice, l.Amount);
    }

    private void Choose()
    {
        if (_grid.CurrentRow?.Tag is not int id) return;
        Selected = _rows.FirstOrDefault(c => c.CompositeId == id);
        DialogResult = DialogResult.OK;
        Close();
    }
}
