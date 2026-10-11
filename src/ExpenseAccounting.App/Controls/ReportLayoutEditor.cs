using ExpenseAccounting.App.Forms;
using ExpenseAccounting.App.Printing;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 帳票レイアウトの設定。
///
/// 左に列の一覧 (出す / 出さない・順・見出し・幅・寄せ・書式・合計)、
/// 右に用紙の設定を置く。どちらも画面の中だけで完結し、
/// 保存するまでデータベースには触らない。
///
/// この部品を、帳票の画面から開くダイアログ (ReportLayoutForm) と、
/// メニューの「帳票レイアウト設定」(ReportLayoutView) の両方で使う。
/// </summary>
public sealed class ReportLayoutEditor : UserControl
{
    private readonly Session _session;
    private readonly bool _reportFixed;

    private readonly ComboBox _report = Ui.Combo(260);
    private readonly ComboBox _saved = Ui.Combo(260);

    private readonly DataGridView _columns = new();

    /*--- 用紙 ---*/
    private readonly ComboBox _paper = Ui.Combo(140);
    private readonly ComboBox _orientation = Ui.Combo(140);
    private readonly NumericUpDown _marginTop = Spin(0, 60, 15);
    private readonly NumericUpDown _marginBottom = Spin(0, 60, 15);
    private readonly NumericUpDown _marginLeft = Spin(0, 60, 12);
    private readonly NumericUpDown _marginRight = Spin(0, 60, 12);
    private readonly NumericUpDown _fontSize = Spin(6, 20, 9);

    /* C# 版の不具合を修正: 幅 240 の入力欄を 126px の位置に置いていて、340px の列に収まらず右が切れていた。
       見出しの幅を 100px、入力欄を 200px にして収める */
    private readonly TextBox _title = Ui.Text(200);
    private readonly TextBox _headerText = Ui.Text(200);
    private readonly TextBox _footerText = Ui.Text(200);
    private readonly TextBox _layoutName = Ui.Text(160);

    private readonly CheckBox _showCompany = Check("会社名を出す");
    private readonly CheckBox _showPrintedAt = Check("出力した日時を出す");
    private readonly CheckBox _showPageNo = Check("ページ番号を出す");
    private readonly CheckBox _repeatHeader = Check("ページごとに見出しを繰り返す");
    private readonly CheckBox _zebra = Check("1 行おきに色を敷く");
    private readonly CheckBox _gridLines = Check("罫線を引く");
    private readonly CheckBox _totalRow = Check("最後に合計を出す");
    private readonly CheckBox _isDefault = Check("この帳票の既定にする");
    private readonly RadioButton _scopeMine = new() { Text = "自分だけ", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly RadioButton _scopeAll = new() { Text = "全社", Font = Ui.FontBase, AutoSize = true };

    private readonly Label _widthNote = new() { Font = Ui.FontBase, AutoSize = true };

    private ReportLayout _layout = new();

    private Panel? _columnTools;
    private Panel? _columnCard;
    private List<IReadOnlyList<RowWrap.Item>>? _toolGroups;

    /// <summary>
    /// 列の一覧の下のボタン行は、狭いと折り返す
    /// (C# 版の不具合を修正: 固定位置で、狭いと「幅を用紙に合わせる」と幅の説明が切れていた)。
    /// カードの Layout で、カードのいまの幅に合わせて並べ直す。
    /// </summary>
    private void WrapTools()
    {
        if (_columnTools is null || _columnCard is null || _toolGroups is null) return;
        var width = _columnCard.ClientSize.Width - _columnCard.Padding.Horizontal;
        if (width <= 0) return;
        var lines = RowWrap.Place(0, 6, width, 34, 0, _toolGroups);
        RowWrap.Height(_columnTools, 6 + lines * 34);
    }
    private bool _loading;

    public ReportLayoutEditor(Session session, string? fixedReportKey = null)
    {
        _session = session;
        _reportFixed = fixedReportKey is not null;

        Dock = DockStyle.Fill;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(0);

        BuildColumns();

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Ui.Surface, ColumnCount = 2, RowCount = 1,
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340f));

        split.Controls.Add(BuildColumnCard(), 0, 0);
        split.Controls.Add(BuildPaperCard(), 1, 0);

        Controls.Add(split);
        Controls.Add(BuildBottom());
        Controls.Add(BuildTop(fixedReportKey));

        LoadReports(fixedReportKey);
        LoadSavedList();
        LoadLayout();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private static NumericUpDown Spin(int min, int max, int value) => new()
    {
        Minimum = min, Maximum = max, Value = value, Width = 64, Font = Ui.FontBase,
        TextAlign = HorizontalAlignment.Right,
    };

    private static CheckBox Check(string text) =>
        new() { Text = text, Font = Ui.FontBase, AutoSize = true };

    private Panel BuildTop(string? fixedReportKey)
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Ui.Surface };

        var x = 0;
        void Add(Control c, int width, int top = 10)
        {
            c.Location = new Point(x, top);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("帳票"), 44, 15);
        _report.Enabled = fixedReportKey is null;
        _report.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            LoadSavedList();
            LoadLayout();
        };
        Add(_report, 280);

        Add(Ui.Caption("設定"), 44, 15);
        _saved.SelectedIndexChanged += (_, _) => { if (!_loading) LoadLayout(); };
        Add(_saved, 280);

        var reset = Ui.NormalButton("既定に戻す", 110);
        reset.Click += (_, _) => ResetToCatalog();
        Add(reset, 120, 8);

        return panel;
    }

    private void BuildColumns()
    {
        _columns.Dock = DockStyle.Fill;
        _columns.AllowUserToAddRows = false;
        _columns.AllowUserToDeleteRows = false;
        _columns.AllowUserToResizeRows = false;
        _columns.RowHeadersVisible = false;
        _columns.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _columns.MultiSelect = false;
        _columns.BackgroundColor = Color.White;
        _columns.BorderStyle = BorderStyle.None;
        _columns.EnableHeadersVisualStyles = false;
        _columns.ColumnHeadersDefaultCellStyle.BackColor = Ui.Surface;
        _columns.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _columns.RowTemplate.Height = 26;

        var visible = new DataGridViewCheckBoxColumn { Name = "Visible", HeaderText = "出す", Width = 44 };
        var key = new DataGridViewTextBoxColumn { Name = "Key", HeaderText = "列", Width = 120, ReadOnly = true };
        var caption = new DataGridViewTextBoxColumn { Name = "Caption", HeaderText = "見出し", Width = 150 };
        var width = new DataGridViewTextBoxColumn
        {
            Name = "Width", HeaderText = "幅 (mm)", Width = 74,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };
        var align = new DataGridViewComboBoxColumn
        {
            Name = "Align", HeaderText = "寄せ", Width = 70,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        align.Items.AddRange(ColumnAligns.All.Select(ColumnAligns.Name).Cast<object>().ToArray());

        var format = new DataGridViewComboBoxColumn
        {
            Name = "Format", HeaderText = "書式", Width = 76,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        format.Items.AddRange(ValueFormats.All.Select(ValueFormats.Name).Cast<object>().ToArray());

        var total = new DataGridViewCheckBoxColumn { Name = "Total", HeaderText = "合計", Width = 48 };

        _columns.Columns.AddRange(visible, key, caption, width, align, format, total);

        /* チェックは押した瞬間に反映させたい (フォーカスが外れるまで待たせない) */
        _columns.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_columns.IsCurrentCellDirty) _columns.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _columns.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateWidthNote(); };

        /* 見出しや幅の入力が落ちないよう、変な値は静かに戻す */
        _columns.DataError += (_, e) => e.ThrowException = false;
    }

    private Panel BuildColumnCard()
    {
        var card = Ui.Card("出力する列");
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 0, 12, 0);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Color.White };

        var up = Ui.NormalButton("↑ 上へ", 84);
        up.Location = new Point(0, 6);
        up.Click += (_, _) => MoveRow(-1);

        var down = Ui.NormalButton("↓ 下へ", 84);
        down.Location = new Point(90, 6);
        down.Click += (_, _) => MoveRow(1);

        var all = Ui.NormalButton("全部出す", 90);
        all.Location = new Point(186, 6);
        all.Click += (_, _) => SetAllVisible(true);

        var none = Ui.NormalButton("全部隠す", 90);
        none.Location = new Point(282, 6);
        none.Click += (_, _) => SetAllVisible(false);

        var fit = Ui.NormalButton("幅を用紙に合わせる", 150);
        fit.Location = new Point(378, 6);
        fit.Click += (_, _) => FitWidths();

        _widthNote.Location = new Point(536, 12);

        bottom.Controls.AddRange(new Control[] { up, down, all, none, fit, _widthNote });
        _columnTools = bottom;
        _columnCard = card;
        _toolGroups = new List<IReadOnlyList<RowWrap.Item>>
        {
            new RowWrap.Item[] { new(up, 90, 0), new(down, 96, 0), new(all, 96, 0), new(none, 96, 0) },
            new RowWrap.Item[] { new(fit, 158, 0) },
            new RowWrap.Item[] { new(_widthNote, 0, 6) },
        };
        card.Layout += (_, _) => WrapTools();
        _widthNote.SizeChanged += (_, _) => card.PerformLayout();

        card.Controls.Add(_columns);
        card.Controls.Add(bottom);
        return card;
    }

    private Panel BuildPaperCard()
    {
        var card = Ui.Card("用紙と見出し");
        card.Dock = DockStyle.Fill;
        card.AutoScroll = true;

        var y = 0;
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };

        void Row(string caption, Control control, int height = 30)
        {
            var label = Ui.Caption(caption);
            label.Location = new Point(0, y + 5);
            control.Location = new Point(100, y);
            panel.Controls.Add(label);
            panel.Controls.Add(control);
            y += height;
        }

        void Line(Control control, int height = 26)
        {
            control.Location = new Point(0, y);
            panel.Controls.Add(control);
            y += height;
        }

        _paper.Items.AddRange(PaperSize.All.Select(p => p.Name).Cast<object>().ToArray());
        _paper.SelectedIndexChanged += (_, _) => UpdateWidthNote();
        Row("用紙", _paper);

        _orientation.Items.AddRange(new object[] { "縦", "横" });
        _orientation.SelectedIndexChanged += (_, _) => UpdateWidthNote();
        Row("向き", _orientation);

        /* 余白 4 つは、上下を 1 段目・左右を 2 段目にして縦に 2 行で置く */
        var margins = new Panel { Width = 196, Height = 58, BackColor = Color.White };
        void Margin(string text, NumericUpDown spin, int x, int top)
        {
            var l = Ui.Caption(text);
            l.Location = new Point(x, top + 5);
            spin.Location = new Point(x + 22, top);
            spin.ValueChanged += (_, _) => UpdateWidthNote();
            margins.Controls.Add(l);
            margins.Controls.Add(spin);
        }
        Margin("上", _marginTop, 0, 0);
        Margin("下", _marginBottom, 100, 0);
        Margin("左", _marginLeft, 0, 30);
        Margin("右", _marginRight, 100, 30);
        Row("余白 (mm)", margins, 64);

        Row("文字 (pt)", _fontSize);
        Row("表題", _title);
        Row("見出しの文言", _headerText);
        Row("脚注", _footerText);

        y += 6;
        Line(_showCompany);
        Line(_showPrintedAt);
        Line(_showPageNo);
        Line(_repeatHeader);
        Line(_gridLines);
        Line(_zebra);
        Line(_totalRow);

        y += 10;
        var scope = new Panel { Width = 300, Height = 26, BackColor = Color.White };
        _scopeMine.Location = new Point(0, 4);
        _scopeAll.Location = new Point(110, 4);
        scope.Controls.AddRange(new Control[] { _scopeMine, _scopeAll });
        Row("保存先", scope, 32);

        Row("設定の名前", _layoutName);
        Line(_isDefault);

        card.Controls.Add(panel);
        return card;
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var preview = Ui.NormalButton("見本を印刷プレビュー", 170);
        preview.Click += (_, _) => PreviewSample();

        var delete = Ui.NormalButton("この設定を削除", 130);
        delete.Click += (_, _) => Delete();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, preview, delete });

        panel.Controls.Add(flow);
        return panel;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadReports(string? fixedReportKey)
    {
        _loading = true;
        _report.Items.Clear();
        foreach (var def in ReportCatalog.All) _report.Items.Add(new ReportItem(def));

        var index = fixedReportKey is null
            ? 0
            : Math.Max(0, ReportCatalog.All.ToList().FindIndex(d => d.Key == fixedReportKey));

        if (_report.Items.Count > 0) _report.SelectedIndex = index;
        _loading = false;
    }

    private string ReportKey => (_report.SelectedItem as ReportItem)?.Def.Key ?? "";

    private void LoadSavedList()
    {
        _loading = true;
        _saved.Items.Clear();
        _saved.Items.Add("(新規に作る)");

        try
        {
            foreach (var l in _session.Layouts.ListReportLayouts(ReportKey, _session.CurrentUser.UserId))
                _saved.Items.Add(new LayoutItem(l));
        }
        catch (Exception)
        {
            /* 設定の表がまだ無い場合。既定だけで編集できるようにする */
        }

        /* 保存済みがあれば、実際に使われるものを選んでおく */
        _saved.SelectedIndex = _saved.Items.Count > 1 ? 1 : 0;
        _loading = false;
    }

    private void LoadLayout()
    {
        _layout = _saved.SelectedItem is LayoutItem item
            ? LayoutService.MergeWithCatalog(item.Layout)
            : ReportCatalog.DefaultLayout(ReportKey);

        BindLayout();
    }

    private void ResetToCatalog()
    {
        if (!Ui.Confirm(this, "画面の内容を、この帳票の既定に戻します。よろしいですか?")) return;

        var keepId = _layout.LayoutId;
        var keepName = _layout.LayoutName;
        var keepOwner = _layout.OwnerUserId;

        _layout = ReportCatalog.DefaultLayout(ReportKey);
        _layout.LayoutId = keepId;
        _layout.LayoutName = keepName;
        _layout.OwnerUserId = keepOwner;

        BindLayout();
    }

    private void BindLayout()
    {
        _loading = true;

        _paper.SelectedIndex = Math.Max(0, Array.FindIndex(PaperSize.All, p => p.Code == _layout.PaperSize));
        _orientation.SelectedIndex = _layout.IsLandscape ? 1 : 0;
        _marginTop.Value = Clamp(_layout.MarginTopMm, _marginTop);
        _marginBottom.Value = Clamp(_layout.MarginBottomMm, _marginBottom);
        _marginLeft.Value = Clamp(_layout.MarginLeftMm, _marginLeft);
        _marginRight.Value = Clamp(_layout.MarginRightMm, _marginRight);
        _fontSize.Value = Clamp((int)_layout.FontSize, _fontSize);

        _title.Text = _layout.Title ?? "";
        _headerText.Text = _layout.HeaderText ?? "";
        _footerText.Text = _layout.FooterText ?? "";
        _layoutName.Text = _layout.LayoutName;

        _showCompany.Checked = _layout.ShowCompanyName;
        _showPrintedAt.Checked = _layout.ShowPrintedAt;
        _showPageNo.Checked = _layout.ShowPageNo;
        _repeatHeader.Checked = _layout.RepeatHeader;
        _zebra.Checked = _layout.ZebraStripe;
        _gridLines.Checked = _layout.GridLines;
        _totalRow.Checked = _layout.ShowTotalRow;
        _isDefault.Checked = _layout.IsDefault;

        if (_layout.LayoutId != 0)
        {
            _scopeMine.Checked = !_layout.IsCommon;
            _scopeAll.Checked = _layout.IsCommon;
        }

        _columns.Rows.Clear();
        foreach (var c in _layout.Columns.OrderBy(c => c.DisplayOrder).ThenBy(c => c.ColumnKey, StringComparer.Ordinal))
        {
            var index = Ui.AddRow(_columns,
                c.IsVisible, c.ColumnKey, c.EffectiveCaption, c.WidthMm,
                ColumnAligns.Name(c.Align), ValueFormats.Name(c.ValueFormat), c.IsTotal);

            _columns.Rows[index].Tag = c.ColumnKey;
        }

        _loading = false;
        UpdateWidthNote();
    }

    private static decimal Clamp(int value, NumericUpDown spin) =>
        Math.Clamp(value, (int)spin.Minimum, (int)spin.Maximum);

    /*================================================================
     * 画面の操作
     *==============================================================*/

    private void MoveRow(int delta)
    {
        if (_columns.CurrentRow is null) return;

        var from = _columns.CurrentRow.Index;
        var to = from + delta;
        if (to < 0 || to >= _columns.Rows.Count) return;

        /* 値だけを入れ替える。行そのものを動かすと、
           コンボ列の候補が抜け落ちることがある */
        for (var i = 0; i < _columns.Columns.Count; i++)
        {
            (_columns.Rows[from].Cells[i].Value, _columns.Rows[to].Cells[i].Value) =
                (_columns.Rows[to].Cells[i].Value, _columns.Rows[from].Cells[i].Value);
        }
        (_columns.Rows[from].Tag, _columns.Rows[to].Tag) = (_columns.Rows[to].Tag, _columns.Rows[from].Tag);

        _columns.CurrentCell = _columns.Rows[to].Cells[0];
    }

    private void SetAllVisible(bool visible)
    {
        foreach (DataGridViewRow row in _columns.Rows) row.Cells["Visible"].Value = visible;
        UpdateWidthNote();
    }

    /// <summary>出す列の幅を、用紙の内側にちょうど収まるよう同じ割合で伸縮させる。</summary>
    private void FitWidths()
    {
        var rows = _columns.Rows.Cast<DataGridViewRow>()
            .Where(r => r.Cells["Visible"].Value is true).ToList();

        if (rows.Count == 0) { Ui.Warn(this, "出す列がありません。"); return; }

        var total = rows.Sum(r => ToDecimal(r.Cells["Width"].Value, 25m));
        if (total <= 0) return;

        var body = (decimal)CurrentBodyWidthMm();
        var scale = body / total;

        foreach (var r in rows)
        {
            var w = Math.Round(ToDecimal(r.Cells["Width"].Value, 25m) * scale, 1);
            r.Cells["Width"].Value = Math.Clamp(w, 5m, 200m);
        }
        UpdateWidthNote();
    }

    private double CurrentBodyWidthMm()
    {
        var paper = PaperSize.All[Math.Max(0, _paper.SelectedIndex)];
        var landscape = _orientation.SelectedIndex == 1;
        var width = landscape ? paper.HeightMm : paper.WidthMm;
        return Math.Max(10, width - (double)_marginLeft.Value - (double)_marginRight.Value);
    }

    private void UpdateWidthNote()
    {
        if (_loading) return;

        var total = _columns.Rows.Cast<DataGridViewRow>()
            .Where(r => r.Cells["Visible"].Value is true)
            .Sum(r => ToDecimal(r.Cells["Width"].Value, 25m));

        var body = (decimal)Math.Round(CurrentBodyWidthMm(), 1);

        _widthNote.Text = $"列の幅の合計 {total:0.#} mm ／ 用紙の内側 {body:0.#} mm";
        _widthNote.ForeColor = total > body ? Ui.Danger : Ui.TextSub;

        if (total > body) _widthNote.Text += "　※ 縮めて刷られます";
    }

    private static decimal ToDecimal(object? value, decimal fallback) =>
        ReportTable.TryDecimal(value, out var v) ? v : fallback;

    /*================================================================
     * 画面 → レイアウト
     *==============================================================*/

    private ReportLayout Collect()
    {
        var layout = _layout.Clone();
        layout.ReportKey = ReportKey;
        layout.LayoutName = string.IsNullOrWhiteSpace(_layoutName.Text) ? "既定" : _layoutName.Text.Trim();
        layout.OwnerUserId = _scopeAll.Checked ? null : _session.CurrentUser.UserId;
        layout.Title = _title.Text.Trim();
        layout.PaperSize = PaperSize.All[Math.Max(0, _paper.SelectedIndex)].Code;
        layout.Orientation = _orientation.SelectedIndex == 1 ? "LANDSCAPE" : "PORTRAIT";
        layout.MarginTopMm = (int)_marginTop.Value;
        layout.MarginBottomMm = (int)_marginBottom.Value;
        layout.MarginLeftMm = (int)_marginLeft.Value;
        layout.MarginRightMm = (int)_marginRight.Value;
        layout.FontSize = _fontSize.Value;
        layout.HeaderText = _headerText.Text.Trim();
        layout.FooterText = _footerText.Text.Trim();
        layout.ShowCompanyName = _showCompany.Checked;
        layout.ShowPrintedAt = _showPrintedAt.Checked;
        layout.ShowPageNo = _showPageNo.Checked;
        layout.RepeatHeader = _repeatHeader.Checked;
        layout.ZebraStripe = _zebra.Checked;
        layout.GridLines = _gridLines.Checked;
        layout.ShowTotalRow = _totalRow.Checked;
        layout.IsDefault = _isDefault.Checked;

        layout.Columns.Clear();
        var order = 0;
        foreach (DataGridViewRow row in _columns.Rows)
        {
            order += 10;
            layout.Columns.Add(new ReportLayoutColumn
            {
                ColumnKey = row.Tag as string ?? row.Cells["Key"].Value?.ToString() ?? "",
                Caption = row.Cells["Caption"].Value?.ToString(),
                DisplayOrder = order,
                WidthMm = Math.Clamp(ToDecimal(row.Cells["Width"].Value, 25m), 5m, 200m),
                Align = NameToCode(row.Cells["Align"].Value?.ToString(), ColumnAligns.All, ColumnAligns.Name, ColumnAligns.Left),
                ValueFormat = NameToCode(row.Cells["Format"].Value?.ToString(), ValueFormats.All, ValueFormats.Name, ValueFormats.Text),
                IsVisible = row.Cells["Visible"].Value is true,
                IsTotal = row.Cells["Total"].Value is true,
            });
        }
        return layout;
    }

    private static string NameToCode(string? name, string[] codes, Func<string, string> nameOf, string fallback) =>
        codes.FirstOrDefault(c => nameOf(c) == name) ?? fallback;

    /*================================================================
     * 保存・削除・見本
     *==============================================================*/

    private void Save()
    {
        try
        {
            var layout = Collect();

            /* 保存先を変えたときは新しい行にする (自分用として写しを作る動きになる) */
            if (layout.LayoutId != 0 && layout.OwnerUserId != _layout.OwnerUserId) layout.LayoutId = 0;

            var id = Ui.BusyResult(this, () => _session.Layouts.SaveReportLayout(layout, _session.CurrentUser));

            Ui.Info(this, layout.OwnerUserId is null
                ? "全社の設定として保存しました。"
                : "自分の設定として保存しました。");

            LoadSavedList();
            for (var i = 1; i < _saved.Items.Count; i++)
            {
                if (_saved.Items[i] is LayoutItem li && li.Layout.LayoutId == id) { _saved.SelectedIndex = i; break; }
            }
            LoadLayout();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Delete()
    {
        if (_layout.LayoutId == 0)
        {
            Ui.Warn(this, "まだ保存されていない設定です。");
            return;
        }

        if (!Ui.Confirm(this, $"{_layout.LayoutName} を削除します。よろしいですか?")) return;

        try
        {
            _session.Layouts.DeleteReportLayout(_layout.LayoutId, _session.CurrentUser);
            LoadSavedList();
            LoadLayout();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>
    /// 見本で印刷プレビューを出す。
    /// 実データは画面によって違うので、ここでは形だけを見てもらう。
    /// </summary>
    private void PreviewSample()
    {
        ReportLayout layout;
        try
        {
            layout = Collect();
            if (!layout.Columns.Any(c => c.IsVisible)) { Ui.Warn(this, "出す列がありません。"); return; }
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        var table = new ReportTable
        {
            Title = string.IsNullOrWhiteSpace(layout.Title) ? ReportCatalog.NameOf(ReportKey) : layout.Title!,
            Subtitle = "見本 (実際のデータではありません)",
            Columns = layout.VisibleColumns,
        };

        for (var i = 1; i <= 24; i++)
        {
            var row = new object?[table.Columns.Count];
            for (var c = 0; c < table.Columns.Count; c++)
            {
                row[c] = table.Columns[c].ValueFormat switch
                {
                    ValueFormats.Money => 1_000_000m / i,
                    ValueFormats.Number => i * 3,
                    ValueFormats.Percent => 100m / i,
                    ValueFormats.Date => DateTime.Today.AddDays(-i),
                    _ => $"{table.Columns[c].EffectiveCaption} {i}",
                };
            }
            table.Rows.Add(row);
        }

        new ReportPrinter(table, layout, _session.CompanyName).ShowPreview(this);
    }

    /*================================================================
     * コンボの中身
     *==============================================================*/

    private sealed class ReportItem
    {
        public ReportItem(ReportDef def) => Def = def;
        public ReportDef Def { get; }
        public override string ToString() => $"{Def.Category} : {Def.Name}";
    }

    private sealed class LayoutItem
    {
        public LayoutItem(ReportLayout layout) => Layout = layout;
        public ReportLayout Layout { get; }
        public override string ToString() =>
            (Layout.IsCommon ? "全社" : "自分") + " : " + Layout.LayoutName
            + (Layout.IsDefault ? " (既定)" : "");
    }
}
