using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// BI 画面の表示設定。
///
/// 「何を」「どの形で」「どの順で」「何枚」出すかを、この 1 画面で決める。
/// カードは指標ごとに 1 行あり、出す / 出さないをチェックで切り替える。
///
/// 保存するまでデータベースには触らない。
/// 「自分だけ」で保存すればその人の画面だけが変わり、
/// 「全社」で保存すると、自分用の設定を持たない人の画面が変わる。
/// </summary>
public sealed class BiLayoutForm : Form
{
    private readonly Session _session;

    private readonly ComboBox _saved = Ui.Combo(280);
    private readonly DataGridView _cards = new();

    private readonly NumericUpDown _columnCount = new()
    {
        Minimum = 1, Maximum = 3, Value = 2, Width = 56, Font = Ui.FontBase,
        TextAlign = HorizontalAlignment.Right,
    };

    private readonly NumericUpDown _cardHeight = new()
    {
        Minimum = 140, Maximum = 800, Increment = 10, Value = 260, Width = 72, Font = Ui.FontBase,
        TextAlign = HorizontalAlignment.Right,
    };

    private readonly TextBox _layoutName = Ui.Text(180);
    private readonly CheckBox _showKpi = new() { Text = "上に売上高と営業利益を出す", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _isDefault = new() { Text = "この設定を既定にする", Font = Ui.FontBase, AutoSize = true };
    private readonly RadioButton _scopeMine = new() { Text = "自分だけ", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly RadioButton _scopeAll = new() { Text = "全社", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _note = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private BiLayout _layout = new();
    private bool _loading;

    public BiLayoutForm(Session session)
    {
        _session = session;

        Text = "BI 画面の表示設定";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(940, 580);
        Size = new Size(1020, 640);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(16, 12, 16, 12);
        ShowInTaskbar = false;
        MinimizeBox = false;

        BuildCards();

        var card = Ui.Card("出すカード");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_cards);
        card.Controls.Add(BuildCardTools());

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(BuildTop());

        LoadSavedList();
        LoadLayout();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private Panel BuildTop()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Ui.Surface };

        var x = 0;
        void Add(Control c, int width, int top)
        {
            c.Location = new Point(x, top);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("設定"), 44, 13);
        _saved.SelectedIndexChanged += (_, _) => { if (!_loading) LoadLayout(); };
        Add(_saved, 300, 8);

        var reset = Ui.NormalButton("既定に戻す", 110);
        reset.Click += (_, _) => ResetToCatalog();
        Add(reset, 120, 6);

        x = 0;
        Add(Ui.Caption("横に並べる枚数"), 104, 47);
        Add(_columnCount, 70, 43);

        Add(Ui.Caption("カードの高さ"), 88, 47);
        Add(_cardHeight, 86, 43);

        Add(_showKpi, 210, 46);

        return panel;
    }

    private void BuildCards()
    {
        _cards.Dock = DockStyle.Fill;
        _cards.AllowUserToAddRows = false;
        _cards.AllowUserToDeleteRows = false;
        _cards.AllowUserToResizeRows = false;
        _cards.RowHeadersVisible = false;
        _cards.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _cards.MultiSelect = false;
        _cards.BackgroundColor = Color.White;
        _cards.BorderStyle = BorderStyle.None;
        _cards.EnableHeadersVisualStyles = false;
        _cards.ColumnHeadersDefaultCellStyle.BackColor = Ui.Surface;
        _cards.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _cards.RowTemplate.Height = 26;

        var visible = new DataGridViewCheckBoxColumn { Name = "Visible", HeaderText = "出す", Width = 44 };
        var metric = new DataGridViewTextBoxColumn { Name = "Metric", HeaderText = "指標", Width = 170, ReadOnly = true };
        var title = new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "見出し", Width = 160 };

        var kind = new DataGridViewComboBoxColumn
        {
            Name = "Kind", HeaderText = "表示形式", Width = 96,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        kind.Items.AddRange(ChartKinds.All.Select(ChartKinds.Name).Cast<object>().ToArray());

        var sort = new DataGridViewComboBoxColumn
        {
            Name = "Sort", HeaderText = "並び", Width = 84,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        sort.Items.AddRange(SortModes.All.Select(SortModes.Name).Cast<object>().ToArray());

        var top = new DataGridViewTextBoxColumn
        {
            Name = "TopN", HeaderText = "上位", Width = 52,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };
        var span = new DataGridViewTextBoxColumn
        {
            Name = "Span", HeaderText = "列数", Width = 52,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };
        var legend = new DataGridViewCheckBoxColumn { Name = "Legend", HeaderText = "凡例", Width = 48 };
        var value = new DataGridViewCheckBoxColumn { Name = "Value", HeaderText = "数字", Width = 48 };

        _cards.Columns.AddRange(visible, metric, title, kind, sort, top, span, legend, value);

        _cards.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_cards.IsCurrentCellDirty) _cards.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _cards.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateNote(); };
        _cards.DataError += (_, e) => e.ThrowException = false;

        /* その指標で出せない形を選ばせない。
           選択中の行に合わせて、コンボの中身を入れ替える */
        _cards.CellBeginEdit += (_, e) =>
        {
            if (e.RowIndex < 0 || _cards.Columns[e.ColumnIndex].Name != "Kind") return;

            var key = _cards.Rows[e.RowIndex].Tag as string ?? "";
            var allowed = BiMetricCatalog.Find(key)?.AllowedKinds ?? ChartKinds.All;

            var cell = (DataGridViewComboBoxCell)_cards.Rows[e.RowIndex].Cells[e.ColumnIndex];
            var current = cell.Value;
            cell.Items.Clear();
            cell.Items.AddRange(allowed.Select(ChartKinds.Name).Cast<object>().ToArray());
            if (current is not null && cell.Items.Contains(current)) cell.Value = current;
        };
    }

    private Panel BuildCardTools()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Color.White };

        var up = Ui.NormalButton("↑ 上へ", 84);
        up.Location = new Point(0, 6);
        up.Click += (_, _) => MoveRow(-1);

        var down = Ui.NormalButton("↓ 下へ", 84);
        down.Location = new Point(90, 6);
        down.Click += (_, _) => MoveRow(1);

        _note.Location = new Point(190, 13);

        panel.Controls.AddRange(new Control[] { up, down, _note });
        return panel;
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var x = 0;
        void Add(Control c, int width, int top)
        {
            c.Location = new Point(x, top);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("保存先"), 50, 18);
        Add(_scopeMine, 90, 16);
        Add(_scopeAll, 70, 16);
        Add(Ui.Caption("名前"), 40, 18);
        Add(_layoutName, 196, 14);
        Add(_isDefault, 180, 16);

        var save = Ui.PrimaryButton("保存して反映", 130);
        save.Location = new Point(x + 10, 12);
        panel.Controls.Add(save);
        save.Click += (_, _) => Save();

        var delete = Ui.NormalButton("削除", 80);
        delete.Location = new Point(x + 150, 12);
        delete.Click += (_, _) => Delete();
        panel.Controls.Add(delete);

        var close = Ui.NormalButton("閉じる", 90);
        close.Dock = DockStyle.Right;
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        panel.Controls.Add(close);

        CancelButton = close;
        return panel;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadSavedList()
    {
        _loading = true;
        _saved.Items.Clear();
        _saved.Items.Add("(新規に作る)");

        try
        {
            foreach (var l in _session.Layouts.ListBiLayouts(_session.CurrentUser.UserId))
                _saved.Items.Add(new LayoutItem(l));
        }
        catch (Exception)
        {
            /* 設定の表がまだ無い場合。既定だけで編集できるようにする */
        }

        _saved.SelectedIndex = _saved.Items.Count > 1 ? 1 : 0;
        _loading = false;
    }

    private void LoadLayout()
    {
        _layout = _saved.SelectedItem is LayoutItem item
            ? item.Layout.Clone()
            : new BiLayout { LayoutName = "既定", Cards = BiMetricCatalog.DefaultCards() };

        MergeWithCatalog(_layout);
        BindLayout();
    }

    /// <summary>
    /// 保存したあとに指標が増えていたら、隠した状態で行を足す。
    /// 無くなった指標の行は落とす (出しても描けない)。
    /// </summary>
    private static void MergeWithCatalog(BiLayout layout)
    {
        layout.Cards.RemoveAll(c => BiMetricCatalog.Find(c.MetricKey) is null);

        var no = layout.Cards.Count == 0 ? 0 : layout.Cards.Max(c => c.CardNo);
        var order = layout.Cards.Count == 0 ? 0 : layout.Cards.Max(c => c.DisplayOrder);

        foreach (var metric in BiMetricCatalog.All)
        {
            if (layout.Cards.Any(c => c.MetricKey == metric.Key)) continue;

            no++;
            order += 10;
            layout.Cards.Add(new BiLayoutCard
            {
                CardNo = no,
                MetricKey = metric.Key,
                ChartKind = metric.DefaultKind,
                DisplayOrder = order,
                IsVisible = false,
                ShowValue = metric.DefaultKind is ChartKinds.HorizontalBar or ChartKinds.Pie,
            });
        }
    }

    private void ResetToCatalog()
    {
        if (!Ui.Confirm(this, "画面の内容を既定の並びに戻します。よろしいですか?")) return;

        var keepId = _layout.LayoutId;
        var keepName = _layout.LayoutName;
        var keepOwner = _layout.OwnerUserId;

        _layout = new BiLayout
        {
            LayoutId = keepId,
            LayoutName = keepName,
            OwnerUserId = keepOwner,
            Cards = BiMetricCatalog.DefaultCards(),
        };
        MergeWithCatalog(_layout);
        BindLayout();
    }

    private void BindLayout()
    {
        _loading = true;

        _columnCount.Value = Math.Clamp(_layout.ColumnCount, 1, 3);
        _cardHeight.Value = Math.Clamp(_layout.CardHeight, 140, 800);
        _showKpi.Checked = _layout.ShowKpi;
        _isDefault.Checked = _layout.IsDefault;
        _layoutName.Text = _layout.LayoutName;

        if (_layout.LayoutId != 0)
        {
            _scopeMine.Checked = !_layout.IsCommon;
            _scopeAll.Checked = _layout.IsCommon;
        }

        _cards.Rows.Clear();
        foreach (var c in _layout.Cards.OrderBy(c => c.DisplayOrder).ThenBy(c => c.CardNo))
        {
            var metric = BiMetricCatalog.Find(c.MetricKey);

            var index = Ui.AddRow(_cards,
                c.IsVisible,
                metric?.Name ?? c.MetricKey,
                c.Title ?? "",
                ChartKinds.Name(c.ChartKind),
                SortModes.Name(c.SortMode),
                c.TopN == 0 ? "" : c.TopN.ToString(),
                c.ColumnSpan,
                c.ShowLegend,
                c.ShowValue);

            var row = _cards.Rows[index];
            row.Tag = c.MetricKey;

            /* その指標で効かない設定は、触れないようにして誤解を減らす */
            if (metric is not null)
            {
                row.Cells["TopN"].ReadOnly = !metric.SupportsTopN;
                row.Cells["Sort"].ReadOnly = !metric.SupportsSort;

                if (!metric.SupportsTopN) row.Cells["TopN"].Style.BackColor = Ui.Surface;
                if (!metric.SupportsSort) row.Cells["Sort"].Style.BackColor = Ui.Surface;

                row.Cells["Metric"].ToolTipText = metric.Description;
            }
        }

        _loading = false;
        UpdateNote();
    }

    /*================================================================
     * 画面の操作
     *==============================================================*/

    private void MoveRow(int delta)
    {
        if (_cards.CurrentRow is null) return;

        var from = _cards.CurrentRow.Index;
        var to = from + delta;
        if (to < 0 || to >= _cards.Rows.Count) return;

        for (var i = 0; i < _cards.Columns.Count; i++)
        {
            (_cards.Rows[from].Cells[i].Value, _cards.Rows[to].Cells[i].Value) =
                (_cards.Rows[to].Cells[i].Value, _cards.Rows[from].Cells[i].Value);
        }
        (_cards.Rows[from].Tag, _cards.Rows[to].Tag) = (_cards.Rows[to].Tag, _cards.Rows[from].Tag);

        /* 触れる / 触れないの印も一緒に動かす */
        RefreshRowState(_cards.Rows[from]);
        RefreshRowState(_cards.Rows[to]);

        _cards.CurrentCell = _cards.Rows[to].Cells[0];
    }

    private static void RefreshRowState(DataGridViewRow row)
    {
        var metric = BiMetricCatalog.Find(row.Tag as string ?? "");
        if (metric is null) return;

        row.Cells["TopN"].ReadOnly = !metric.SupportsTopN;
        row.Cells["Sort"].ReadOnly = !metric.SupportsSort;
        row.Cells["TopN"].Style.BackColor = metric.SupportsTopN ? Color.White : Ui.Surface;
        row.Cells["Sort"].Style.BackColor = metric.SupportsSort ? Color.White : Ui.Surface;
        row.Cells["Metric"].ToolTipText = metric.Description;
    }

    private void UpdateNote()
    {
        if (_loading) return;

        var count = _cards.Rows.Cast<DataGridViewRow>().Count(r => r.Cells["Visible"].Value is true);
        _note.Text = $"出すカード {count} 枚　横に {(int)_columnCount.Value} 枚ずつ並べます。";
    }

    /*================================================================
     * 画面 → 設定
     *==============================================================*/

    private BiLayout Collect()
    {
        var layout = _layout.Clone();
        layout.LayoutName = string.IsNullOrWhiteSpace(_layoutName.Text) ? "既定" : _layoutName.Text.Trim();
        layout.OwnerUserId = _scopeAll.Checked ? null : _session.CurrentUser.UserId;
        layout.ColumnCount = (int)_columnCount.Value;
        layout.CardHeight = (int)_cardHeight.Value;
        layout.ShowKpi = _showKpi.Checked;
        layout.IsDefault = _isDefault.Checked;

        layout.Cards.Clear();
        var no = 0;
        foreach (DataGridViewRow row in _cards.Rows)
        {
            no++;
            var key = row.Tag as string ?? "";
            var metric = BiMetricCatalog.Find(key);

            layout.Cards.Add(new BiLayoutCard
            {
                CardNo = no,
                MetricKey = key,
                Title = row.Cells["Title"].Value?.ToString(),
                ChartKind = NameToCode(row.Cells["Kind"].Value?.ToString(),
                    metric?.AllowedKinds ?? ChartKinds.All, ChartKinds.Name, metric?.DefaultKind ?? ChartKinds.Bar),
                SortMode = NameToCode(row.Cells["Sort"].Value?.ToString(),
                    SortModes.All, SortModes.Name, SortModes.None),
                TopN = ToInt(row.Cells["TopN"].Value, 0),
                ColumnSpan = Math.Clamp(ToInt(row.Cells["Span"].Value, 1), 1, (int)_columnCount.Value),
                ShowLegend = row.Cells["Legend"].Value is true,
                ShowValue = row.Cells["Value"].Value is true,
                DisplayOrder = no * 10,
                IsVisible = row.Cells["Visible"].Value is true,
            });
        }
        return layout;
    }

    private static string NameToCode(string? name, string[] codes, Func<string, string> nameOf, string fallback) =>
        codes.FirstOrDefault(c => nameOf(c) == name) ?? fallback;

    private static int ToInt(object? value, int fallback) =>
        int.TryParse(value?.ToString(), out var v) && v >= 0 ? v : fallback;

    /*================================================================
     * 保存・削除
     *==============================================================*/

    private void Save()
    {
        try
        {
            var layout = Collect();
            if (layout.LayoutId != 0 && layout.OwnerUserId != _layout.OwnerUserId) layout.LayoutId = 0;

            Ui.BusyResult(this, () => _session.Layouts.SaveBiLayout(layout, _session.CurrentUser));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Delete()
    {
        if (_layout.LayoutId == 0) { Ui.Warn(this, "まだ保存されていない設定です。"); return; }
        if (!Ui.Confirm(this, $"{_layout.LayoutName} を削除します。よろしいですか?")) return;

        try
        {
            _session.Layouts.DeleteBiLayout(_layout.LayoutId, _session.CurrentUser);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private sealed class LayoutItem
    {
        public LayoutItem(BiLayout layout) => Layout = layout;
        public BiLayout Layout { get; }
        public override string ToString() =>
            (Layout.IsCommon ? "全社" : "自分") + " : " + Layout.LayoutName
            + (Layout.IsDefault ? " (既定)" : "");
    }
}
