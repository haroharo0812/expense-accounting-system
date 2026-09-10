using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>仕訳の入力・修正。転記済みの場合は参照のみ。</summary>
public sealed class JournalEditForm : Form
{
    private readonly Session _session;
    private readonly Journal _journal;
    private readonly bool _readOnly;

    private readonly List<Account> _accounts;
    private readonly List<Department> _departments;
    private readonly List<Partner> _partners;
    private readonly List<TaxClass> _taxes;

    private readonly Label _journalNo = Ui.Value("(新規)");
    private readonly Label _statusLabel = Ui.Value("");
    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly ComboBox _type = Ui.Combo(150);
    private readonly TextBox _description = Ui.Text(520);
    private readonly Label _periodInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly DataGridView _grid = new();
    private readonly Label _totals = new()
    {
        Dock = DockStyle.Bottom, Height = 34, Font = Ui.FontBold, ForeColor = Ui.PrimaryDark,
        BackColor = Ui.PrimaryLight, Padding = new Padding(12, 8, 12, 6),
    };

    private const string ColDrCr = "DrCr";
    private const string ColAccount = "Account";
    private const string ColDept = "Dept";
    private const string ColPartner = "Partner";
    private const string ColAmount = "Amount";
    private const string ColTax = "Tax";
    private const string ColTaxAmount = "TaxAmount";
    private const string ColDesc = "Description";

    public JournalEditForm(Session session, Journal journal, bool readOnly)
    {
        _session = session;
        _journal = journal;
        _readOnly = readOnly;

        _accounts = session.Master.ListAccounts(activeOnly: true, includeSummary: true);
        _departments = session.Master.ListDepartments(activeOnly: true, includeCommon: true);
        _partners = session.Master.ListPartners();
        _taxes = session.Master.ListTaxClasses();

        Text = journal.JournalId == 0 ? "仕訳の新規入力" : $"仕訳 {journal.JournalNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1080, 640);
        ClientSize = new Size(1120, 680);
        Padding = new Padding(16, 12, 16, 12);

        BuildLayout();
        LoadValues();
    }

    private void BuildLayout()
    {
        var header = Ui.PageHeader(_readOnly ? "仕訳の参照" : "仕訳の入力",
            _readOnly
                ? "転記済み・取消済みの仕訳は変更できません。修正が必要な場合は取消 (赤伝) を作成してください。"
                : "借方・貸方の合計が一致するように入力してください。金額は税込・税抜のどちらで入力するかを運用で統一してください。");

        var top = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.White, Padding = new Padding(14, 10, 14, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("仕訳番号"), 14, y + 4);
        _journalNo.Font = Ui.FontBold;
        Add(top, _journalNo, 90, y + 4);
        Add(top, Ui.Caption("状態"), 260, y + 4);
        _statusLabel.Font = Ui.FontBold;
        Add(top, _statusLabel, 310, y + 4);
        Add(top, Ui.Caption("計上日"), 420, y + 4);
        Add(top, _date, 480, y);
        Add(top, Ui.Caption("種別"), 640, y + 4);
        Add(top, _type, 690, y);
        y += 34;

        Add(top, _periodInfo, 480, y + 4);
        y += 24;

        Add(top, Ui.Caption("摘要"), 14, y + 4);
        Add(top, _description, 90, y);

        /*--- 明細グリッド ---*/
        var card = Ui.Card("仕訳明細");
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 10, 0, 0);

        BuildGrid();
        card.Controls.Add(_grid);
        card.Controls.Add(_totals);

        /*--- ボタン ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save(post: false);

        var savePost = Ui.PrimaryButton("保存して転記", 120);
        savePost.Click += (_, _) => Save(post: true);

        var deleteRow = Ui.NormalButton("行削除", 90);
        deleteRow.Click += (_, _) => DeleteRow();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        if (_readOnly) flow.Controls.Add(close);
        else flow.Controls.AddRange(new Control[] { deleteRow, save, savePost, close });
        bottom.Controls.Add(flow);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);

        _date.ValueChanged += (_, _) => UpdatePeriodInfo();
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private void BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.Font = Ui.FontBase;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.GridColor = Ui.Border;
        _grid.RowHeadersVisible = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AllowUserToAddRows = !_readOnly;
        _grid.AllowUserToDeleteRows = !_readOnly;
        _grid.ReadOnly = _readOnly;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _grid.ColumnHeadersHeight = 32;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _grid.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Ui.GridAlt;
        _grid.RowTemplate.Height = 26;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;

        var drcr = new DataGridViewComboBoxColumn
        {
            Name = ColDrCr, HeaderText = "貸借", Width = 64,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        drcr.Items.AddRange("借方", "貸方");

        var account = new DataGridViewComboBoxColumn
        {
            Name = ColAccount, HeaderText = "勘定科目", Width = 190,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            DataSource = _accounts.Select(a => $"{a.AccountCode} {a.AccountName}").ToList(),
        };

        var dept = new DataGridViewComboBoxColumn
        {
            Name = ColDept, HeaderText = "部門", Width = 120,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            DataSource = _departments.Select(d => $"{d.DeptCode} {d.DeptName}").ToList(),
        };

        var partnerItems = new List<string> { "" };
        partnerItems.AddRange(_partners.Select(p => $"{p.PartnerCode} {p.PartnerName}"));
        var partner = new DataGridViewComboBoxColumn
        {
            Name = ColPartner, HeaderText = "取引先", Width = 150,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            DataSource = partnerItems,
        };

        var amount = Ui.MoneyCol(ColAmount, "金額", 120);
        var taxAmount = Ui.MoneyCol(ColTaxAmount, "うち消費税", 100);

        var taxItems = new List<string> { "" };
        taxItems.AddRange(_taxes.Select(t => $"{t.TaxCode} {t.TaxName}"));
        var tax = new DataGridViewComboBoxColumn
        {
            Name = ColTax, HeaderText = "税区分", Width = 150,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
            DataSource = taxItems,
        };

        var desc = Ui.Col(ColDesc, "摘要", 240);

        _grid.Columns.AddRange(drcr, account, dept, partner, amount, tax, taxAmount, desc);

        // プルダウンでもコードを直接入力できるようにし、候補を絞り込んで表示する
        _grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is not ComboBox combo) return;

            combo.DropDownStyle = ComboBoxStyle.DropDown;
            combo.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            combo.AutoCompleteSource = AutoCompleteSource.ListItems;
            combo.DropDownWidth = Math.Max(combo.Width, 260);
        };

        _grid.DataError += (_, e) => { e.ThrowException = false; e.Cancel = true; };
        _grid.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateTotals(); };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.UserDeletedRow += (_, _) => UpdateTotals();
    }

    private void LoadValues()
    {
        _type.Items.AddRange(new object[] { "通常仕訳", "決算整理", "経費精算", "支払", "損益振替", "次期繰越" });
        _type.SelectedIndex = _journal.JournalType switch
        {
            Codes.JnlAdjust => 1,
            Codes.JnlExpense => 2,
            Codes.JnlPayment => 3,
            Codes.JnlTransfer => 4,
            Codes.JnlCarry => 5,
            _ => 0,
        };

        // 自動起票された仕訳の種別は変更させない
        _type.Enabled = !_readOnly && _journal.SourceType is null;

        _journalNo.Text = string.IsNullOrEmpty(_journal.JournalNo) ? "(保存時に採番)" : _journal.JournalNo;
        _statusLabel.Text = _journal.StatusName;
        _statusLabel.ForeColor = _journal.Status == Codes.JnlPosted ? Ui.Accent
            : _journal.Status == Codes.JnlReversed ? Ui.Danger : Ui.Warning;

        _date.Value = _journal.JournalDate == default ? DateTime.Today : _journal.JournalDate;
        _description.Text = _journal.Description;
        _date.Enabled = !_readOnly;
        _description.ReadOnly = _readOnly;

        _grid.Rows.Clear();
        foreach (var l in _journal.Lines)
        {
            var i = _grid.Rows.Add();
            var row = _grid.Rows[i];
            row.Cells[ColDrCr].Value = l.IsDebit ? "借方" : "貸方";
            row.Cells[ColAccount].Value = FindItem(_accounts.Select(a => $"{a.AccountCode} {a.AccountName}"), l.AccountCode);
            row.Cells[ColDept].Value = FindItem(_departments.Select(d => $"{d.DeptCode} {d.DeptName}"), l.DeptCode);
            row.Cells[ColPartner].Value = l.PartnerCode is null ? "" : FindItem(_partners.Select(p => $"{p.PartnerCode} {p.PartnerName}"), l.PartnerCode);
            row.Cells[ColAmount].Value = l.Amount;
            row.Cells[ColTax].Value = l.TaxCode is null ? "" : FindItem(_taxes.Select(t => $"{t.TaxCode} {t.TaxName}"), l.TaxCode);
            row.Cells[ColTaxAmount].Value = l.TaxAmount;
            row.Cells[ColDesc].Value = l.Description ?? "";
        }

        UpdateTotals();
        UpdatePeriodInfo();
    }

    private static string? FindItem(IEnumerable<string> items, string code)
        => items.FirstOrDefault(x => x.StartsWith(code + " ", StringComparison.OrdinalIgnoreCase));

    private void UpdatePeriodInfo()
    {
        var period = _session.Master.FindPeriodByDate(_date.Value.Date);
        if (period is null)
        {
            _periodInfo.Text = "この日付を含む会計期間が登録されていません。";
            _periodInfo.ForeColor = Ui.Danger;
        }
        else
        {
            _periodInfo.Text = $"{period.DisplayName} : {(period.IsClosed ? "締め済み" : "オープン")}";
            _periodInfo.ForeColor = period.IsClosed ? Ui.Danger : Ui.TextSub;
        }
    }

    private void UpdateTotals()
    {
        decimal dr = 0m, cr = 0m;

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            var amount = ParseDecimal(row.Cells[ColAmount].Value);
            if (Equals(row.Cells[ColDrCr].Value, "貸方")) cr += amount;
            else dr += amount;
        }

        var diff = dr - cr;
        _totals.Text = $"借方合計 {dr:N0} 円      貸方合計 {cr:N0} 円      差額 {diff:N0} 円";
        _totals.ForeColor = diff == 0 ? Ui.PrimaryDark : Ui.Danger;
        _totals.BackColor = diff == 0 ? Ui.PrimaryLight : Color.FromArgb(253, 235, 235);
    }

    private static decimal ParseDecimal(object? v)
    {
        if (v is null) return 0m;
        if (v is decimal d) return d;
        return decimal.TryParse(v.ToString()?.Replace(",", ""), out var r) ? r : 0m;
    }

    private static string? CodeOf(object? cellValue)
    {
        var s = cellValue?.ToString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        var idx = s.IndexOf(' ');
        return idx > 0 ? s[..idx] : s;
    }

    private void DeleteRow()
    {
        if (_grid.CurrentRow is null || _grid.CurrentRow.IsNewRow) return;
        _grid.Rows.Remove(_grid.CurrentRow);
        UpdateTotals();
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save(bool post)
    {
        _grid.EndEdit();

        _journal.JournalDate = _date.Value.Date;
        _journal.Description = _description.Text.Trim();
        _journal.JournalType = _type.SelectedIndex switch
        {
            1 => Codes.JnlAdjust,
            2 => Codes.JnlExpense,
            3 => Codes.JnlPayment,
            4 => Codes.JnlTransfer,
            5 => Codes.JnlCarry,
            _ => Codes.JnlNormal,
        };

        var lines = new List<JournalLine>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;

            var accountCode = CodeOf(row.Cells[ColAccount].Value);
            var amount = ParseDecimal(row.Cells[ColAmount].Value);
            if (accountCode is null && amount == 0m) continue;

            if (accountCode is null)
            {
                Ui.Warn(this, $"{row.Index + 1} 行目 : 勘定科目を選択してください。");
                return;
            }

            lines.Add(new JournalLine
            {
                DrCr = Equals(row.Cells[ColDrCr].Value, "貸方") ? Codes.Credit : Codes.Debit,
                AccountCode = accountCode,
                DeptCode = CodeOf(row.Cells[ColDept].Value) ?? Codes.DeptCommon,
                PartnerCode = CodeOf(row.Cells[ColPartner].Value),
                Amount = amount,
                TaxCode = CodeOf(row.Cells[ColTax].Value),
                TaxAmount = ParseDecimal(row.Cells[ColTaxAmount].Value),
                Description = row.Cells[ColDesc].Value?.ToString(),
            });
        }

        _journal.Lines = lines;
        _journal.Recalculate();

        try
        {
            Ui.Busy(this, () =>
            {
                if (_journal.JournalId == 0)
                {
                    var id = _session.Journal.Create(_session.CurrentUser, _journal);
                    _journal.JournalId = id;
                }
                else
                {
                    _session.Journal.Update(_session.CurrentUser, _journal);
                }

                if (post) _session.Journal.Post(_session.CurrentUser, _journal.JournalId);
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this, post ? "仕訳を保存して転記しました。" : "仕訳を保存しました。(未転記)");
        DialogResult = DialogResult.OK;
        Close();
    }
}
