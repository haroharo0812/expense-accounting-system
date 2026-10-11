using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 紙の振替伝票と同じ形式の仕訳入力画面。
///
/// 1行に「借方科目・借方金額・摘要・貸方金額・貸方科目」を並べ、
/// 借方だけ / 貸方だけの行も入力できるため、複合仕訳 (多対多) をそのまま起票できる。
/// </summary>
public sealed class VoucherEntryForm : Form
{
    private const int RowHeight = 26;
    private const int RowGap = 3;
    private const int InitialRows = 6;
    private const int MaxRows = 40;

    /*--- 列の位置と幅 (ヘッダと行で共有する) ---*/
    private static readonly (string Caption, int X, int Width, ContentAlignment Align)[] Columns =
    {
        ("借方科目",   0,    186, ContentAlignment.MiddleLeft),
        ("部門",       188,  120, ContentAlignment.MiddleLeft),
        ("取引先",     310,  130, ContentAlignment.MiddleLeft),
        ("税区分",     442,  125, ContentAlignment.MiddleLeft),
        ("借方金額",   569,  114, ContentAlignment.MiddleRight),
        ("摘　　要",   685,  216, ContentAlignment.MiddleCenter),
        ("貸方金額",   903,  114, ContentAlignment.MiddleRight),
        ("税区分",     1019, 125, ContentAlignment.MiddleLeft),
        ("取引先",     1146, 130, ContentAlignment.MiddleLeft),
        ("部門",       1278, 120, ContentAlignment.MiddleLeft),
        ("貸方科目",   1400, 186, ContentAlignment.MiddleLeft),
    };
    private const int SheetWidth = 1588;

    private readonly Session _session;
    private readonly Journal _journal;
    private readonly bool _readOnly;

    /// <summary>開いた時点の明細 (税額をそのまま使うため) と、消費税の計算方法。</summary>
    private readonly List<JournalLine> _loadedLines;
    private readonly string _loadedTaxCalcMode;

    private readonly List<CodeItem> _accounts;
    private readonly List<CodeItem> _departments;
    private readonly List<CodeItem> _partners;
    private readonly List<CodeItem> _taxes;

    private readonly Label _journalNo = new() { Font = Ui.FontBold, AutoSize = true, ForeColor = Ui.PrimaryDark };
    private readonly Label _statusLabel = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly DateTimePicker _date = Ui.DatePicker(130);
    private readonly ComboBox _type = Ui.Combo(140);
    private readonly TextBox _description = Ui.Text(430);
    private readonly Label _periodInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _taxInfo = new() { Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = true };

    private readonly Panel _sheet = new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        AutoScroll = true,
        Padding = new Padding(16, 8, 16, 8),
    };
    private readonly Panel _rowHost = new() { BackColor = Color.White };

    private readonly Label _totalDebit = new() { Font = Ui.FontNumber, TextAlign = ContentAlignment.MiddleRight, ForeColor = Ui.PrimaryDark };
    private readonly Label _totalCredit = new() { Font = Ui.FontNumber, TextAlign = ContentAlignment.MiddleRight, ForeColor = Ui.PrimaryDark };
    private readonly Label _diff = new() { Font = Ui.FontBold, TextAlign = ContentAlignment.MiddleCenter };

    private readonly List<VoucherRow> _rows = new();

    public VoucherEntryForm(Session session, Journal journal, bool readOnly)
    {
        _session = session;
        _journal = journal;
        _readOnly = readOnly;
        _loadedLines = journal.Lines.Select(l => l.Clone()).ToList();
        _loadedTaxCalcMode = journal.TaxCalcMode;

        _accounts = session.Master.ListAccounts(activeOnly: true, includeSummary: true)
            .Where(a => !a.IsControl).Select(CodeItem.From).ToList();
        _departments = session.Master.ListDepartments(activeOnly: true, includeCommon: true).Select(CodeItem.From).ToList();
        _partners = session.Master.ListPartners().Select(CodeItem.From).ToList();
        _taxes = session.Master.ListTaxClasses().Select(CodeItem.From).ToList();

        Text = journal.JournalId == 0 ? "振替伝票 - 新規" : $"振替伝票 - {journal.JournalNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1100, 640);
        ClientSize = new Size(1660, 780);
        Padding = new Padding(14, 10, 14, 10);
        KeyPreview = true;

        BuildLayout();
        LoadJournal();

        KeyDown += (_, e) =>
        {
            if (_readOnly) return;
            if (e.Control && e.KeyCode == Keys.Enter) { Save(post: false); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { AddRow(); e.Handled = true; }
        };
    }

    /*================================================================
     * レイアウト
     *==============================================================*/

    private void BuildLayout()
    {
        var header = Ui.PageHeader("振替伝票",
            _readOnly
                ? "転記済み・取消済みの伝票は変更できません。"
                : "1行に借方と貸方を並べて入力します。借方だけ・貸方だけの行も使えるので、複合仕訳もそのまま起票できます。");

        /*--- 伝票ヘッダ ---*/
        var top = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Color.White, Padding = new Padding(14, 10, 14, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("伝票番号"), 14, y + 3);
        Add(top, _journalNo, 86, y + 3);
        Add(top, Ui.Caption("状態"), 260, y + 3);
        Add(top, _statusLabel, 306, y + 3);
        Add(top, Ui.Caption("計上日"), 400, y + 3);
        Add(top, _date, 456, y);
        Add(top, Ui.Caption("種別"), 604, y + 3);
        Add(top, _type, 646, y);
        Add(top, _periodInfo, 800, y + 3);
        Add(top, _taxInfo, 800, y + 21);
        y += 34;

        Add(top, Ui.Caption("伝票摘要"), 14, y + 3);
        Add(top, _description, 86, y);

        /*--- 伝票本体 ---*/
        _sheet.Controls.Add(_rowHost);
        _rowHost.Location = new Point(16, 8);

        /*--- 操作 ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var addRow = Ui.NormalButton("行追加 (F2)", 110);
        addRow.Click += (_, _) => AddRow();

        var clearRow = Ui.NormalButton("行クリア", 90);
        clearRow.Click += (_, _) => ClearFocusedRow();

        var balance = Ui.NormalButton("差額を入れる", 120);
        balance.Click += (_, _) => FillDifference();

        var voucherTax = Ui.NormalButton("消費税を伝票単位で計算", 190);
        voucherTax.Click += (_, _) => ToggleVoucherTax();

        var save = Ui.PrimaryButton("保存 (Ctrl+Enter)", 150);
        save.Click += (_, _) => Save(post: false);

        var savePost = Ui.PrimaryButton("保存して転記", 130);
        savePost.Click += (_, _) => Save(post: true);

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        if (_readOnly) flow.Controls.Add(close);
        else flow.Controls.AddRange(new Control[] { addRow, clearRow, balance, voucherTax, save, savePost, close });
        bottom.Controls.Add(flow);

        Controls.Add(_sheet);
        Controls.Add(bottom);
        Controls.Add(top);
        Controls.Add(header);

        _date.ValueChanged += (_, _) => UpdatePeriodInfo();
        _date.Enabled = !_readOnly;
        _description.ReadOnly = _readOnly;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /// <summary>伝票の枠 (見出し行・合計行) を描く。</summary>
    private void BuildSheetFrame()
    {
        _rowHost.Controls.Clear();

        var head = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(SheetWidth, RowHeight),
            BackColor = Ui.PrimaryLight,
        };
        head.Paint += (s, e) => DrawCellBorders((Panel)s!, e.Graphics, Ui.Primary);

        foreach (var (caption, x, w, align) in Columns)
        {
            head.Controls.Add(new Label
            {
                Text = caption,
                Location = new Point(x, 0),
                Size = new Size(w, RowHeight),
                Font = Ui.FontBold,
                ForeColor = Ui.PrimaryDark,
                TextAlign = align,
                // 隣の見出しと文字がくっつかないよう左右に 3px 空ける (「貸方金額」と「税区分」など)
                Padding = new Padding(3, 0, 3, 0),
            });
        }
        _rowHost.Controls.Add(head);
    }

    private static void DrawCellBorders(Panel panel, Graphics g, Color color)
    {
        using var pen = new Pen(color);
        g.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        foreach (var (_, x, w, _) in Columns)
        {
            if (x == 0) continue;
            g.DrawLine(pen, x - 1, 0, x - 1, panel.Height);
        }
        var last = Columns[^1];
        g.DrawLine(pen, last.X + last.Width, 0, last.X + last.Width, panel.Height);
    }

    private void RelayoutRows()
    {
        var top = RowHeight + RowGap;
        foreach (var row in _rows)
        {
            row.Panel.Location = new Point(0, top);
            top += RowHeight + RowGap;
        }

        /*--- 合計行 ---*/
        var totalTop = top + 4;
        _rowHost.Size = new Size(SheetWidth, totalTop + RowHeight + 8);

        if (_rowHost.Controls.Contains(_totalRow)) _rowHost.Controls.Remove(_totalRow);
        _totalRow.Location = new Point(0, totalTop);
        _rowHost.Controls.Add(_totalRow);
    }

    private readonly Panel _totalRow = new()
    {
        Size = new Size(SheetWidth, RowHeight),
        BackColor = Color.FromArgb(245, 248, 252),
    };

    private void BuildTotalRow()
    {
        _totalRow.Controls.Clear();
        _totalRow.Paint += (s, e) => DrawCellBorders((Panel)s!, e.Graphics, Ui.Primary);

        var label = new Label
        {
            Text = "合　計",
            Location = new Point(Columns[0].X, 0),
            Size = new Size(Columns[3].X + Columns[3].Width - 2, RowHeight),
            Font = Ui.FontBold,
            ForeColor = Ui.PrimaryDark,
            TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(0, 0, 8, 0),
        };
        _totalRow.Controls.Add(label);

        _totalDebit.SetBounds(Columns[4].X, 0, Columns[4].Width - 4, RowHeight);
        _totalCredit.SetBounds(Columns[6].X, 0, Columns[6].Width - 4, RowHeight);
        _diff.SetBounds(Columns[5].X, 0, Columns[5].Width, RowHeight);

        _totalRow.Controls.Add(_totalDebit);
        _totalRow.Controls.Add(_totalCredit);
        _totalRow.Controls.Add(_diff);
    }

    /*================================================================
     * 行
     *==============================================================*/

    private sealed class VoucherRow
    {
        public Panel Panel { get; } = new()
        {
            Size = new Size(SheetWidth, RowHeight),
            BackColor = Color.White,
        };

        public CodePickerBox DebitAccount { get; } = new();
        public CodePickerBox DebitDept { get; } = new();
        public CodePickerBox DebitPartner { get; } = new();
        public CodePickerBox DebitTax { get; } = new();
        public TextBox DebitAmount { get; } = new() { TextAlign = HorizontalAlignment.Right, BorderStyle = BorderStyle.None, Font = Ui.FontNumber };

        public TextBox Description { get; } = new() { BorderStyle = BorderStyle.None, Font = Ui.FontBase };

        public TextBox CreditAmount { get; } = new() { TextAlign = HorizontalAlignment.Right, BorderStyle = BorderStyle.None, Font = Ui.FontNumber };
        public CodePickerBox CreditTax { get; } = new();
        public CodePickerBox CreditPartner { get; } = new();
        public CodePickerBox CreditDept { get; } = new();
        public CodePickerBox CreditAccount { get; } = new();

        public IEnumerable<CodePickerBox> Pickers => new[]
        {
            DebitAccount, DebitDept, DebitPartner, DebitTax,
            CreditTax, CreditPartner, CreditDept, CreditAccount,
        };
    }

    private VoucherRow AddRow(bool relayout = true)
    {
        if (_rows.Count >= MaxRows)
        {
            Ui.Warn(this, $"1伝票あたりの行数は {MaxRows} 行までです。");
            return _rows[^1];
        }

        var row = new VoucherRow();
        var p = row.Panel;
        p.Paint += (s, e) => DrawCellBorders((Panel)s!, e.Graphics, Ui.Border);

        void Place(Control c, int col)
        {
            var (_, x, w, _) = Columns[col];
            c.SetBounds(x, 0, w - 2, RowHeight);
            p.Controls.Add(c);
        }

        void PlaceText(TextBox t, int col)
        {
            var (_, x, w, _) = Columns[col];
            t.SetBounds(x + 4, (RowHeight - t.Height) / 2, w - 10, t.Height);
            p.Controls.Add(t);
        }

        row.DebitAccount.SetSource(_accounts);
        row.DebitDept.SetSource(_departments);
        row.DebitPartner.SetSource(_partners);
        row.DebitTax.SetSource(_taxes);
        row.CreditAccount.SetSource(_accounts);
        row.CreditDept.SetSource(_departments);
        row.CreditPartner.SetSource(_partners);
        row.CreditTax.SetSource(_taxes);

        row.DebitDept.SelectByCode(Codes.DeptCommon);
        row.CreditDept.SelectByCode(Codes.DeptCommon);

        Place(row.DebitAccount, 0);
        Place(row.DebitDept, 1);
        Place(row.DebitPartner, 2);
        Place(row.DebitTax, 3);
        PlaceText(row.DebitAmount, 4);
        PlaceText(row.Description, 5);
        PlaceText(row.CreditAmount, 6);
        Place(row.CreditTax, 7);
        Place(row.CreditPartner, 8);
        Place(row.CreditDept, 9);
        Place(row.CreditAccount, 10);

        foreach (var t in new[] { row.DebitAmount, row.CreditAmount })
        {
            t.TextChanged += (_, _) => UpdateTotals();
            t.Leave += (s, _) => { FormatAmount((TextBox)s!); UpdateTotals(); };
            t.Enter += (s, _) => { var tb = (TextBox)s!; tb.Text = tb.Text.Replace(",", ""); tb.SelectAll(); };
            t.KeyPress += (s, e) =>
            {
                if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true;
            };
        }

        // 科目を選ぶと既定の税区分を補完する
        row.DebitAccount.SelectionChanged += (_, _) => ApplyDefaultTax(row.DebitAccount, row.DebitTax);
        row.CreditAccount.SelectionChanged += (_, _) => ApplyDefaultTax(row.CreditAccount, row.CreditTax);

        if (_readOnly)
        {
            foreach (Control c in p.Controls) c.Enabled = false;
        }

        _rows.Add(row);
        _rowHost.Controls.Add(p);
        if (relayout) RelayoutRows();
        return row;
    }

    /// <summary>費用・収益科目を選んだときに、費目マスタの既定税区分をヒントとして補完する。</summary>
    private void ApplyDefaultTax(CodePickerBox account, CodePickerBox tax)
    {
        if (tax.SelectedCode is not null) return;
        if (account.SelectedCode is null) return;

        var acc = _session.Master.GetAccount(account.SelectedCode);
        if (acc is null) return;

        var code = acc.AccountType switch
        {
            Codes.TypeExpense => "T10",
            Codes.TypeRevenue => "T10S",
            _ => null,
        };
        if (code is not null) tax.SelectByCode(code);
    }

    private void ClearFocusedRow()
    {
        var row = _rows.FirstOrDefault(r => r.Panel.ContainsFocus) ?? _rows.LastOrDefault();
        if (row is null) return;

        foreach (var picker in row.Pickers) picker.Clear();
        row.DebitDept.SelectByCode(Codes.DeptCommon);
        row.CreditDept.SelectByCode(Codes.DeptCommon);
        row.DebitAmount.Clear();
        row.CreditAmount.Clear();
        row.Description.Clear();
        UpdateTotals();
    }

    /// <summary>貸借の差額を、金額が空いている側の先頭行に入れる。</summary>
    private void FillDifference()
    {
        var (dr, cr) = Sum();
        var diff = dr - cr;
        if (diff == 0) { Ui.Info(this, "貸借は一致しています。"); return; }

        if (diff > 0)
        {
            var target = _rows.FirstOrDefault(r => r.CreditAccount.SelectedCode is not null && ParseAmount(r.CreditAmount.Text) == 0);
            if (target is null) { Ui.Warn(this, "差額を入れる貸方の行がありません。貸方科目を入力してください。"); return; }
            target.CreditAmount.Text = ((long)diff).ToString("N0");
        }
        else
        {
            var target = _rows.FirstOrDefault(r => r.DebitAccount.SelectedCode is not null && ParseAmount(r.DebitAmount.Text) == 0);
            if (target is null) { Ui.Warn(this, "差額を入れる借方の行がありません。借方科目を入力してください。"); return; }
            target.DebitAmount.Text = ((long)(-diff)).ToString("N0");
        }
        UpdateTotals();
    }

    /*================================================================
     * 集計
     *==============================================================*/

    private static decimal ParseAmount(string? text)
        => decimal.TryParse((text ?? "").Replace(",", ""), out var v) ? v : 0m;

    private static void FormatAmount(TextBox t)
    {
        var v = ParseAmount(t.Text);
        t.Text = v == 0 ? "" : ((long)v).ToString("N0");
    }

    private (decimal Debit, decimal Credit) Sum()
    {
        decimal dr = 0, cr = 0;
        foreach (var r in _rows)
        {
            dr += ParseAmount(r.DebitAmount.Text);
            cr += ParseAmount(r.CreditAmount.Text);
        }
        return (dr, cr);
    }

    /// <summary>
    /// 消費税の端数処理を、明細単位と伝票単位で切り替える。
    ///
    /// 取引先の請求書が「税抜の合計に税率を掛けて 1 回だけ端数処理する」形の場合、
    /// 明細ごとに切り捨てた合計と 1 円ずれることがある。その差をここで吸収する。
    /// </summary>
    private void ToggleVoucherTax()
    {
        var journal = BuildJournalForTax();
        if (journal is null) return;

        if (_journal.TaxCalcMode == TaxCodes.CalcVoucher)
        {
            _journal.TaxCalcMode = TaxCodes.CalcLine;
            _journal.TaxAdjustment = 0m;
            UpdateTaxInfo(null);
            Ui.Info(this, "消費税を明細単位の計算に戻しました。");
            return;
        }

        try
        {
            // C# 版の不具合を修正: 明細の税額が 0 のまま計算していたため、税額全体が調整額になっていた。
            // 明細単位 (金額 × 税率 の切り捨て) の税額を基準に、伝票単位との差を求める
            _session.Journal.ResetLineTax(journal);
            var result = _session.Journal.PreviewVoucherTax(journal);

            if (result.Groups.Count == 0)
            {
                Ui.Warn(this, "税区分が設定された明細がありません。");
                return;
            }

            var detail = string.Join("\n", result.Groups.Select(g =>
                $"　{g.TaxName} : 税抜 {g.NetAmount:N0} 円 → 消費税 {g.VoucherTax:N0} 円"
                + $" (明細単位の合計 {g.LineTax:N0} 円 / 差 {g.Difference:N0} 円)"));

            if (!Ui.Confirm(this,
                "消費税を伝票単位で計算し直します。\n\n" + detail
                + $"\n\n合計の調整額 : {result.Adjustment:N0} 円\n\n"
                + "差額は、その税区分で金額が最も大きい明細に寄せます。よろしいですか?"))
            {
                return;
            }

            _session.Journal.ApplyVoucherTax(journal);

            _journal.TaxCalcMode = TaxCodes.CalcVoucher;
            _journal.TaxAdjustment = result.Adjustment;
            UpdateTaxInfo(result);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>税計算のために、入力中の内容から仮の仕訳を組み立てる (検証はしない)。</summary>
    private Journal? BuildJournalForTax()
    {
        var journal = new Journal { JournalDate = _date.Value.Date };
        var no = 1;

        foreach (var r in _rows)
        {
            var drAmount = ParseAmount(r.DebitAmount.Text);
            if (r.DebitAccount.SelectedCode is { } drAcc && drAmount > 0)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = drAcc,
                    DeptCode = r.DebitDept.SelectedCode ?? Codes.DeptCommon,
                    TaxCode = r.DebitTax.SelectedCode, Amount = drAmount,
                });
            }

            var crAmount = ParseAmount(r.CreditAmount.Text);
            if (r.CreditAccount.SelectedCode is { } crAcc && crAmount > 0)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Credit, AccountCode = crAcc,
                    DeptCode = r.CreditDept.SelectedCode ?? Codes.DeptCommon,
                    TaxCode = r.CreditTax.SelectedCode, Amount = crAmount,
                });
            }
        }

        if (journal.Lines.Count == 0)
        {
            Ui.Warn(this, "明細が入力されていません。");
            return null;
        }

        return journal;
    }

    /// <summary>伝票単位で計算したときの調整額を画面に出す。</summary>
    private void UpdateTaxInfo(Core.Services.VoucherTaxResult? result)
    {
        if (_journal.TaxCalcMode != TaxCodes.CalcVoucher)
        {
            _taxInfo.Text = "";
            return;
        }

        var adjustment = result?.Adjustment ?? _journal.TaxAdjustment;
        _taxInfo.Text = $"消費税 : 伝票単位で計算 (調整額 {adjustment:N0} 円)";
        _taxInfo.ForeColor = adjustment == 0m ? Ui.TextSub : Ui.Warning;
    }

    private void UpdateTotals()
    {
        var (dr, cr) = Sum();
        _totalDebit.Text = dr.ToString("N0");
        _totalCredit.Text = cr.ToString("N0");

        var diff = dr - cr;
        if (diff == 0)
        {
            _diff.Text = dr == 0 ? "" : "貸借一致";
            _diff.ForeColor = Ui.Accent;
        }
        else
        {
            _diff.Text = $"差額 {diff:N0}";
            _diff.ForeColor = Ui.Danger;
        }
    }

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

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadJournal()
    {
        BuildSheetFrame();
        BuildTotalRow();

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
        _type.Enabled = !_readOnly && _journal.SourceType is null;

        _journalNo.Text = string.IsNullOrEmpty(_journal.JournalNo) ? "(保存時に採番)" : _journal.JournalNo;
        _statusLabel.Text = _journal.StatusName;
        _statusLabel.ForeColor = _journal.Status switch
        {
            Codes.JnlPosted => Ui.Accent,
            Codes.JnlReversed => Ui.Danger,
            _ => Ui.Warning,
        };
        _date.Value = _journal.JournalDate == default ? DateTime.Today : _journal.JournalDate;
        _description.Text = _journal.Description;

        /*--- 明細を借方・貸方に振り分けて行に並べる ---*/
        var debits = _journal.Lines.Where(l => l.IsDebit).ToList();
        var credits = _journal.Lines.Where(l => !l.IsDebit).ToList();
        var rowCount = Math.Max(Math.Max(debits.Count, credits.Count), InitialRows);

        for (var i = 0; i < rowCount; i++)
        {
            var row = AddRow(relayout: false);

            if (i < debits.Count)
            {
                var l = debits[i];
                row.DebitAccount.SelectByCode(l.AccountCode);
                row.DebitDept.SelectByCode(l.DeptCode);
                row.DebitPartner.SelectByCode(l.PartnerCode);
                row.DebitTax.SelectByCode(l.TaxCode);
                row.DebitAmount.Text = ((long)l.Amount).ToString("N0");
                row.Description.Text = l.Description ?? "";
            }

            if (i < credits.Count)
            {
                var l = credits[i];
                row.CreditAccount.SelectByCode(l.AccountCode);
                row.CreditDept.SelectByCode(l.DeptCode);
                row.CreditPartner.SelectByCode(l.PartnerCode);
                row.CreditTax.SelectByCode(l.TaxCode);
                row.CreditAmount.Text = ((long)l.Amount).ToString("N0");
                if (string.IsNullOrEmpty(row.Description.Text)) row.Description.Text = l.Description ?? "";
            }
        }

        RelayoutRows();
        UpdateTotals();
        UpdatePeriodInfo();
        UpdateTaxInfo(null);   // 伝票単位で保存された伝票は、開いた時点でその旨を出す
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save(bool post)
    {
        var lines = new List<JournalLine>();

        for (var i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            var no = i + 1;

            var drAmount = ParseAmount(r.DebitAmount.Text);
            var crAmount = ParseAmount(r.CreditAmount.Text);
            var desc = string.IsNullOrWhiteSpace(r.Description.Text) ? null : r.Description.Text.Trim();

            if (r.DebitAccount.SelectedCode is { } drAcc)
            {
                if (drAmount <= 0)
                {
                    Ui.Warn(this, $"{no} 行目 : 借方科目が入力されていますが、借方金額がありません。");
                    r.DebitAmount.Focus();
                    return;
                }
                lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit,
                    AccountCode = drAcc,
                    DeptCode = r.DebitDept.SelectedCode ?? Codes.DeptCommon,
                    PartnerCode = r.DebitPartner.SelectedCode,
                    TaxCode = r.DebitTax.SelectedCode,
                    Amount = drAmount,
                    Description = desc,
                });
            }
            else if (drAmount > 0)
            {
                Ui.Warn(this, $"{no} 行目 : 借方金額が入力されていますが、借方科目が未選択です。");
                r.DebitAccount.Focus();
                return;
            }

            if (r.CreditAccount.SelectedCode is { } crAcc)
            {
                if (crAmount <= 0)
                {
                    Ui.Warn(this, $"{no} 行目 : 貸方科目が入力されていますが、貸方金額がありません。");
                    r.CreditAmount.Focus();
                    return;
                }
                lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit,
                    AccountCode = crAcc,
                    DeptCode = r.CreditDept.SelectedCode ?? Codes.DeptCommon,
                    PartnerCode = r.CreditPartner.SelectedCode,
                    TaxCode = r.CreditTax.SelectedCode,
                    Amount = crAmount,
                    Description = desc,
                });
            }
            else if (crAmount > 0)
            {
                Ui.Warn(this, $"{no} 行目 : 貸方金額が入力されていますが、貸方科目が未選択です。");
                r.CreditAccount.Focus();
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(_description.Text))
        {
            Ui.Warn(this, "伝票摘要を入力してください。");
            _description.Focus();
            return;
        }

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
        _journal.Lines = lines;
        _journal.Recalculate();

        // 伝票単位を選んでいる場合は、保存する明細に対してもう一度計算し直す
        // C# 版の不具合を修正: 明細の消費税額を 0 で保存していた。明細の税額を入れ (開いたときと同じ明細は元の税額)、
        // 伝票単位なら明細単位の税額との差だけを調整額にする
        _session.Journal.PrepareVoucherTax(_journal, _loadedLines, _loadedTaxCalcMode);

        try
        {
            Ui.Busy(this, () =>
            {
                if (_journal.JournalId == 0)
                    _journal.JournalId = _session.Journal.Create(_session.CurrentUser, _journal);
                else
                    _session.Journal.Update(_session.CurrentUser, _journal);

                if (post) _session.Journal.Post(_session.CurrentUser, _journal.JournalId);
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this, post
            ? $"伝票 {_journal.JournalNo} を保存して転記しました。"
            : $"伝票 {_journal.JournalNo} を保存しました。(未転記)");

        DialogResult = DialogResult.OK;
        Close();
    }
}
