using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// EDI 連携インターフェースの設定。
/// ファイル形式・取得方法・スケジュール・通知先と、ファイルレイアウトを 1 画面で編集する。
/// </summary>
public sealed class EdiInterfaceEditForm : Form
{
    private readonly Session _session;
    private readonly EdiInterface _def;
    private readonly bool _isNew;

    /*--- 基本 ---*/
    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(300);
    private readonly ComboBox _dataType = Ui.Combo(220);
    private readonly ComboBox _partner = Ui.Combo(220);
    private readonly TextBox _description = Ui.Text(560);
    private readonly CheckBox _active = new() { Text = "有効", AutoSize = true, Font = Ui.FontBase, Checked = true };

    /*--- ファイル形式 ---*/
    private readonly ComboBox _format = Ui.Combo(140);
    private readonly ComboBox _encoding = Ui.Combo(140);
    private readonly TextBox _delimiter = Ui.Text(60);
    private readonly TextBox _quote = Ui.Text(60);
    private readonly CheckBox _hasHeader = new() { Text = "1行目は項目名", AutoSize = true, Font = Ui.FontBase, Checked = true };
    private readonly NumericUpDown _skipTop = Small();
    private readonly NumericUpDown _skipBottom = Small();

    /*--- 取得方法 ---*/
    private readonly ComboBox _sourceType = Ui.Combo(220);
    private readonly TextBox _sourcePath = Ui.Text(420);
    private readonly TextBox _filePattern = Ui.Text(140);
    private readonly ComboBox _afterAction = Ui.Combo(220);
    private readonly TextBox _archivePath = Ui.Text(420);

    /*--- スケジュール ---*/
    private readonly ComboBox _scheduleType = Ui.Combo(160);
    private readonly NumericUpDown _interval = new()
    {
        Width = 90, Font = Ui.FontBase, Minimum = 1, Maximum = 10080, Value = 60,
        TextAlign = HorizontalAlignment.Right,
    };
    private readonly DateTimePicker _dailyTime = new()
    {
        Width = 110, Font = Ui.FontBase, Format = DateTimePickerFormat.Custom,
        CustomFormat = "HH:mm", ShowUpDown = true,
    };
    private readonly ComboBox _runAs = Ui.Combo(220);
    private readonly CheckBox _autoPlace = new() { Text = "取込後に発注確定まで行う", AutoSize = true, Font = Ui.FontBase };
    private readonly CheckBox _autoPost = new() { Text = "起票した仕訳を転記まで行う", AutoSize = true, Font = Ui.FontBase };

    /*--- 通知 ---*/
    private readonly TextBox _notifyEmail = Ui.Text(420);
    private readonly CheckBox _notifyOnSuccess = new() { Text = "成功時も通知する", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _mailNote = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    /*--- レイアウト ---*/
    private readonly DataGridView _fields = new();
    private readonly Label _layoutNote = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private bool _loading;

    private static NumericUpDown Small() => new()
    {
        Width = 70, Font = Ui.FontBase, Minimum = 0, Maximum = 100, TextAlign = HorizontalAlignment.Right,
    };

    public EdiInterfaceEditForm(Session session, EdiInterface def, bool isNew)
    {
        _session = session;
        _def = def;
        _isNew = isNew;

        Text = isNew ? "EDI 連携の登録" : $"EDI 連携の編集 - {def.InterfaceCode}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimizeBox = false;
        ClientSize = new Size(1100, 930);
        MinimumSize = new Size(1000, 780);

        // Dock=Fill の領域を最初に登録する
        BuildLayoutCard();
        BuildBottom();
        BuildSettings();

        LoadData();
    }

    /*================================================================
     * 設定 (上部)
     *==============================================================*/

    private void BuildSettings()
    {
        var card = Ui.Card("連携の設定");
        card.Dock = DockStyle.Top;
        card.Height = 506;
        card.AutoScroll = true;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }
        static Label Section(string t) => new()
        {
            Text = t, Font = Ui.FontBold, ForeColor = Ui.Primary, AutoSize = true,
        };

        var y = 42;
        Put(Ui.Caption("連携コード *"), 16, y + 4);
        Put(_code, 110, y);
        Put(Ui.Caption("連携名 *"), 268, y + 4);
        Put(_name, 336, y);
        Put(_active, 660, y + 4);

        y += 34;
        Put(Ui.Caption("データ種別 *"), 16, y + 4);
        Put(_dataType, 110, y);
        Put(Ui.Caption("取引先"), 348, y + 4);
        Put(_partner, 400, y);

        y += 34;
        Put(Ui.Caption("説明"), 16, y + 4);
        Put(_description, 110, y);

        /*--- ファイル形式 ---*/
        y += 36;
        Put(Section("ファイル形式"), 16, y);
        y += 24;
        Put(Ui.Caption("形式 *"), 16, y + 4);
        Put(_format, 110, y);
        Put(Ui.Caption("文字コード *"), 264, y + 4);
        Put(_encoding, 344, y);
        Put(Ui.Caption("区切り"), 498, y + 4);
        Put(_delimiter, 544, y);
        Put(Ui.Caption("囲み"), 616, y + 4);
        Put(_quote, 654, y);

        y += 34;
        Put(_hasHeader, 110, y + 4);
        Put(Ui.Caption("先頭の読み飛ばし"), 232, y + 4);
        Put(_skipTop, 340, y);
        Put(Ui.Caption("行"), 416, y + 4);
        Put(Ui.Caption("末尾の読み飛ばし"), 448, y + 4);
        Put(_skipBottom, 556, y);
        Put(Ui.Caption("行"), 632, y + 4);

        /*--- 取得方法 ---*/
        y += 36;
        Put(Section("取得方法"), 16, y);
        y += 24;
        Put(Ui.Caption("取得方法 *"), 16, y + 4);
        Put(_sourceType, 110, y);
        Put(Ui.Caption("ファイル名 *"), 348, y + 4);
        Put(_filePattern, 424, y);

        y += 34;
        Put(Ui.Caption("取得元 *"), 16, y + 4);
        Put(_sourcePath, 110, y);
        var browse = Ui.NormalButton("参照", 70);
        browse.Location = new Point(540, y - 2);
        browse.Click += (_, _) => Browse(_sourcePath);
        card.Controls.Add(browse);

        y += 34;
        Put(Ui.Caption("取得後 *"), 16, y + 4);
        Put(_afterAction, 110, y);
        Put(Ui.Caption("移動先"), 348, y + 4);
        Put(_archivePath, 400, y);
        var browse2 = Ui.NormalButton("参照", 70);
        browse2.Location = new Point(828, y - 2);
        browse2.Click += (_, _) => Browse(_archivePath);
        card.Controls.Add(browse2);

        /*--- スケジュール・通知 ---*/
        y += 36;
        Put(Section("スケジュールと通知"), 16, y);
        y += 24;
        Put(Ui.Caption("実行 *"), 16, y + 4);
        Put(_scheduleType, 110, y);
        Put(Ui.Caption("間隔"), 282, y + 4);
        Put(_interval, 320, y);
        Put(Ui.Caption("分"), 416, y + 4);
        Put(Ui.Caption("時刻"), 448, y + 4);
        Put(_dailyTime, 488, y);
        Put(Ui.Caption("実行者 *"), 616, y + 4);
        Put(_runAs, 676, y);

        y += 34;
        Put(_autoPlace, 110, y + 2);
        Put(_autoPost, 320, y + 2);

        y += 30;
        Put(Ui.Caption("失敗通知先"), 16, y + 4);
        Put(_notifyEmail, 110, y);
        Put(_notifyOnSuccess, 546, y + 4);

        _mailNote.Location = new Point(110, y + 28);
        card.Controls.Add(_mailNote);

        _format.SelectedIndexChanged += (_, _) => UpdateEnabled();
        _sourceType.SelectedIndexChanged += (_, _) => UpdateEnabled();
        _afterAction.SelectedIndexChanged += (_, _) => UpdateEnabled();
        _scheduleType.SelectedIndexChanged += (_, _) => UpdateEnabled();
        _dataType.SelectedIndexChanged += (_, _) => { if (!_loading) RebuildTargets(); UpdateEnabled(); };

        Controls.Add(card);
    }

    private static void Browse(TextBox target)
    {
        using var dlg = new FolderBrowserDialog { Description = "フォルダを選択してください。" };
        if (!string.IsNullOrWhiteSpace(target.Text) && Directory.Exists(target.Text))
            dlg.SelectedPath = target.Text;

        if (dlg.ShowDialog() == DialogResult.OK) target.Text = dlg.SelectedPath;
    }

    /*================================================================
     * レイアウト (中央)
     *==============================================================*/

    private void BuildLayoutCard()
    {
        var card = Ui.Card("ファイルレイアウト");
        card.Dock = DockStyle.Fill;

        _fields.Dock = DockStyle.Fill;
        _fields.Font = Ui.FontBase;
        _fields.BackgroundColor = Color.White;
        _fields.BorderStyle = BorderStyle.None;
        _fields.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _fields.AllowUserToAddRows = false;
        _fields.AllowUserToDeleteRows = false;
        _fields.AllowUserToResizeRows = false;
        _fields.RowHeadersVisible = false;
        _fields.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _fields.MultiSelect = false;
        _fields.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _fields.ColumnHeadersHeight = 32;
        _fields.EnableHeadersVisualStyles = false;
        _fields.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _fields.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _fields.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _fields.GridColor = Ui.Border;
        _fields.RowTemplate.Height = 26;
        _fields.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;

        var name = new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "項目名 *", Width = 170 };
        var target = new DataGridViewComboBoxColumn
        {
            Name = "Target", HeaderText = "取り込み先 *", Width = 220,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var col = new DataGridViewTextBoxColumn { Name = "Col", HeaderText = "列 (1起点)", Width = 84 };
        col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var start = new DataGridViewTextBoxColumn { Name = "Start", HeaderText = "開始位置", Width = 84 };
        start.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var len = new DataGridViewTextBoxColumn { Name = "Len", HeaderText = "文字数", Width = 76 };
        len.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var type = new DataGridViewComboBoxColumn
        {
            Name = "Type", HeaderText = "型", Width = 96,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        type.Items.AddRange(EdiCodes.TypeString, EdiCodes.TypeNumber, EdiCodes.TypeAmount, EdiCodes.TypeDate);
        var format = new DataGridViewTextBoxColumn { Name = "Format", HeaderText = "書式 (日付)", Width = 110 };
        var required = new DataGridViewCheckBoxColumn { Name = "Required", HeaderText = "必須", Width = 52 };
        var def = new DataGridViewTextBoxColumn { Name = "Default", HeaderText = "既定値", Width = 110 };

        _fields.Columns.AddRange(name, target, col, start, len, type, format, required, def);
        _fields.DataError += (_, e) => e.ThrowException = false;

        card.Controls.Add(_fields);

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 42, WrapContents = false,
            BackColor = Color.White, Padding = new Padding(0, 6, 0, 0),
        };
        var add = Ui.NormalButton("項目を追加", 110);
        add.Click += (_, _) => AddField();
        var del = Ui.NormalButton("項目を削除", 110);
        del.Click += (_, _) => DeleteField();
        var up = Ui.NormalButton("↑", 44);
        up.Click += (_, _) => MoveField(-1);
        var down = Ui.NormalButton("↓", 44);
        down.Click += (_, _) => MoveField(1);
        var preset = Ui.NormalButton("必須項目を自動で追加", 170);
        preset.Click += (_, _) => AddRequiredPreset();
        bar.Controls.AddRange(new Control[] { add, del, up, down, preset });

        _layoutNote.Margin = new Padding(20, 12, 0, 0);
        bar.Controls.Add(_layoutNote);
        card.Controls.Add(bar);

        Controls.Add(card);
    }

    private void BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 120);
        save.Click += (_, _) => Save();

        var test = Ui.NormalButton("設定を検証", 120);
        test.Click += (_, _) => TestSettings();

        var close = Ui.NormalButton("閉じる", 100);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { test, save, close });
        bottom.Controls.Add(flow);
        Controls.Add(bottom);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadData()
    {
        _loading = true;
        try
        {
            _dataType.FormattingEnabled = true;
            _dataType.Items.AddRange(new object[] { EdiCodes.DataPurchaseOrder, EdiCodes.DataOrderReceipt });
            _dataType.Format += (s, e) => e.Value = EdiCodes.DataTypeName((string)e.ListItem!);

            _partner.Items.Add("(すべての取引先)");
            foreach (var p in _session.Master.ListPartners(activeOnly: false)) _partner.Items.Add(p);

            _format.Items.AddRange(new object[] { EdiCodes.FormatCsv, EdiCodes.FormatTsv, EdiCodes.FormatFixed });
            _encoding.Items.AddRange(new object[] { EdiCodes.EncodingUtf8, EdiCodes.EncodingShiftJis });

            _sourceType.FormattingEnabled = true;
            _sourceType.Items.AddRange(new object[]
            {
                EdiCodes.SourceLocalFolder, EdiCodes.SourceFtp, EdiCodes.SourceSftp, EdiCodes.SourceHttps,
            });
            _sourceType.Format += (s, e) => e.Value = EdiCodes.SourceTypeName((string)e.ListItem!);

            _afterAction.FormattingEnabled = true;
            _afterAction.Items.AddRange(new object[] { EdiCodes.AfterMove, EdiCodes.AfterDelete, EdiCodes.AfterNone });
            _afterAction.Format += (s, e) => e.Value = EdiCodes.AfterActionName((string)e.ListItem!);

            _scheduleType.FormattingEnabled = true;
            _scheduleType.Items.AddRange(new object[]
            {
                EdiCodes.ScheduleManual, EdiCodes.ScheduleInterval, EdiCodes.ScheduleDaily,
            });
            _scheduleType.Format += (s, e) => e.Value = EdiCodes.ScheduleTypeName((string)e.ListItem!);

            foreach (var u in _session.Master.ListUsers().Where(u => u.IsAccountingStaff)) _runAs.Items.Add(u);

            var d = _def;
            _code.Text = d.InterfaceCode;
            _code.ReadOnly = !_isNew;
            if (!_isNew) _code.BackColor = Ui.Surface;
            _name.Text = d.InterfaceName;
            _description.Text = d.Description ?? "";
            _active.Checked = d.IsActive;

            _dataType.SelectedItem = d.DataType;
            if (_dataType.SelectedIndex < 0) _dataType.SelectedIndex = 0;

            _partner.SelectedIndex = 0;
            if (d.PartnerCode is not null)
            {
                var p = _partner.Items.Cast<object>().OfType<Partner>().FirstOrDefault(x => x.PartnerCode == d.PartnerCode);
                if (p is not null) _partner.SelectedItem = p;
            }

            _format.SelectedItem = d.FileFormat;
            if (_format.SelectedIndex < 0) _format.SelectedIndex = 0;
            _encoding.SelectedItem = d.FileEncoding;
            if (_encoding.SelectedIndex < 0) _encoding.SelectedIndex = 0;
            _delimiter.Text = d.Delimiter ?? "";
            _quote.Text = d.QuoteChar ?? "";
            _hasHeader.Checked = d.HasHeaderLine;
            _skipTop.Value = Math.Min(_skipTop.Maximum, d.SkipLines);
            _skipBottom.Value = Math.Min(_skipBottom.Maximum, d.SkipFooterLines);

            _sourceType.SelectedItem = d.SourceType;
            if (_sourceType.SelectedIndex < 0) _sourceType.SelectedIndex = 0;
            _sourcePath.Text = d.SourcePath;
            _filePattern.Text = string.IsNullOrWhiteSpace(d.FilePattern) ? "*.csv" : d.FilePattern;
            _afterAction.SelectedItem = d.AfterAction;
            if (_afterAction.SelectedIndex < 0) _afterAction.SelectedIndex = 0;
            _archivePath.Text = d.ArchivePath ?? "";

            _scheduleType.SelectedItem = d.ScheduleType;
            if (_scheduleType.SelectedIndex < 0) _scheduleType.SelectedIndex = 0;
            _interval.Value = d.IntervalMinutes is > 0 ? Math.Min(_interval.Maximum, d.IntervalMinutes.Value) : 60;
            _dailyTime.Value = DateTime.Today.Add(d.DailyTime ?? new TimeSpan(7, 0, 0));

            var runAs = _runAs.Items.Cast<object>().OfType<User>().FirstOrDefault(u => u.UserId == d.RunAsUserId)
                ?? _runAs.Items.Cast<object>().OfType<User>().FirstOrDefault(u => u.UserId == _session.CurrentUser.UserId)
                ?? _runAs.Items.Cast<object>().OfType<User>().FirstOrDefault();
            if (runAs is not null) _runAs.SelectedItem = runAs;

            _autoPlace.Checked = d.AutoPlaceOrder;
            _autoPost.Checked = d.AutoPost;
            _notifyEmail.Text = d.NotifyEmail ?? "";
            _notifyOnSuccess.Checked = d.NotifyOnSuccess;

            RebuildTargets();
            foreach (var f in d.Fields) AddField(f);
        }
        finally
        {
            _loading = false;
        }

        UpdateEnabled();
    }

    /// <summary>データ種別に合わせて、取り込み先の選択肢を組み直す。</summary>
    private void RebuildTargets()
    {
        var dataType = _dataType.SelectedItem as string ?? EdiCodes.DataPurchaseOrder;
        var col = (DataGridViewComboBoxColumn)_fields.Columns["Target"]!;

        col.Items.Clear();
        foreach (var (field, _, _) in EdiCodes.Target.For(dataType)) col.Items.Add(field);

        // 選択肢から外れた値は空にする (DataError で例外にしない)
        foreach (DataGridViewRow row in _fields.Rows)
        {
            var value = row.Cells["Target"].Value?.ToString();
            if (value is not null && !col.Items.Contains(value)) row.Cells["Target"].Value = null;
        }

        _layoutNote.Text = "取り込み先 : "
            + string.Join(" / ", EdiCodes.Target.For(dataType).Where(t => t.Required).Select(t => t.Name))
            + " が必須";
    }

    private void UpdateEnabled()
    {
        var fixedLength = (_format.SelectedItem as string) == EdiCodes.FormatFixed;
        var schedule = _scheduleType.SelectedItem as string;

        _delimiter.Enabled = !fixedLength && (_format.SelectedItem as string) == EdiCodes.FormatCsv;
        _quote.Enabled = !fixedLength;
        _hasHeader.Enabled = !fixedLength;

        _fields.Columns["Col"]!.Visible = !fixedLength;
        _fields.Columns["Start"]!.Visible = fixedLength;
        _fields.Columns["Len"]!.Visible = fixedLength;

        _interval.Enabled = schedule == EdiCodes.ScheduleInterval;
        _dailyTime.Enabled = schedule == EdiCodes.ScheduleDaily;

        _archivePath.Enabled = (_afterAction.SelectedItem as string) == EdiCodes.AfterMove;

        _autoPost.Enabled = (_dataType.SelectedItem as string) == EdiCodes.DataOrderReceipt;
        _autoPlace.Enabled = (_dataType.SelectedItem as string) == EdiCodes.DataPurchaseOrder;

        _mailNote.Text = _session.Mail.IsConfigured
            ? "カンマ区切りで複数指定できます。"
            : $"※ メール送信が未設定のため、通知は実行ログに残るだけになります ({_session.Mail.ConfigurationProblem})";
        _mailNote.ForeColor = _session.Mail.IsConfigured ? Ui.TextSub : Ui.Warning;
    }

    /*================================================================
     * レイアウトの編集
     *==============================================================*/

    private void AddField(EdiField? f = null)
    {
        var i = _fields.Rows.Add(
            f?.FieldName ?? "",
            f?.TargetField ?? "",
            f?.ColumnIndex is { } c ? (c + 1).ToString() : "",
            f?.StartPos?.ToString() ?? "",
            f?.FieldLength?.ToString() ?? "",
            f?.DataType ?? EdiCodes.TypeString,
            f?.FieldFormat ?? "",
            f?.IsRequired ?? false,
            f?.DefaultValue ?? "");

        // 選択肢にない取り込み先は空にしておく (データ種別を変えた直後など)
        var targetColumn = (DataGridViewComboBoxColumn)_fields.Columns["Target"]!;
        var target = _fields.Rows[i].Cells["Target"].Value?.ToString();
        if (string.IsNullOrEmpty(target) || !targetColumn.Items.Contains(target))
            _fields.Rows[i].Cells["Target"].Value = null;

        if (f is null && _fields.Rows.Count > 0)
        {
            // 新しい行は、直前の行の次の列位置を初期値にする
            var prev = _fields.Rows.Count >= 2 ? _fields.Rows[^2] : null;
            var prevCol = ParseInt(prev?.Cells["Col"].Value);
            if (prevCol is { } p) _fields.Rows[i].Cells["Col"].Value = (p + 1).ToString();
            else _fields.Rows[i].Cells["Col"].Value = (i + 1).ToString();
        }
    }

    private void DeleteField()
    {
        if (_fields.CurrentRow is null) return;
        _fields.Rows.Remove(_fields.CurrentRow);
    }

    private void MoveField(int offset)
    {
        if (_fields.CurrentRow is not { } row) return;

        var index = row.Index;
        var to = index + offset;
        if (to < 0 || to >= _fields.Rows.Count) return;

        _fields.Rows.RemoveAt(index);
        _fields.Rows.Insert(to, row);
        _fields.CurrentCell = _fields.Rows[to].Cells[0];
    }

    /// <summary>データ種別の必須項目を、未設定のものだけ追加する。</summary>
    private void AddRequiredPreset()
    {
        var dataType = _dataType.SelectedItem as string ?? EdiCodes.DataPurchaseOrder;
        var existing = _fields.Rows.Cast<DataGridViewRow>()
            .Select(r => r.Cells["Target"].Value?.ToString())
            .Where(v => v is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        foreach (var (field, name, required) in EdiCodes.Target.For(dataType))
        {
            if (!required || existing.Contains(field)) continue;

            var i = _fields.Rows.Add(name, field, (_fields.Rows.Count + 1).ToString(), "", "",
                GuessType(field), GuessFormat(field), true, "");
            _fields.Rows[i].Cells["Col"].Value = (_fields.Rows.Count).ToString();
            added++;
        }

        if (added == 0) Ui.Info(this, "必須の取り込み先はすべて設定済みです。");
    }

    private static string GuessType(string target) => target switch
    {
        EdiCodes.Target.Quantity => EdiCodes.TypeNumber,
        EdiCodes.Target.UnitPrice => EdiCodes.TypeAmount,
        EdiCodes.Target.OrderDate or EdiCodes.Target.DeliveryDate or EdiCodes.Target.ReceivedDate => EdiCodes.TypeDate,
        _ => EdiCodes.TypeString,
    };

    private static string GuessFormat(string target) =>
        GuessType(target) == EdiCodes.TypeDate ? "yyyyMMdd" : "";

    /*================================================================
     * 保存・検証
     *==============================================================*/

    private EdiInterface Collect()
    {
        var d = new EdiInterface
        {
            InterfaceCode = _code.Text.Trim(),
            InterfaceName = _name.Text.Trim(),
            Description = Blank(_description.Text),
            Direction = EdiCodes.Inbound,
            DataType = _dataType.SelectedItem as string ?? EdiCodes.DataPurchaseOrder,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            FileFormat = _format.SelectedItem as string ?? EdiCodes.FormatCsv,
            FileEncoding = _encoding.SelectedItem as string ?? EdiCodes.EncodingUtf8,
            Delimiter = Blank(_delimiter.Text),
            QuoteChar = Blank(_quote.Text),
            HasHeaderLine = _hasHeader.Checked,
            SkipLines = (int)_skipTop.Value,
            SkipFooterLines = (int)_skipBottom.Value,
            SourceType = _sourceType.SelectedItem as string ?? EdiCodes.SourceLocalFolder,
            SourcePath = _sourcePath.Text.Trim(),
            FilePattern = _filePattern.Text.Trim(),
            AfterAction = _afterAction.SelectedItem as string ?? EdiCodes.AfterMove,
            ArchivePath = Blank(_archivePath.Text),
            ScheduleType = _scheduleType.SelectedItem as string ?? EdiCodes.ScheduleManual,
            RunAsUserId = (_runAs.SelectedItem as User)?.UserId ?? _session.CurrentUser.UserId,
            AutoPlaceOrder = _autoPlace.Enabled && _autoPlace.Checked,
            AutoPost = _autoPost.Enabled && _autoPost.Checked,
            NotifyEmail = Blank(_notifyEmail.Text),
            NotifyOnSuccess = _notifyOnSuccess.Checked,
            IsActive = _active.Checked,
            DisplayOrder = _def.DisplayOrder,
        };

        if (d.ScheduleType == EdiCodes.ScheduleInterval) d.IntervalMinutes = (int)_interval.Value;
        if (d.ScheduleType == EdiCodes.ScheduleDaily) d.DailyTime = _dailyTime.Value.TimeOfDay;

        var fixedLength = d.IsFixedLength;
        var no = 1;

        foreach (DataGridViewRow row in _fields.Rows)
        {
            var name = row.Cells["Name"].Value?.ToString()?.Trim() ?? "";
            var target = row.Cells["Target"].Value?.ToString();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(target)) continue;

            d.Fields.Add(new EdiField
            {
                InterfaceCode = d.InterfaceCode,
                FieldNo = no,
                FieldName = name,
                TargetField = target ?? "",
                ColumnIndex = fixedLength ? null : ParseInt(row.Cells["Col"].Value) - 1,
                StartPos = fixedLength ? ParseInt(row.Cells["Start"].Value) : null,
                FieldLength = fixedLength ? ParseInt(row.Cells["Len"].Value) : null,
                DataType = row.Cells["Type"].Value?.ToString() ?? EdiCodes.TypeString,
                FieldFormat = Blank(row.Cells["Format"].Value?.ToString()),
                IsRequired = row.Cells["Required"].Value is true,
                DefaultValue = Blank(row.Cells["Default"].Value?.ToString()),
                DisplayOrder = no,
            });
            no++;
        }

        return d;
    }

    private void TestSettings()
    {
        var d = Collect();
        var issues = _session.Edi.Validate(d);

        if (issues.Count == 0)
        {
            Ui.Info(this, "設定に問題は見つかりませんでした。");
            return;
        }

        var text = string.Join("\n", issues.Select(i => $"[{(i.IsError ? "エラー" : "注意")}] {i.Target} : {i.Message}"));
        if (issues.Any(i => i.IsError)) Ui.Warn(this, text, "設定の検証");
        else Ui.Info(this, text, "設定の検証");
    }

    private void Save()
    {
        var d = Collect();
        var issues = _session.Edi.Validate(d);

        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            Ui.Warn(this, string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")), "入力を確認してください");
            return;
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 &&
            !Ui.Confirm(this, string.Join("\n", warnings.Select(w => $"[{w.Target}] {w.Message}")) + "\n\nこの内容で保存しますか?"))
        {
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Edi.SaveInterface(_session.CurrentUser, d, _isNew));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    /*================================================================
     * ヘルパー
     *==============================================================*/

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int? ParseInt(object? value) =>
        int.TryParse(value?.ToString()?.Trim(), out var i) ? i : null;
}
