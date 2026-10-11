using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 相手の分からない入金に、取引先を割り当てる。
///
/// 上に明細の内容、下に候補を出す。候補は
///   ・登録済みの名義に似ているか
///   ・取引先名・カナに似ているか
///   ・同じ金額の未入金があるか
/// の 3 つで並べる。候補に無ければ、下の欄から直接選べる。
///
/// [次回から自動で一致させる] を入れたまま確定すると、
/// この名義を取引先に覚えさせる (m_partner_account)。
/// </summary>
public sealed class EbCandidateForm : Form
{
    private readonly Session _session;
    private readonly EbLine _line;

    private readonly DataGridView _grid = Ui.Grid();
    private readonly CodePickerBox _partner;
    private readonly CheckBox _learn = new()
    {
        Text = "次回から自動で一致させる (この名義を取引先に覚える)",
        Font = Ui.FontBase, AutoSize = true, Checked = true,
    };

    private List<EbCandidate> _candidates = new();

    /// <summary>選ばれた取引先。閉じたあとに読む。</summary>
    public string? PartnerCode { get; private set; }

    /// <summary>名義を覚えるか。</summary>
    public bool Learn => _learn.Checked;

    public EbCandidateForm(Session session, EbLine line)
    {
        _session = session;
        _line = line;

        Text = "取引先を選ぶ";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(940, 560);
        Size = new Size(1020, 620);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(16, 12, 16, 12);
        ShowInTaskbar = false;
        MinimizeBox = false;

        _partner = new CodePickerBox { Width = 320 };

        BuildGrid();

        var card = Ui.Card("候補 (似ている順)");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());

        LoadData();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private Panel BuildHeader()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top, Height = 92, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10),
        };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        void Put(string caption, string value, int x, int y, Font? font = null)
        {
            var c = Ui.Caption(caption);
            c.Location = new Point(x, y);

            var v = new Label
            {
                Text = value, Font = font ?? Ui.FontBase, ForeColor = Ui.TextMain,
                AutoSize = true, Location = new Point(x, y + 18),
            };

            panel.Controls.Add(c);
            panel.Controls.Add(v);
        }

        Put("勘定日", _line.ValueDate?.ToString("yyyy/MM/dd") ?? "—", 14, 8);
        Put("入金額", $"{_line.Amount:N0} 円", 130, 8, Ui.FontBigNum);
        Put("振込依頼人名", _line.PayerName ?? "—", 330, 8, Ui.FontBold);
        Put("仕向銀行", $"{_line.RemitBankName} {_line.RemitBranchName}".Trim(), 620, 8);

        var normalized = new Label
        {
            Text = $"突合に使う形 : {_line.NormalizedName}",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(330, 62),
        };
        panel.Controls.Add(normalized);

        return panel;
    }

    private void BuildGrid()
    {
        _grid.Columns.AddRange(
            Ui.Col("Score", "似ている度", 90, rightAlign: true),
            Ui.Col("PartnerCode", "取引先", 90),
            Ui.Col("PartnerName", "取引先名", 230),
            Ui.Col("KnownName", "登録済みの名義", 200),
            Ui.MoneyCol("OpenAmount", "未入金の残額", 130),
            Ui.Col("AmountMatch", "同額", 60),
            Ui.Col("Reason", "根拠", 300));

        _grid.SelectionChanged += (_, _) =>
        {
            // C# 版の不具合を修正: 並べ替えると別の候補を選んでいた。行の Tag で引く。
            if (_grid.CurrentRow?.Tag is EbCandidate c)
                _partner.SelectByCode(c.PartnerCode);
        };

        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Accept(); };
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var caption = Ui.Caption("取引先");
        caption.Location = new Point(0, 16);
        _partner.Location = new Point(56, 12);

        _learn.Location = new Point(400, 16);

        var note = new Label
        {
            Text = "候補に無い場合は、上の欄から直接選べます。"
                 + "覚えさせると、次回以降は同じ名義の入金が自動で一致します。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true,
            Location = new Point(0, 44),
        };

        var ok = Ui.PrimaryButton("この取引先で確定", 150);
        ok.Location = new Point(0, 62);
        ok.Click += (_, _) => Accept();

        var cancel = Ui.NormalButton("閉じる", 100);
        cancel.Location = new Point(160, 62);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        panel.Controls.AddRange(new Control[] { caption, _partner, _learn, note, ok, cancel });

        CancelButton = cancel;
        return panel;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadData()
    {
        _partner.SetSource(_session.Master.ListPartners().Select(CodeItem.From));

        try
        {
            _candidates = Ui.BusyResult(this, () => _session.EbImport.Candidates(_line));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            _candidates = new List<EbCandidate>();
        }

        _grid.Rows.Clear();
        foreach (var c in _candidates)
        {
            var index = Ui.AddRow(_grid,
                c.Score, c.PartnerCode, c.PartnerName, c.KnownName,
                c.OpenAmount == 0m ? null : c.OpenAmount,
                c.AmountMatches ? "○" : "", c.Reason);

            _grid.Rows[index].Tag = c;

            if (c.Score >= 80 || c.AmountMatches)
                _grid.Rows[index].DefaultCellStyle.Font = Ui.FontBold;
        }

        if (_grid.Rows.Count > 0)
        {
            _grid.Rows[0].Selected = true;
            if (_grid.Rows[0].Tag is EbCandidate first) _partner.SelectByCode(first.PartnerCode);
        }
        else _partner.Focus();
    }

    /*================================================================
     * 確定
     *==============================================================*/

    private void Accept()
    {
        var code = _partner.SelectedCode;
        if (string.IsNullOrWhiteSpace(code))
        {
            Ui.Warn(this, "取引先を選んでください。");
            return;
        }

        PartnerCode = code;
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>取引先の振込依頼人名を、手で登録・編集する。</summary>
public sealed class EbAccountEditForm : Form
{
    private readonly Session _session;
    private readonly PartnerAccount _account;

    private readonly CodePickerBox _partner;
    private readonly TextBox _payerName = Ui.Text(300);
    private readonly TextBox _bankCode = Ui.Text(80);
    private readonly TextBox _branchCode = Ui.Text(80);
    private readonly ComboBox _accountType = Ui.Combo(120);
    private readonly TextBox _accountNo = Ui.Text(120);
    private readonly CheckBox _active = new() { Text = "使用する", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly Label _normalized = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    public EbAccountEditForm(Session session, PartnerAccount? account)
    {
        _session = session;
        _account = account ?? new PartnerAccount();

        Text = account is null ? "振込依頼人名の登録" : "振込依頼人名の編集";
        StartPosition = FormStartPosition.CenterParent;

        // 入力欄の右に説明を出すので、620 だと説明がはみ出す
        Size = new Size(760, 400);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(18, 16, 18, 16);
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        _partner = new CodePickerBox { Width = 320 };

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());

        LoadData();
    }

    private Panel BuildBody()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        var y = 16;
        void Row(string caption, Control control, string? note = null)
        {
            var c = Ui.Caption(caption);
            c.Location = new Point(16, y + 4);
            control.Location = new Point(140, y);
            panel.Controls.Add(c);
            panel.Controls.Add(control);

            if (note is not null)
            {
                var n = new Label
                {
                    Text = note, Font = Ui.FontSub, ForeColor = Ui.TextSub,
                    AutoSize = true, Location = new Point(140 + control.Width + 10, y + 4),
                };
                panel.Controls.Add(n);
            }

            y += 34;
        }

        Row("取引先", _partner);

        _payerName.TextChanged += (_, _) => UpdateNormalized();
        Row("振込依頼人名", _payerName, "銀行の明細に出てくる名義");

        _normalized.Location = new Point(140, y);
        panel.Controls.Add(_normalized);
        y += 26;

        Row("銀行番号", _bankCode, "分かれば。空でもかまいません");
        Row("支店番号", _branchCode);

        _accountType.Items.AddRange(new object[] { "(指定なし)", "普通", "当座" });
        _accountType.SelectedIndex = 0;
        Row("預金種目", _accountType);

        Row("口座番号", _accountNo, "口座まで入れると、同じ名義の相手と区別できます");

        _active.Location = new Point(140, y);
        panel.Controls.Add(_active);

        return panel;
    }

    private Panel BuildBottom()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var ok = Ui.PrimaryButton("保存", 100);
        ok.Location = new Point(0, 12);
        ok.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("閉じる", 100);
        cancel.Location = new Point(110, 12);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        panel.Controls.AddRange(new Control[] { ok, cancel });
        CancelButton = cancel;
        return panel;
    }

    private void LoadData()
    {
        _partner.SetSource(_session.Master.ListPartners().Select(CodeItem.From));

        if (_account.AccountId == 0) { UpdateNormalized(); return; }

        _partner.SelectByCode(_account.PartnerCode);
        _payerName.Text = _account.PayerName;
        _bankCode.Text = _account.BankCode ?? "";
        _branchCode.Text = _account.BranchCode ?? "";
        _accountNo.Text = _account.AccountNo ?? "";
        _accountType.SelectedIndex = _account.AccountType switch { "1" => 1, "2" => 2, _ => 0 };
        _active.Checked = _account.IsActive;

        UpdateNormalized();
    }

    /// <summary>入力しながら、突合に使う形を見せる。落ちすぎに気づけるようにするため。</summary>
    private void UpdateNormalized()
    {
        var normalized = Core.Services.PayerNameMatcher.Normalize(_payerName.Text);
        _normalized.Text = normalized.Length == 0
            ? "突合に使う形 : (突き合わせに使える文字がありません)"
            : $"突合に使う形 : {normalized}";
    }

    private void Save()
    {
        try
        {
            _account.PartnerCode = _partner.SelectedCode ?? "";
            _account.PayerName = _payerName.Text.Trim();
            _account.BankCode = Blank(_bankCode.Text);
            _account.BranchCode = Blank(_branchCode.Text);
            _account.AccountNo = Blank(_accountNo.Text);
            _account.AccountType = _accountType.SelectedIndex switch { 1 => "1", 2 => "2", _ => null };
            _account.IsActive = _active.Checked;

            Ui.Busy(this, () => _session.EbImport.SaveAccount(_session.CurrentUser, _account));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
