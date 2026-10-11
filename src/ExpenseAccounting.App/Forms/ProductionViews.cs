using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/*====================================================================
 * 生産計画
 *==================================================================*/

/// <summary>
/// 基準生産計画 (MPS)。何をいつまでに何個作るかを決める。
/// 確定すると、所要量計算と設備負荷の計算にかけられる。
/// </summary>
public sealed class ProductionPlanView : ViewBase
{
    private readonly DataGridView _list = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<ProductionPlan> _rows = new();
    private ProductionPlan? _current;
    private readonly Panel? _left;

    public ProductionPlanView(Session session) : base(session)
    {
        var header = Ui.PageHeader("生産計画",
            "いつまでに何をいくつ作るかを決めます。確定すると所要量計算と設備負荷の計算にかけられます。");

        _list.Columns.AddRange(
            Ui.Col("No", "計画番号", 130),
            Ui.Col("Title", "件名", 220),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Period", "期間", 190),
            Ui.Col("Bucket", "粒度", 70),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Qty", "計画数量", 100, rightAlign: true));
        _list.SelectionChanged += (_, _) => ShowDetail();
        _list.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };

        // 窓が狭いときは左の一覧を縮めて、右の明細が潰れないようにする (広いときは 920 のまま)
        var left = Ui.Card("生産計画");
        left.Dock = DockStyle.Left;
        left.Width = 920;
        left.Controls.Add(_list);
        _left = left;

        _lines.Columns.AddRange(
            Ui.Col("Product", "品目", 130),
            Ui.Col("Name", "品名", 220),
            Ui.Col("Due", "完成希望日", 110),
            Ui.Col("Qty", "計画数量", 100, rightAlign: true),
            Ui.Col("Unit", "単位", 60),
            Ui.Col("Type", "需要", 80),
            Ui.Col("Released", "手配済", 100, rightAlign: true),
            Ui.Col("Remain", "残り", 90, rightAlign: true));

        var right = Ui.Card("明細");
        right.Dock = DockStyle.Fill;
        right.Controls.Add(_lines);

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    /// <summary>窓が狭い・低いときだけ、カードの幅・高さを配分し直す (広いときは今までと同じ)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_left is not null) G5bLayout.FitWidth(this, _left, 920, 330);
        base.OnLayout(e);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };
        var l = Ui.Caption("状態");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);

        _status.Items.AddRange(new object[] { "すべて", "作成中", "確定", "完了" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        _status.Location = new Point(40, 10);
        panel.Controls.Add(_status);
        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var add = Ui.PrimaryButton("新規作成", 100);
        add.Click += (_, _) => Edit(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit();

        var fix = Ui.NormalButton("確定", 90);
        fix.Click += (_, _) => Fix();

        var load = Ui.NormalButton("設備負荷を計算", 130);
        load.Click += (_, _) => CalcLoad();

        var del = Ui.DangerButton("削除", 90);
        del.Click += (_, _) => Delete();

        var x = 0;
        foreach (var b in new[] { add, edit, fix, load, del })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        _summary.Location = new Point(x + 12, 14);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        var keep = _current?.PlanId;

        var status = _status.SelectedIndex switch
        {
            1 => Codes.PlanDraft,
            2 => Codes.PlanFixed,
            3 => Codes.PlanClosed,
            _ => null,
        };

        _rows = Session.Production.ListPlans(status);
        _list.Rows.Clear();

        foreach (var p in _rows)
        {
            var i = Ui.AddRow(_list, p.PlanNo, p.Title, p.DeptName ?? p.DeptCode,
                p.PeriodText, p.BucketName, p.StatusName, "");
            _list.Rows[i].Tag = p.PlanId;

            _list.Rows[i].Cells["Status"].Style.ForeColor = p.Status switch
            {
                Codes.PlanFixed => Ui.Accent,
                Codes.PlanClosed => Ui.TextSub,
                _ => Ui.TextMain,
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
        _summary.Text = $"生産計画 {_rows.Count} 件";
    }

    private void ShowDetail()
    {
        _current = _list.CurrentRow?.Tag is int id ? Session.Production.GetPlan(id) : null;
        _lines.Rows.Clear();
        if (_current is not { } p) return;

        foreach (var l in p.Lines)
        {
            var i = Ui.AddRow(_lines, l.ProductCode, l.ProductName ?? "",
                l.DueDate.ToString("yyyy/MM/dd"), l.PlanQty.ToString("N0"), l.UnitName ?? "",
                l.DemandTypeName, l.ReleasedQty.ToString("N0"), l.RemainingQty.ToString("N0"));

            if (l.IsFullyReleased) _lines.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            if (l.DueDate < DateTime.Today && !l.IsFullyReleased)
                _lines.Rows[i].Cells["Due"].Style.ForeColor = Ui.Danger;
        }

        foreach (DataGridViewRow row in _list.Rows)
            if (row.Tag is int t && t == p.PlanId)
                row.Cells["Qty"].Value = p.TotalQty.ToString("N0");
    }

    private void Edit(bool isNew = false)
    {
        ProductionPlan target;
        if (isNew)
        {
            target = new ProductionPlan
            {
                DeptCode = Session.CurrentUser.DeptCode,
                Title = $"{DateTime.Today:yyyy年M月} 生産計画",
                PlanFrom = DateTime.Today,
                PlanTo = DateTime.Today.AddDays(60),
            };
        }
        else
        {
            if (_current is not { } p) { Ui.Warn(this, "生産計画を選んでください。"); return; }
            target = p;
        }

        using var f = new ProductionPlanEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Fix()
    {
        if (_current is not { } p) { Ui.Warn(this, "生産計画を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{p.PlanNo} を確定します。確定すると所要量計算にかけられます。")) return;

        if (TryRun(() => Session.Production.FixPlan(Session.CurrentUser, p.PlanId))) ReloadData();
    }

    private void CalcLoad()
    {
        if (_current is not { } p) { Ui.Warn(this, "生産計画を選んでください。"); return; }

        var n = 0;
        if (TryRun(() => n = Session.Production.CalculateLoad(Session.CurrentUser, p.PlanId)))
        {
            Ui.Info(this, $"作業区ごとの負荷を {n} 行に展開しました。\n「設備負荷」の画面で確認してください。");
        }
    }

    private void Delete()
    {
        if (_current is not { } p) return;
        if (!Ui.Confirm(this, $"{p.PlanNo} を削除します。")) return;

        if (TryRun(() => Session.Production.DeletePlan(Session.CurrentUser, p.PlanId)))
        {
            _current = null;
            ReloadData();
        }
    }
}

/// <summary>生産計画の編集。</summary>
public sealed class ProductionPlanEditForm : Form
{
    private readonly Session _session;
    private readonly ProductionPlan _plan;

    private readonly TextBox _title = Ui.Text(360);
    private readonly CodePickerBox _dept = new() { Width = 220, PlaceholderText = "部門", AllowEmpty = false };
    private readonly DateTimePicker _from = Ui.DatePicker(140);
    private readonly DateTimePicker _to = Ui.DatePicker(140);
    private readonly ComboBox _bucket = Ui.Combo(120);
    private readonly DataGridView _grid = Ui.Grid();

    private List<Product> _products = new();

    public ProductionPlanEditForm(Session session, ProductionPlan plan)
    {
        _session = session;
        _plan = plan;

        Text = plan.PlanId > 0 ? $"生産計画 - {plan.PlanNo}" : "生産計画の新規作成";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(1040, 620);
        BackColor = Color.White;

        var top = new Panel { Dock = DockStyle.Top, Height = 110, BackColor = Color.White, Padding = new Padding(16, 12, 16, 8) };
        var y = 8;
        void Row(params (string Caption, Control Control)[] items)
        {
            var x = 16;
            foreach (var (caption, control) in items)
            {
                var l = Ui.Caption(caption);
                l.Location = new Point(x, y + 4);
                top.Controls.Add(l);
                x += 76;
                control.Location = new Point(x, y);
                top.Controls.Add(control);
                x += control.Width + 24;
            }
            y += 32;
        }

        _bucket.Items.AddRange(new object[] { "日次", "週次", "月次" });

        Row(("件名", _title), ("部門", _dept));
        Row(("期間", _from), ("〜", _to), ("粒度", _bucket));

        var card = Ui.Card("明細");
        card.Dock = DockStyle.Fill;

        _grid.AllowUserToAddRows = true;
        _grid.ReadOnly = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;

        var product = new DataGridViewComboBoxColumn
        {
            Name = "Product", HeaderText = "品目", Width = 300, FlatStyle = FlatStyle.Flat,
        };
        var demand = new DataGridViewComboBoxColumn
        {
            Name = "Demand", HeaderText = "需要区分", Width = 100, FlatStyle = FlatStyle.Flat,
            DataSource = new[] { "受注", "見込", "安全在庫" },
        };

        _grid.Columns.Add(product);
        _grid.Columns.Add(Ui.Col("Due", "完成希望日", 110));
        _grid.Columns.Add(Ui.Col("Qty", "計画数量", 100, rightAlign: true));
        _grid.Columns.Add(demand);
        _grid.Columns.Add(Ui.Col("Remarks", "備考", 300));
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(top);

        Load += (_, _) => Fill();
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(16, 10, 16, 10) };

        var delRow = Ui.NormalButton("行を削除", 100);
        delRow.Location = new Point(16, 12);
        delRow.Click += (_, _) =>
        {
            if (_grid.CurrentRow is { IsNewRow: false } row) _grid.Rows.Remove(row);
        };
        bottom.Controls.Add(delRow);

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 256, 12);
        ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += (_, _) => Save();
        bottom.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 140, 12);
        cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bottom.Controls.Add(cancel);

        CancelButton = cancel;
        return bottom;
    }

    private void Fill()
    {
        _dept.SetSource(_session.Master.ListDepartments().Select(CodeItem.From));
        _products = _session.Product.ListProducts();

        var items = _products.Select(p => $"{p.ProductCode}  {p.ProductName}").ToArray();
        ((DataGridViewComboBoxColumn)_grid.Columns["Product"]!).DataSource = items;

        _title.Text = _plan.Title;
        _dept.SelectByCode(_plan.DeptCode);
        _from.Value = _plan.PlanFrom;
        _to.Value = _plan.PlanTo;
        _bucket.SelectedIndex = _plan.Bucket switch
        {
            Codes.BucketDay => 0,
            Codes.BucketMonth => 2,
            _ => 1,
        };

        foreach (var l in _plan.Lines)
        {
            var p = _products.FirstOrDefault(x => x.ProductCode == l.ProductCode);
            Ui.AddRow(_grid, p is null ? null : $"{p.ProductCode}  {p.ProductName}",
                l.DueDate.ToString("yyyy/MM/dd"), l.PlanQty.ToString("0.##"),
                l.DemandTypeName, l.Remarks);
        }
    }

    private void Save()
    {
        try
        {
            _plan.Title = _title.Text.Trim();
            _plan.DeptCode = _dept.SelectedCode ?? "";
            _plan.PlanFrom = _from.Value.Date;
            _plan.PlanTo = _to.Value.Date;
            _plan.Bucket = _bucket.SelectedIndex switch
            {
                0 => Codes.BucketDay,
                2 => Codes.BucketMonth,
                _ => Codes.BucketWeek,
            };

            _plan.Lines.Clear();
            var no = 0;

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                var productText = row.Cells["Product"].Value as string;
                if (string.IsNullOrWhiteSpace(productText)) continue;
                if (!decimal.TryParse(row.Cells["Qty"].Value?.ToString(), out var qty) || qty <= 0) continue;
                if (!DateTime.TryParse(row.Cells["Due"].Value?.ToString(), out var due)) continue;

                no++;
                _plan.Lines.Add(new ProductionPlanLine
                {
                    LineNo = no,
                    ProductCode = productText.Split("  ")[0],
                    DueDate = due.Date,
                    PlanQty = qty,
                    DemandType = (row.Cells["Demand"].Value as string) switch
                    {
                        "受注" => Codes.DemandOrder,
                        "安全在庫" => Codes.DemandSafety,
                        _ => Codes.DemandForecast,
                    },
                    Remarks = row.Cells["Remarks"].Value?.ToString(),
                });
            }

            if (_plan.Lines.Count == 0) { Ui.Warn(this, "明細を 1 行以上入力してください。"); return; }

            _session.Production.SavePlan(_session.CurrentUser, _plan);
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
 * 所要量計算
 *==================================================================*/

/// <summary>
/// 所要量計算 (MRP)。部品表を展開し、在庫と入荷予定を引いて
/// 足りない分を製造・購買・外注へ振り分ける。
///
/// 品目が多いときは、品目をいくつかに分けて分散処理で流せる。
/// </summary>
public sealed class MrpView : ViewBase
{
    private readonly ComboBox _plan = Ui.Combo(320);
    private readonly DataGridView _runs = Ui.Grid();
    private readonly DataGridView _results = Ui.Grid();
    private readonly CheckBox _shortageOnly = new() { Text = "手配が要るものだけ", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly CheckBox _distributed = new() { Text = "分散処理で流す", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _progress = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false, Width = 420, Height = 18 };   // 500 だと最小の窓で右端からはみ出していた

    private List<ProductionPlan> _plans = new();
    private List<MrpRun> _runRows = new();
    private MrpRun? _current;

    public MrpView(Session session) : base(session)
    {
        var header = Ui.PageHeader("所要量計算",
            "部品表を展開して、足りない分を製造・購買・外注へ振り分けます。品目が多いときは分散処理で流せます。");

        _runs.Columns.AddRange(
            Ui.Col("No", "実行番号", 130),
            Ui.Col("Plan", "生産計画", 130),
            Ui.Col("At", "実行日時", 140),
            Ui.Col("By", "実行者", 100),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Products", "品目数", 80, rightAlign: true),
            Ui.Col("Shortage", "手配要", 80, rightAlign: true),
            Ui.Col("Elapsed", "所要", 90, rightAlign: true),
            Ui.Col("Job", "分散", 60));
        _runs.SelectionChanged += (_, _) => ShowResults();

        var top = Ui.Card("実行履歴");
        top.Dock = DockStyle.Top;
        top.Height = 210;
        top.Controls.Add(_runs);

        _results.Columns.AddRange(
            Ui.Col("Level", "階層", 60, rightAlign: true),
            Ui.Col("Product", "品目", 120),
            Ui.Col("Name", "品名", 220),
            Ui.Col("Due", "必要日", 100),
            Ui.Col("Gross", "総所要", 100, rightAlign: true),
            Ui.Col("OnHand", "在庫", 90, rightAlign: true),
            Ui.Col("Scheduled", "入荷予定", 90, rightAlign: true),
            Ui.Col("Safety", "安全在庫", 90, rightAlign: true),
            Ui.Col("Net", "正味所要", 100, rightAlign: true),
            Ui.Col("Order", "手配数量", 100, rightAlign: true),
            Ui.Col("Source", "手配区分", 90),
            Ui.Col("Start", "着手日", 100),
            Ui.Col("Partner", "手配先", 160),
            Ui.Col("Released", "手配", 70));

        var card = Ui.Card("計算結果");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_results);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(top);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l = Ui.Caption("生産計画");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);
        _plan.Location = new Point(64, 10);
        _plan.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_plan);

        _shortageOnly.CheckedChanged += (_, _) => ShowResults();
        _shortageOnly.Location = new Point(400, 14);
        panel.Controls.Add(_shortageOnly);

        _distributed.Location = new Point(550, 14);
        panel.Controls.Add(_distributed);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 70, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var run = Ui.PrimaryButton("所要量を計算", 130);
        run.Click += (_, _) => RunMrp();

        var release = Ui.NormalButton("製造ロットを起こす", 150);
        release.Click += (_, _) => ReleaseMake();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var x = 0;
        foreach (var b in new[] { run, release, csv })
        {
            b.Location = new Point(x, 4);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        _progress.Location = new Point(x + 12, 10);
        bottom.Controls.Add(_progress);

        _summary.Location = new Point(0, 42);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        if (_plan.Items.Count == 0)
        {
            _plans = Session.Production.ListPlans().Where(p => p.CanRunMrp || p.Status == Codes.PlanClosed).ToList();
            foreach (var p in _plans) _plan.Items.Add($"{p.PlanNo}  {p.Title}");
            if (_plans.Count > 0) _plan.SelectedIndex = 0;
        }

        var planId = _plan.SelectedIndex >= 0 && _plan.SelectedIndex < _plans.Count
            ? _plans[_plan.SelectedIndex].PlanId
            : (int?)null;

        _runRows = Session.Production.ListMrpRuns(planId);
        _runs.Rows.Clear();

        foreach (var r in _runRows)
        {
            var i = Ui.AddRow(_runs, r.RunNo, r.PlanNo ?? "", r.RunAt.ToString("yyyy/MM/dd HH:mm"),
                r.RunByName ?? "", r.Status == Codes.MrpDone ? "完了" : r.Status == Codes.MrpFailed ? "失敗" : "実行中",
                r.ProductCount, r.ShortageCount, r.ElapsedText, r.IsDistributed ? "あり" : "");
            _runs.Rows[i].Tag = r.MrpRunId;

            if (r.Status == Codes.MrpFailed) _runs.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            if (r.ShortageCount > 0) _runs.Rows[i].Cells["Shortage"].Style.ForeColor = Ui.Warning;
        }

        if (_runs.Rows.Count > 0) _runs.Rows[0].Selected = true;
        ShowResults();

        _summary.Text = _plans.Count == 0
            ? "確定した生産計画がありません。先に生産計画を作って確定してください。"
            : $"実行履歴 {_runRows.Count} 件";
    }

    private void ShowResults()
    {
        _current = _runs.CurrentRow?.Tag is int id ? Session.Production.GetMrpRun(id) : null;
        _results.Rows.Clear();
        if (_current is null) return;

        var rows = Session.Production.ListMrpResults(_current.MrpRunId, _shortageOnly.Checked);

        foreach (var r in rows)
        {
            var i = Ui.AddRow(_results, r.BomLevel, r.ProductCode, r.LevelIndent + (r.ProductName ?? ""),
                r.DueDate.ToString("yyyy/MM/dd"),
                r.GrossQty.ToString("N0"), r.OnHandQty.ToString("N0"), r.ScheduledQty.ToString("N0"),
                r.SafetyQty.ToString("N0"), r.NetQty.ToString("N0"), r.OrderQty.ToString("N0"),
                r.SourceTypeName, r.StartDate?.ToString("yyyy/MM/dd") ?? "",
                r.PartnerName ?? "", r.IsReleased ? "済" : "");

            if (r.IsLate)
            {
                _results.Rows[i].Cells["Start"].Style.ForeColor = Ui.Danger;
                _results.Rows[i].Cells["Start"].Style.Font = Ui.FontBold;
            }
            if (r.HasShortage) _results.Rows[i].Cells["Net"].Style.ForeColor = Ui.Warning;
            if (r.IsReleased) _results.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var late = rows.Count(r => r.IsLate);
        _summary.Text = $"{_current.RunNo} ／ {rows.Count} 行 ／ 手配が要るもの {_current.ShortageCount} 件" +
                        (late > 0 ? $" ／ 着手日が過ぎているもの {late} 件" : "") +
                        $" ／ 所要 {_current.ElapsedText}";
    }

    /// <summary>
    /// 所要量計算を実行する。
    /// 「分散処理で流す」に印を付けると、品目をいくつかに分けてシャードにし、
    /// この PC の空いている分だけ並行して処理する。
    /// </summary>
    private void RunMrp()
    {
        if (_plan.SelectedIndex < 0 || _plan.SelectedIndex >= _plans.Count)
        {
            Ui.Warn(this, "生産計画を選んでください。");
            return;
        }

        var plan = _plans[_plan.SelectedIndex];

        if (!_distributed.Checked)
        {
            if (TryRun(() => Session.Production.RunMrp(Session.CurrentUser, plan.PlanId)))
                ReloadData();
            return;
        }

        /*--- 分散処理 : 品目をまとめてシャードにする ---*/
        Run(() =>
        {
            var rule = Session.Cluster.GetShardRule(Codes.JobMrp);
            var size = Math.Max(1, rule?.MaxShardSize ?? 20);

            var products = Session.Production.GetPlan(plan.PlanId)!.Lines
                .Select(l => l.ProductCode).Distinct().ToList();

            var shards = products
                .Select((code, index) => (code, index))
                .GroupBy(x => x.index / size)
                .Select(g => (Key: string.Join(",", g.Select(x => x.code)),
                              Label: $"品目 {g.First().index + 1}〜{g.Last().index + 1}"))
                .ToList();

            var runner = new DistributedJobRunner(Session.Cluster)
            {
                Progress = (done, total, label) => UpdateProgress($"所要量計算 {done}/{total} : {label}"),
            };

            var result = runner.CreateAndRun(
                Codes.JobMrp, $"{plan.PlanNo} 所要量計算", null, shards,
                shard =>
                {
                    var codes = shard.ShardKey.Split(',', StringSplitOptions.RemoveEmptyEntries);
                    var run = Session.Production.RunMrp(Session.CurrentUser, plan.PlanId, shard.JobId, codes);
                    return ShardOutcome.Rows(run.Results.Count);
                },
                Session.CurrentUser.LoginId);

            UpdateProgress(result.Summary);
        });

        ReloadData();
    }

    private void ReleaseMake()
    {
        if (_current is not { } run) { Ui.Warn(this, "計算結果を選んでください。"); return; }

        var dept = Session.CurrentUser.DeptCode;
        if (!Ui.Confirm(this, "自社製造の手配が必要な品目について、製造ロットを起こします。\n" +
                              $"部門 : {dept}")) return;

        var n = 0;
        if (TryRun(() => n = Session.Production.ReleaseMakeOrders(Session.CurrentUser, run.MrpRunId, dept)))
        {
            Ui.Info(this, $"製造ロットを {n} 件作成しました。\n「製造ロット」の画面で確認してください。");
            ReloadData();
        }
    }

    private void Export()
    {
        if (_results.Rows.Count == 0) { Ui.Warn(this, "出力するデータがありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"所要量計算_{DateTime.Today:yyyyMMdd}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() => Ui.ExportGridToCsv(_results, dlg.FileName));
        Ui.Info(this, "CSV を出力しました。" + Environment.NewLine + dlg.FileName);
    }

    private void UpdateProgress(string text)
    {
        if (_progress.InvokeRequired) _progress.BeginInvoke(() => _progress.Text = text);
        else _progress.Text = text;
    }
}

/*====================================================================
 * 設備負荷
 *==================================================================*/

/// <summary>
/// 作業区ごとの能力と負荷の山積み。能力を超えた日が分かれば、
/// 計画を前後にずらす判断ができる。委託の作業区も同じ表に出す。
/// </summary>
public sealed class WorkcenterLoadView : ViewBase
{
    private readonly ComboBox _plan = Ui.Combo(320);
    private readonly DataGridView _summaryGrid = Ui.Grid();
    private readonly DataGridView _days = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<ProductionPlan> _plans = new();
    private List<WorkcenterLoadSummary> _rows = new();
    private readonly Panel? _left;
    private readonly Panel? _chartCard;

    public WorkcenterLoadView(Session session) : base(session)
    {
        var header = Ui.PageHeader("設備負荷",
            "生産計画を工順に展開して、作業区ごと・日ごとの必要時間を積みます。能力を超えた日は赤く出ます。");

        _summaryGrid.Columns.AddRange(
            Ui.Col("Code", "作業区", 120),
            Ui.Col("Name", "名称", 200),
            Ui.Col("Kind", "区分", 70),
            Ui.Col("Capacity", "能力 (h)", 100, rightAlign: true),
            Ui.Col("Load", "負荷 (h)", 100, rightAlign: true),
            Ui.Col("Rate", "平均負荷率", 100, rightAlign: true),
            Ui.Col("Over", "超過日数", 90, rightAlign: true));
        _summaryGrid.SelectionChanged += (_, _) => ShowDays();

        // 窓が狭いときは左の合計を縮めて、右の内訳が潰れないようにする (広いときは 800 のまま)
        var left = Ui.Card("作業区ごとの合計");
        left.Dock = DockStyle.Left;
        left.Width = 800;
        left.Controls.Add(_summaryGrid);
        _left = left;

        _days.Columns.AddRange(
            Ui.Col("Date", "日付", 110),
            Ui.Col("Capacity", "能力 (h)", 100, rightAlign: true),
            Ui.Col("Load", "負荷 (h)", 100, rightAlign: true),
            Ui.Col("Rate", "負荷率", 90, rightAlign: true),
            Ui.Col("Free", "空き (h)", 100, rightAlign: true),
            Ui.Col("Short", "不足 (h)", 100, rightAlign: true));

        var right = Ui.Card("日ごとの内訳");
        right.Dock = DockStyle.Fill;
        right.Controls.Add(_days);

        // 窓が低いときはグラフを縮めて、上の表が見えるようにする (高いときは 280 のまま)
        var chartCard = Ui.Card("負荷の山積み");
        chartCard.Dock = DockStyle.Bottom;
        chartCard.Height = 280;
        chartCard.Controls.Add(_chart);
        _chartCard = chartCard;

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(BuildBottom());
        Controls.Add(chartCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    /// <summary>窓が狭い・低いときだけ、カードの幅・高さを配分し直す (広いときは今までと同じ)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_left is not null) G5bLayout.FitWidth(this, _left, 800, 330);
        if (_chartCard is not null) G5bLayout.FitHeights(this, 170, new Control[] { _chartCard }, new[] { 280 });
        base.OnLayout(e);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };
        var l = Ui.Caption("生産計画");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);
        _plan.Location = new Point(64, 10);
        _plan.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_plan);
        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var calc = Ui.PrimaryButton("山積みを計算", 130);
        calc.Location = new Point(0, 6);
        calc.Click += (_, _) => Calculate();
        bottom.Controls.Add(calc);

        _summary.Location = new Point(150, 14);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        if (_plan.Items.Count == 0)
        {
            _plans = Session.Production.ListPlans();
            foreach (var p in _plans) _plan.Items.Add($"{p.PlanNo}  {p.Title}");
            if (_plans.Count > 0) _plan.SelectedIndex = 0;
        }

        if (_plan.SelectedIndex < 0 || _plan.SelectedIndex >= _plans.Count)
        {
            _summary.Text = "生産計画がありません。";
            return;
        }

        var plan = _plans[_plan.SelectedIndex];
        _rows = Session.Production.GetLoadSummary(plan.PlanId);
        _summaryGrid.Rows.Clear();

        foreach (var s in _rows)
        {
            var i = Ui.AddRow(_summaryGrid, s.WorkcenterCode, s.WorkcenterName, s.KindName,
                s.TotalCapacity.ToString("N1"), s.TotalLoad.ToString("N1"),
                $"{s.AverageRate:0.0}%", s.OverloadDays);
            _summaryGrid.Rows[i].Tag = s.WorkcenterCode;

            if (s.OverloadDays > 0)
            {
                _summaryGrid.Rows[i].Cells["Over"].Style.ForeColor = Ui.Danger;
                _summaryGrid.Rows[i].Cells["Over"].Style.Font = Ui.FontBold;
            }
            if (s.AverageRate > 100) _summaryGrid.Rows[i].Cells["Rate"].Style.ForeColor = Ui.Danger;
            else if (s.AverageRate < 40) _summaryGrid.Rows[i].Cells["Rate"].Style.ForeColor = Ui.TextSub;
        }

        if (_summaryGrid.Rows.Count > 0) _summaryGrid.Rows[0].Selected = true;
        ShowDays();

        var over = _rows.Sum(s => s.OverloadDays);
        _summary.Text = _rows.Count == 0
            ? "まだ山積みを計算していません。「山積みを計算」を押してください。"
            : $"作業区 {_rows.Count} か所 ／ 能力を超えた日 のべ {over} 日";
    }

    private void ShowDays()
    {
        _days.Rows.Clear();
        if (_summaryGrid.CurrentRow?.Tag is not string code) return;

        var s = _rows.FirstOrDefault(x => x.WorkcenterCode == code);
        if (s is null) return;

        foreach (var d in s.Days)
        {
            var i = Ui.AddRow(_days, d.LoadDate.ToString("yyyy/MM/dd (ddd)"),
                d.CapacityHours.ToString("N1"), d.LoadHours.ToString("N1"),
                $"{d.LoadRate:0.0}%", d.FreeHours.ToString("N1"), d.ShortHours.ToString("N1"));

            if (d.IsOverload) _days.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            else if (d.CapacityHours == 0) _days.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        _chart.Kind = ChartKind.Bar;
        _chart.Title = s.WorkcenterName;
        _chart.ValueSuffix = "h";   // 金額ではなく時間
        _chart.SetData(
            s.Days.Select(d => d.LoadDate.ToString("M/d")),
            new ChartSeries("能力", ChartPanel.PaletteAt(1), s.Days.Select(d => d.CapacityHours)),
            new ChartSeries("負荷", ChartPanel.PaletteAt(2), s.Days.Select(d => d.LoadHours)));
    }

    private void Calculate()
    {
        if (_plan.SelectedIndex < 0 || _plan.SelectedIndex >= _plans.Count)
        {
            Ui.Warn(this, "生産計画を選んでください。");
            return;
        }

        var plan = _plans[_plan.SelectedIndex];
        var n = 0;
        if (TryRun(() => n = Session.Production.CalculateLoad(Session.CurrentUser, plan.PlanId)))
        {
            Ui.Info(this, $"山積みを {n} 行に展開しました。");
            ReloadData();
        }
    }
}
