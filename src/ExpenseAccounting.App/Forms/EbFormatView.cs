using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// EB データ形式設定。
///
/// 銀行ごとにファイルの並びが違うので、<b>位置と長さを画面から決められる</b>ようにする。
/// 既定として全銀 200 バイト固定長と、一般的な CSV の 2 つを入れてある。
/// </summary>
public sealed class EbFormatView : ViewBase
{
    private readonly DataGridView _formats = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<EbFormat> _rows = new();

    public EbFormatView(Session session) : base(session)
    {
        var header = Ui.PageHeader("EB データ形式設定",
            "銀行ごとのファイルの並び (固定長の位置・CSV の列) と、日付や入払区分の読み方を決めます。"
            + "ここで決めた形で、EB 入金取込がファイルを読みます。");

        _formats.Columns.AddRange(
            Ui.Col("FormatCode", "形式コード", 120),
            Ui.Col("FormatName", "形式名", 240),
            Ui.Col("FileFormat", "ファイルの形", 100),
            Ui.Col("Encoding", "文字コード", 110),
            Ui.Col("Unit", "桁の数え方", 90),
            Ui.Col("Fields", "項目数", 70, rightAlign: true),
            Ui.Col("DateFormat", "日付の書式", 110),
            // 50 だと見出しが折り返して切れるので、2 文字が 1 行で入る幅にする
            Ui.Col("IsDefault", "既定", 64),
            Ui.Col("IsActive", "使用", 64),
            Ui.Col("Description", "説明", 320));
        _formats.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_formats);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(header);
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var add = Ui.PrimaryButton("新規作成", 100);
        add.Click += (_, _) => Edit(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit();

        var copy = Ui.NormalButton("複製", 90);
        copy.Click += (_, _) => Copy();

        var del = Ui.NormalButton("削除", 90);
        del.Click += (_, _) => Delete();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { add, edit, copy, del });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 520, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        panel.Controls.Add(flow);
        panel.Controls.Add(right);
        return panel;
    }

    public override void ReloadData()
    {
        _rows = Ui.BusyResult(this, () => Session.EbImport.ListFormats(activeOnly: false));

        _formats.Rows.Clear();
        foreach (var f in _rows)
        {
            Ui.AddRow(_formats,
                f.FormatCode, f.FormatName,
                EbCodes.FileFormatName(f.FileFormat), f.FileEncoding,
                f.IsFixedLength ? EbCodes.LengthUnitName(f.LengthUnit) : "—",
                f.Fields.Count, f.DateFormat,
                f.IsDefault ? "○" : "", f.IsActive ? "○" : "",
                f.Description);
        }

        _summary.Text = $"{_rows.Count} 形式　既定 : "
                      + (_rows.FirstOrDefault(f => f.IsDefault)?.FormatName ?? "(未設定)");
    }

    private EbFormat? Selected =>
        _formats.CurrentRow is { Index: >= 0 } row && row.Index < _rows.Count ? _rows[row.Index] : null;

    private void Edit(bool isNew = false)
    {
        EbFormat format;

        if (isNew)
        {
            format = new EbFormat
            {
                FormatName = "新しい形式",
                Fields = new List<EbField>
                {
                    new() { RecordType = EbCodes.RecordData, FieldName = "勘定日", TargetField = EbCodes.ValueDate, DataType = EbCodes.TypeDate, ColumnIndex = 0, StartPos = 1, FieldLength = 8, DisplayOrder = 10 },
                    new() { RecordType = EbCodes.RecordData, FieldName = "取引金額", TargetField = EbCodes.Amount, DataType = EbCodes.TypeAmount, ColumnIndex = 1, StartPos = 9, FieldLength = 12, DisplayOrder = 20 },
                    new() { RecordType = EbCodes.RecordData, FieldName = "振込依頼人名", TargetField = EbCodes.PayerName, DataType = EbCodes.TypeKana, ColumnIndex = 2, StartPos = 21, FieldLength = 48, DisplayOrder = 30 },
                },
            };
        }
        else
        {
            var selected = Selected;
            if (selected is null) { Ui.Warn(this, "形式を選んでください。"); return; }

            format = selected.Clone();
        }

        using var form = new EbFormatEditForm(Session, format, isNew);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        ReloadData();
    }

    private void Copy()
    {
        var selected = Selected;
        if (selected is null) { Ui.Warn(this, "形式を選んでください。"); return; }

        var copy = selected.Clone();
        copy.FormatCode = "";
        copy.FormatName = selected.FormatName + " の写し";
        copy.IsDefault = false;

        using var form = new EbFormatEditForm(Session, copy, isNew: true);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        ReloadData();
    }

    private void Delete()
    {
        var selected = Selected;
        if (selected is null) { Ui.Warn(this, "形式を選んでください。"); return; }

        if (!Ui.Confirm(this, $"{selected.FormatName} を削除します。よろしいですか?")) return;

        try
        {
            Ui.Busy(this, () => Session.EbImport.DeleteFormat(Session.CurrentUser, selected.FormatCode));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}

/// <summary>
/// 取込形式 1 つの編集。
///
/// 上にファイルの読み方、下に項目の一覧を置く。
/// 固定長なら「開始位置 + 長さ」、CSV なら「列の位置」を入れる。
/// </summary>
public sealed class EbFormatEditForm : Form
{
    private readonly Session _session;
    private readonly EbFormat _format;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(160);
    private readonly TextBox _name = Ui.Text(280);
    private readonly TextBox _description = Ui.Text(520);
    private readonly ComboBox _fileFormat = Ui.Combo(140);
    private readonly ComboBox _encoding = Ui.Combo(140);
    private readonly ComboBox _lengthUnit = Ui.Combo(120);
    private readonly TextBox _delimiter = Ui.Text(60);
    private readonly CheckBox _hasHeaderLine = new() { Text = "見出し行がある", Font = Ui.FontBase, AutoSize = true };
    private readonly NumericUpDown _skip = Spin(0, 20);
    private readonly NumericUpDown _skipFooter = Spin(0, 20);

    private readonly NumericUpDown _recordPos = Spin(0, 500);
    private readonly NumericUpDown _recordLen = Spin(0, 10);
    private readonly TextBox _dataValue = Ui.Text(60);
    private readonly TextBox _headerValue = Ui.Text(60);

    private readonly TextBox _dateFormat = Ui.Text(120);
    private readonly NumericUpDown _pivot = Spin(0, 99);
    private readonly TextBox _depositValue = Ui.Text(60);
    private readonly TextBox _withdrawValue = Ui.Text(60);
    private readonly ComboBox _depositAccount = Ui.Combo(260);

    private readonly CheckBox _isDefault = new() { Text = "既定にする", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _isActive = new() { Text = "使用する", Font = Ui.FontBase, AutoSize = true, Checked = true };

    private readonly DataGridView _fields = new();
    private readonly Label _note = new() { Font = Ui.FontBase, AutoSize = true };

    public EbFormatEditForm(Session session, EbFormat format, bool isNew)
    {
        _session = session;
        _format = format;
        _isNew = isNew;

        Text = isNew ? "取込形式の新規作成" : $"取込形式の編集 - {format.FormatName}";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1080, 700);
        Size = new Size(1180, 760);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(16, 12, 16, 12);
        ShowInTaskbar = false;
        MinimizeBox = false;

        BuildFieldGrid();

        var card = Ui.Card("項目の割り付け");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_fields);
        card.Controls.Add(BuildFieldTools());

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(BuildSettings());

        LoadData();
    }

    private static NumericUpDown Spin(int min, int max) => new()
    {
        Minimum = min, Maximum = max, Width = 64, Font = Ui.FontBase,
        TextAlign = HorizontalAlignment.Right,
    };

    /*================================================================
     * 組み立て
     *==============================================================*/

    private Panel BuildSettings()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 176, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        var y = 10;

        void Put(string caption, Control control, int width, int captionWidth = 90)
        {
            var c = Ui.Caption(caption);
            c.Location = new Point(x, y + 5);
            control.Location = new Point(x + captionWidth, y);
            panel.Controls.Add(c);
            panel.Controls.Add(control);
            x += captionWidth + width + 16;
        }

        void NewLine(int height = 32) { x = 14; y += height; }

        /*--- 1 行目 ---*/
        _code.Enabled = _isNew;
        Put("形式コード", _code, 170);
        Put("形式名", _name, 290, 60);
        Put("説明", _description, 530, 50);

        /*--- 2 行目 ---*/
        NewLine();
        _fileFormat.Items.AddRange(EbCodes.FileFormats.Select(EbCodes.FileFormatName).Cast<object>().ToArray());
        _fileFormat.SelectedIndexChanged += (_, _) => UpdateEnabled();
        Put("ファイルの形", _fileFormat, 150);

        _encoding.Items.AddRange(new object[] { "SHIFT_JIS", "UTF-8" });
        Put("文字コード", _encoding, 150, 80);

        _lengthUnit.Items.AddRange(EbCodes.LengthUnits.Select(EbCodes.LengthUnitName).Cast<object>().ToArray());
        Put("桁の数え方", _lengthUnit, 130, 80);

        Put("区切り文字", _delimiter, 70, 80);

        _hasHeaderLine.Location = new Point(x, y + 4);
        panel.Controls.Add(_hasHeaderLine);
        x += 140;

        Put("読み飛ばし 先頭", _skip, 74, 106);
        Put("末尾", _skipFooter, 74, 40);

        /*--- 3 行目 : レコード区分 ---*/
        NewLine();
        Put("レコード区分 位置", _recordPos, 74, 116);
        Put("長さ", _recordLen, 74, 40);
        Put("明細の値", _dataValue, 70, 70);
        Put("ヘッダーの値", _headerValue, 70, 90);

        var recordNote = new Label
        {
            Text = "位置を 0 にすると、すべての行を明細として読みます。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(x, y + 5),
        };
        panel.Controls.Add(recordNote);

        /*--- 4 行目 : 値の読み方 ---*/
        NewLine();
        Put("日付の書式", _dateFormat, 130);
        Put("年2桁の基準", _pivot, 74, 90);
        Put("入金の値", _depositValue, 70, 70);
        Put("出金の値", _withdrawValue, 70, 70);
        Put("入金先の科目", _depositAccount, 270, 90);

        /*--- 5 行目 ---*/
        NewLine();
        _isDefault.Location = new Point(14, y + 4);
        _isActive.Location = new Point(140, y + 4);
        panel.Controls.AddRange(new Control[] { _isDefault, _isActive });

        _note.Location = new Point(260, y + 4);
        panel.Controls.Add(_note);

        return panel;
    }

    private void BuildFieldGrid()
    {
        _fields.Dock = DockStyle.Fill;
        _fields.AllowUserToAddRows = false;
        _fields.AllowUserToDeleteRows = false;
        _fields.AllowUserToResizeRows = false;
        _fields.RowHeadersVisible = false;
        _fields.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _fields.MultiSelect = false;
        _fields.BackColor = Color.White;
        _fields.BackgroundColor = Color.White;
        _fields.BorderStyle = BorderStyle.None;
        _fields.EnableHeadersVisualStyles = false;
        _fields.ColumnHeadersDefaultCellStyle.BackColor = Ui.Surface;
        _fields.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _fields.RowTemplate.Height = 26;

        var record = new DataGridViewComboBoxColumn
        {
            Name = "Record", HeaderText = "行", Width = 80,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        record.Items.AddRange(EbCodes.RecordTypes.Select(EbCodes.RecordTypeName).Cast<object>().ToArray());

        var name = new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "項目名", Width = 170 };

        var target = new DataGridViewComboBoxColumn
        {
            Name = "Target", HeaderText = "取り込み先", Width = 160,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        /* 行の種類で選べるものが変わるので、両方を入れておき、編集時に絞る */
        target.Items.AddRange(EbCodes.DataTargets.Concat(EbCodes.HeaderTargets)
            .Select(t => t.Name).Cast<object>().ToArray());

        var column = new DataGridViewTextBoxColumn
        {
            Name = "Column", HeaderText = "列 (0起点)", Width = 90,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };
        var start = new DataGridViewTextBoxColumn
        {
            Name = "Start", HeaderText = "開始位置", Width = 80,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };
        var length = new DataGridViewTextBoxColumn
        {
            Name = "Length", HeaderText = "長さ", Width = 70,
            DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
        };

        var type = new DataGridViewComboBoxColumn
        {
            Name = "Type", HeaderText = "型", Width = 80,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        type.Items.AddRange(EbCodes.DataTypes.Select(EbCodes.DataTypeName).Cast<object>().ToArray());

        var format = new DataGridViewTextBoxColumn { Name = "Format", HeaderText = "書式", Width = 110 };
        var required = new DataGridViewCheckBoxColumn { Name = "Required", HeaderText = "必須", Width = 50 };

        _fields.Columns.AddRange(record, name, target, column, start, length, type, format, required);

        _fields.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_fields.IsCurrentCellDirty) _fields.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _fields.DataError += (_, e) => e.ThrowException = false;
        _fields.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateNote(); };

        /* 行の種類に合わせて、取り込み先の候補を入れ替える */
        _fields.CellBeginEdit += (_, e) =>
        {
            if (e.RowIndex < 0 || _fields.Columns[e.ColumnIndex].Name != "Target") return;

            var row = _fields.Rows[e.RowIndex];
            var isHeader = row.Cells["Record"].Value?.ToString() == EbCodes.RecordTypeName(EbCodes.RecordHeader);
            var targets = EbCodes.TargetsFor(isHeader ? EbCodes.RecordHeader : EbCodes.RecordData);

            var cell = (DataGridViewComboBoxCell)row.Cells[e.ColumnIndex];
            var current = cell.Value;
            cell.Items.Clear();
            cell.Items.AddRange(targets.Select(t => t.Name).Cast<object>().ToArray());
            if (current is not null && cell.Items.Contains(current)) cell.Value = current;
        };
    }

    private Panel BuildFieldTools()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Color.White };

        var add = Ui.NormalButton("行を足す", 100);
        add.Location = new Point(0, 6);
        add.Click += (_, _) => AddField();

        var remove = Ui.NormalButton("行を消す", 100);
        remove.Location = new Point(106, 6);
        remove.Click += (_, _) => RemoveField();

        var up = Ui.NormalButton("↑ 上へ", 84);
        up.Location = new Point(212, 6);
        up.Click += (_, _) => MoveRow(-1);

        var down = Ui.NormalButton("↓ 下へ", 84);
        down.Location = new Point(302, 6);
        down.Click += (_, _) => MoveRow(1);

        var check = Ui.NormalButton("確かめる", 100);
        check.Location = new Point(400, 6);
        check.Click += (_, _) => Check();

        panel.Controls.AddRange(new Control[] { add, remove, up, down, check });
        return panel;
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Location = new Point(0, 12);
        save.Click += (_, _) => Save();

        var close = Ui.NormalButton("閉じる", 100);
        close.Location = new Point(110, 12);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        panel.Controls.AddRange(new Control[] { save, close });
        CancelButton = close;
        return panel;
    }

    /*================================================================
     * 読み込み・書き戻し
     *==============================================================*/

    private void LoadData()
    {
        _code.Text = _format.FormatCode;
        _name.Text = _format.FormatName;
        _description.Text = _format.Description ?? "";
        _fileFormat.SelectedIndex = Math.Max(0, Array.IndexOf(EbCodes.FileFormats, _format.FileFormat));
        _encoding.SelectedItem = _format.FileEncoding;
        if (_encoding.SelectedItem is null) _encoding.SelectedIndex = 0;
        _lengthUnit.SelectedIndex = Math.Max(0, Array.IndexOf(EbCodes.LengthUnits, _format.LengthUnit));
        _delimiter.Text = _format.Delimiter ?? "";
        _hasHeaderLine.Checked = _format.HasHeaderLine;
        _skip.Value = Math.Clamp(_format.SkipLines, 0, 20);
        _skipFooter.Value = Math.Clamp(_format.SkipFooterLines, 0, 20);

        _recordPos.Value = Math.Clamp(_format.RecordTypePos ?? 0, 0, 500);
        _recordLen.Value = Math.Clamp(_format.RecordTypeLen ?? 0, 0, 10);
        _dataValue.Text = _format.DataRecordValue ?? "";
        _headerValue.Text = _format.HeaderRecordValue ?? "";

        _dateFormat.Text = _format.DateFormat;
        _pivot.Value = Math.Clamp(_format.CenturyPivot, 0, 99);
        _depositValue.Text = _format.DepositValue ?? "";
        _withdrawValue.Text = _format.WithdrawValue ?? "";

        _depositAccount.Items.Add("(設定の普通預金を使う)");
        foreach (var a in _session.Master.ListAccounts()) _depositAccount.Items.Add(a);
        _depositAccount.SelectedIndex = 0;

        if (!string.IsNullOrEmpty(_format.DepositAccountCode))
        {
            var hit = _depositAccount.Items.Cast<object>().OfType<Account>()
                .FirstOrDefault(a => a.AccountCode == _format.DepositAccountCode);
            if (hit is not null) _depositAccount.SelectedItem = hit;
        }

        _isDefault.Checked = _format.IsDefault;
        _isActive.Checked = _format.IsActive;

        _fields.Rows.Clear();
        foreach (var f in _format.Fields.OrderBy(f => f.RecordType).ThenBy(f => f.DisplayOrder).ThenBy(f => f.FieldNo))
        {
            Ui.AddRow(_fields,
                EbCodes.RecordTypeName(f.RecordType),
                f.FieldName,
                EbCodes.TargetName(f.TargetField),
                f.ColumnIndex?.ToString() ?? "",
                f.StartPos?.ToString() ?? "",
                f.FieldLength?.ToString() ?? "",
                EbCodes.DataTypeName(f.DataType),
                f.FieldFormat ?? "",
                f.IsRequired);
        }

        UpdateEnabled();
        UpdateNote();
    }

    /// <summary>ファイルの形に合わせて、関係のない欄を触れないようにする。</summary>
    private void UpdateEnabled()
    {
        var isFixed = _fileFormat.SelectedIndex == 0;

        _lengthUnit.Enabled = isFixed;
        _delimiter.Enabled = !isFixed;
        _hasHeaderLine.Enabled = !isFixed;
        _recordPos.Enabled = isFixed;
        _recordLen.Enabled = isFixed;
        _dataValue.Enabled = isFixed;
        _headerValue.Enabled = isFixed;

        if (_fields.Columns.Count > 0)
        {
            _fields.Columns["Column"]!.Visible = !isFixed;
            _fields.Columns["Start"]!.Visible = isFixed;
            _fields.Columns["Length"]!.Visible = isFixed;
        }
    }

    private void UpdateNote()
    {
        var count = _fields.Rows.Count;
        _note.Text = $"項目 {count} 件";
        _note.ForeColor = Ui.TextSub;
    }

    private void AddField()
    {
        var index = Ui.AddRow(_fields,
            EbCodes.RecordTypeName(EbCodes.RecordData), "新しい項目",
            EbCodes.TargetName(EbCodes.Remarks), "0", "1", "10",
            EbCodes.DataTypeName(EbCodes.TypeString), "", false);

        _fields.CurrentCell = _fields.Rows[index].Cells["Name"];
        UpdateNote();
    }

    private void RemoveField()
    {
        if (_fields.CurrentRow is not { Index: >= 0 } row) return;

        _fields.Rows.RemoveAt(row.Index);
        UpdateNote();
    }

    private void MoveRow(int delta)
    {
        if (_fields.CurrentRow is not { Index: >= 0 } current) return;

        var from = current.Index;
        var to = from + delta;
        if (to < 0 || to >= _fields.Rows.Count) return;

        for (var i = 0; i < _fields.Columns.Count; i++)
        {
            (_fields.Rows[from].Cells[i].Value, _fields.Rows[to].Cells[i].Value) =
                (_fields.Rows[to].Cells[i].Value, _fields.Rows[from].Cells[i].Value);
        }

        _fields.CurrentCell = _fields.Rows[to].Cells[0];
    }

    /// <summary>画面の内容から形式を組み立てる。</summary>
    private EbFormat Collect()
    {
        var format = _format.Clone();

        format.FormatCode = _code.Text.Trim();
        format.FormatName = _name.Text.Trim();
        format.Description = _description.Text.Trim();
        format.FileFormat = EbCodes.FileFormats[Math.Max(0, _fileFormat.SelectedIndex)];
        format.FileEncoding = _encoding.SelectedItem?.ToString() ?? "SHIFT_JIS";
        format.LengthUnit = EbCodes.LengthUnits[Math.Max(0, _lengthUnit.SelectedIndex)];
        format.Delimiter = Blank(_delimiter.Text);
        format.HasHeaderLine = _hasHeaderLine.Checked;
        format.SkipLines = (int)_skip.Value;
        format.SkipFooterLines = (int)_skipFooter.Value;

        format.RecordTypePos = _recordPos.Value == 0 ? null : (int)_recordPos.Value;
        format.RecordTypeLen = _recordLen.Value == 0 ? null : (int)_recordLen.Value;
        format.DataRecordValue = Blank(_dataValue.Text);
        format.HeaderRecordValue = Blank(_headerValue.Text);

        format.DateFormat = string.IsNullOrWhiteSpace(_dateFormat.Text) ? "yyyyMMdd" : _dateFormat.Text.Trim();
        format.CenturyPivot = (int)_pivot.Value;
        format.DepositValue = Blank(_depositValue.Text);
        format.WithdrawValue = Blank(_withdrawValue.Text);
        format.DepositAccountCode = (_depositAccount.SelectedItem as Account)?.AccountCode;

        format.IsDefault = _isDefault.Checked;
        format.IsActive = _isActive.Checked;

        format.Fields.Clear();
        var no = 0;
        foreach (DataGridViewRow row in _fields.Rows)
        {
            no++;
            var recordType = NameToCode(row.Cells["Record"].Value?.ToString(),
                EbCodes.RecordTypes, EbCodes.RecordTypeName, EbCodes.RecordData);

            var targets = EbCodes.TargetsFor(recordType);
            var targetName = row.Cells["Target"].Value?.ToString();
            var target = targets.FirstOrDefault(t => t.Name == targetName).Key
                         ?? targets.FirstOrDefault().Key ?? EbCodes.Remarks;

            format.Fields.Add(new EbField
            {
                FormatCode = format.FormatCode,
                FieldNo = no,
                RecordType = recordType,
                FieldName = row.Cells["Name"].Value?.ToString() ?? EbCodes.TargetName(target),
                TargetField = target,
                ColumnIndex = ToInt(row.Cells["Column"].Value),
                StartPos = ToInt(row.Cells["Start"].Value),
                FieldLength = ToInt(row.Cells["Length"].Value),
                DataType = NameToCode(row.Cells["Type"].Value?.ToString(),
                    EbCodes.DataTypes, EbCodes.DataTypeName, EbCodes.TypeString),
                FieldFormat = Blank(row.Cells["Format"].Value?.ToString()),
                IsRequired = row.Cells["Required"].Value is true,
                DisplayOrder = no * 10,
            });
        }

        return format;
    }

    private static string NameToCode(string? name, string[] codes, Func<string, string> nameOf, string fallback) =>
        codes.FirstOrDefault(c => nameOf(c) == name) ?? fallback;

    private static int? ToInt(object? value) =>
        int.TryParse(value?.ToString(), out var n) ? n : null;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /*================================================================
     * 確かめる・保存
     *==============================================================*/

    /// <summary>保存せずに、設定のおかしいところだけ見る。</summary>
    private void Check()
    {
        try
        {
            var issues = _session.EbImport.ValidateFormat(Collect());

            if (issues.Count == 0)
            {
                _note.Text = "問題は見つかりませんでした。";
                _note.ForeColor = Ui.Accent;
                Ui.Info(this, "問題は見つかりませんでした。");
                return;
            }

            _note.Text = $"エラー {issues.Count(i => i.IsError)} / 注意 {issues.Count(i => !i.IsError)}";
            _note.ForeColor = issues.Any(i => i.IsError) ? Ui.Danger : Ui.TextSub;

            Ui.Info(this, string.Join("\n", issues.Select(i => $"[{i.Level}] {i.Target} : {i.Message}")));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Save()
    {
        try
        {
            var format = Collect();

            /* 注意だけなら、内容を見せたうえで進めるか聞く */
            var issues = _session.EbImport.ValidateFormat(format);
            var warnings = issues.Where(i => !i.IsError).ToList();

            if (!issues.Any(i => i.IsError) && warnings.Count > 0)
            {
                if (!Ui.Confirm(this,
                    "次の点が気になります。このまま保存しますか?\n\n"
                    + string.Join("\n", warnings.Select(w => $"・{w.Target} : {w.Message}")))) return;
            }

            Ui.Busy(this, () => _session.EbImport.SaveFormat(_session.CurrentUser, format));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
