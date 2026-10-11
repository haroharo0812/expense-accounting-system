using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工事の登録・編集。基本情報と JV の構成を 1 画面で扱う。
/// </summary>
public sealed class ProjectEditForm : Form
{
    private readonly Session _session;
    private readonly Project _project;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(160);
    private readonly TextBox _name = Ui.Text(420);
    private readonly TextBox _kana = Ui.Text(280);
    private readonly ComboBox _partner = Ui.Combo(260);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly ComboBox _manager = Ui.Combo(180);
    private readonly TextBox _site = Ui.Text(420);
    private readonly TextBox _contract = Ui.Text(140);
    private readonly DateTimePicker _contractDate = Ui.DatePicker();
    private readonly DateTimePicker _start = Ui.DatePicker();
    private readonly DateTimePicker _end = Ui.DatePicker();
    private readonly ComboBox _method = Ui.Combo(160);
    private readonly CheckBox _isJv = new() { Text = "JV (共同企業体)", AutoSize = true, Font = Ui.FontBase };
    private readonly TextBox _jvRate = Ui.Text(80);
    private readonly CheckBox _isSponsor = new() { Text = "幹事会社", AutoSize = true, Font = Ui.FontBase, Checked = true };
    private readonly CheckBox _active = new() { Text = "有効", AutoSize = true, Font = Ui.FontBase, Checked = true };
    private readonly TextBox _remarks = Ui.Text(560);
    private readonly DataGridView _jvGrid = Ui.Grid();
    private readonly Label _jvInfo = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Partner> _partners = new();

    public ProjectEditForm(Session session, Project project, bool isNew)
    {
        _session = session;
        _project = project;
        _isNew = isNew;

        Text = isNew ? "工事の登録" : $"工事の編集 - {project.ProjectCode} {project.ProjectName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1000, 760);
        MinimumSize = new Size(900, 700);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        // Dock=Fill を先に追加する
        Controls.Add(BuildJvCard());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader(isNew ? "工事の登録" : "工事の編集",
            "工事番号は後から変更できません。JV の場合は構成員と出資比率を登録してください。"));

        LoadMasters();
        LoadProject();
    }

    private Panel BuildHeader()
    {
        // C# 版の不具合を修正: 高さ 258 では最後の「備考」行 (y=268) が切れていたので、収まる高さにする
        var top = new Panel { Dock = DockStyle.Top, Height = 304, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("工事番号"), 16, y + 4);
        _code.Enabled = _isNew;
        Add(top, _code, 110, y);
        Add(top, Ui.Caption("状態"), 300, y + 4);
        Add(top, Ui.Value(_project.StatusName), 350, y + 4);
        Add(top, _active, 460, y + 4);
        y += 32;

        Add(top, Ui.Caption("工事名"), 16, y + 4);
        Add(top, _name, 110, y);
        y += 32;

        Add(top, Ui.Caption("カナ"), 16, y + 4);
        Add(top, _kana, 110, y);
        y += 32;

        Add(top, Ui.Caption("発注者"), 16, y + 4);
        Add(top, _partner, 110, y);
        Add(top, Ui.Caption("施工部門"), 400, y + 4);
        Add(top, _dept, 470, y);
        Add(top, Ui.Caption("工事責任者"), 670, y + 4);
        Add(top, _manager, 750, y);
        y += 32;

        Add(top, Ui.Caption("現場"), 16, y + 4);
        Add(top, _site, 110, y);
        y += 32;

        Add(top, Ui.Caption("請負金額"), 16, y + 4);
        _contract.TextAlign = HorizontalAlignment.Right;
        Add(top, _contract, 110, y);
        Add(top, Ui.Caption("契約日"), 270, y + 4);
        Add(top, _contractDate, 330, y);
        Add(top, Ui.Caption("収益認識"), 480, y + 4);
        _method.FormattingEnabled = true;
        _method.Items.AddRange(new object[] { Codes.RecogCompleted, Codes.RecogPercentage });
        _method.Format += (s, e) => e.Value = Codes.RecognitionName((string)e.ListItem!);
        Add(top, _method, 550, y);
        y += 32;

        Add(top, Ui.Caption("工期"), 16, y + 4);
        Add(top, _start, 110, y);
        Add(top, Ui.Value("〜"), 250, y + 4);
        Add(top, _end, 275, y);
        y += 32;

        Add(top, _isJv, 110, y + 4);
        _isJv.CheckedChanged += (_, _) => UpdateJvState();
        Add(top, Ui.Caption("自社の比率"), 250, y + 4);
        _jvRate.TextAlign = HorizontalAlignment.Right;
        _jvRate.TextChanged += (_, _) => UpdateJvInfo();
        Add(top, _jvRate, 330, y);
        Add(top, Ui.Value("%"), 416, y + 4);
        Add(top, _isSponsor, 450, y + 4);
        y += 32;

        Add(top, Ui.Caption("備考"), 16, y + 4);
        Add(top, _remarks, 110, y);

        return top;
    }

    private Panel BuildJvCard()
    {
        var card = Ui.Card("JV の構成員 (出資比率の合計を 100% にします)");
        card.Dock = DockStyle.Fill;

        var partnerCol = new DataGridViewComboBoxColumn
        {
            Name = "Partner", HeaderText = "取引先", Width = 200,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _jvGrid.Columns.AddRange(
            Ui.Col("Member", "構成員名", 260),
            partnerCol,
            Ui.Col("Rate", "出資比率(%)", 100, rightAlign: true),
            new DataGridViewCheckBoxColumn { Name = "Self", HeaderText = "自社", Width = 60 },
            new DataGridViewCheckBoxColumn { Name = "Sponsor", HeaderText = "幹事", Width = 60 },
            Ui.Col("Remarks", "備考", 240));

        // C# 版の不具合を修正: Ui.Grid() の ReadOnly = true のままで、JV の構成員を入力できなかった。
        _jvGrid.ReadOnly = false;
        _jvGrid.AllowUserToAddRows = true;
        _jvGrid.AllowUserToDeleteRows = true;
        _jvGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _jvGrid.DataError += (_, e) => e.ThrowException = false;
        _jvGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_jvGrid.IsCurrentCellDirty) _jvGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _jvGrid.CellValueChanged += (_, _) => UpdateJvInfo();

        card.Controls.Add(_jvGrid);

        var note = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Ui.Surface };
        _jvInfo.Location = new Point(4, 12);
        note.Controls.Add(_jvInfo);

        card.Controls.Add(note);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, close });
        bottom.Controls.Add(flow);
        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        _partners = _session.Master.ListPartners();
        foreach (var p in _partners) _partner.Items.Add(p);
        foreach (var d in _session.Master.ListDepartments()) _dept.Items.Add(d);

        _manager.Items.Add("(未設定)");
        foreach (var u in _session.Master.ListUsers()) _manager.Items.Add(u);

        var col = (DataGridViewComboBoxColumn)_jvGrid.Columns["Partner"]!;
        col.Items.Add("");
        foreach (var p in _partners) col.Items.Add(p.PartnerCode + " " + p.PartnerName);
    }

    private void LoadProject()
    {
        _code.Text = _project.ProjectCode;
        _name.Text = _project.ProjectName;
        _kana.Text = _project.ProjectKana ?? "";
        _site.Text = _project.SiteAddress ?? "";
        _contract.Text = ((long)_project.ContractAmount).ToString("N0");
        _contractDate.Value = _project.ContractDate ?? DateTime.Today;
        _start.Value = _project.StartDate ?? DateTime.Today;
        _end.Value = _project.EndDate ?? DateTime.Today.AddMonths(3);
        _method.SelectedItem = _project.RecognitionMethod;
        if (_method.SelectedIndex < 0) _method.SelectedIndex = 0;
        _isJv.Checked = _project.IsJv;
        _jvRate.Text = _project.JvShareRate.ToString("0.##");
        _isSponsor.Checked = _project.IsSponsor;
        _active.Checked = _project.IsActive;
        _remarks.Text = _project.Remarks ?? "";

        _partner.SelectedItem = _partners.FirstOrDefault(p => p.PartnerCode == _project.PartnerCode);
        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == _project.DeptCode) _dept.SelectedItem = item;

        if (_project.ManagerUserId is { } managerId)
        {
            foreach (var item in _manager.Items)
                if (item is User u && u.UserId == managerId) _manager.SelectedItem = item;
        }
        else
        {
            _manager.SelectedIndex = 0;
        }

        _jvGrid.Rows.Clear();
        foreach (var m in _project.JvMembers)
        {
            var partner = _partners.FirstOrDefault(p => p.PartnerCode == m.PartnerCode);
            _jvGrid.Rows.Add(
                m.MemberName,
                partner is null ? "" : partner.PartnerCode + " " + partner.PartnerName,
                m.ShareRate, m.IsSelf, m.IsSponsor, m.Remarks ?? "");
        }

        UpdateJvState();
    }

    private void UpdateJvState()
    {
        _jvGrid.Enabled = _isJv.Checked;
        _jvRate.Enabled = _isJv.Checked;
        _isSponsor.Enabled = _isJv.Checked;
        UpdateJvInfo();
    }

    private void UpdateJvInfo()
    {
        if (!_isJv.Checked)
        {
            _jvInfo.Text = "単独施工です。JV にする場合はチェックしてください。";
            _jvInfo.ForeColor = Ui.TextSub;
            return;
        }

        decimal total = 0m;
        foreach (DataGridViewRow r in _jvGrid.Rows)
        {
            if (r.IsNewRow) continue;
            total += ParseDecimal(r.Cells["Rate"].Value?.ToString());
        }

        var contract = ParseDecimal(_contract.Text);
        var rate = ParseDecimal(_jvRate.Text);
        var share = decimal.Round(contract * rate / 100m, 0, MidpointRounding.AwayFromZero);

        _jvInfo.Text = $"構成員の比率合計 {total:0.##}%   自社の取り分 {share:N0} 円 (請負 {contract:N0} 円 × {rate:0.##}%)";
        _jvInfo.ForeColor = Math.Abs(total - 100m) > 0.01m ? Ui.Danger : Ui.TextSub;
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        try
        {
            if (_partner.SelectedItem is not Partner partner)
            {
                Ui.Warn(this, "発注者を選択してください。");
                return;
            }

            _project.ProjectCode = _code.Text.Trim();
            _project.ProjectName = _name.Text.Trim();
            _project.ProjectKana = Blank(_kana.Text);
            _project.PartnerCode = partner.PartnerCode;
            _project.DeptCode = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;
            _project.ManagerUserId = (_manager.SelectedItem as User)?.UserId;
            _project.SiteAddress = Blank(_site.Text);
            _project.ContractAmount = ParseDecimal(_contract.Text);
            _project.ContractDate = _contractDate.Value.Date;
            _project.StartDate = _start.Value.Date;
            _project.EndDate = _end.Value.Date;
            _project.RecognitionMethod = _method.SelectedItem as string ?? Codes.RecogCompleted;
            _project.IsJv = _isJv.Checked;
            _project.JvShareRate = _isJv.Checked ? ParseDecimal(_jvRate.Text) : 100m;
            _project.IsSponsor = !_isJv.Checked || _isSponsor.Checked;
            _project.IsActive = _active.Checked;
            _project.Remarks = Blank(_remarks.Text);

            _project.JvMembers = CollectJvMembers();

            var issues = _session.Projects.Validate(_project, _isNew);
            if (issues.Any(i => i.IsError))
            {
                Ui.Warn(this, string.Join(Environment.NewLine,
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}")));
                return;
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Projects.Save(_session.CurrentUser, _project, _isNew));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private List<ProjectJvMember> CollectJvMembers()
    {
        var list = new List<ProjectJvMember>();
        if (!_isJv.Checked) return list;

        foreach (DataGridViewRow r in _jvGrid.Rows)
        {
            if (r.IsNewRow) continue;

            var name = r.Cells["Member"].Value?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;

            var display = r.Cells["Partner"].Value as string;
            var code = string.IsNullOrWhiteSpace(display) ? null : display.Split(' ')[0];

            list.Add(new ProjectJvMember
            {
                ProjectId = _project.ProjectId,
                PartnerCode = code,
                MemberName = name,
                ShareRate = ParseDecimal(r.Cells["Rate"].Value?.ToString()),
                IsSelf = r.Cells["Self"].Value is true,
                IsSponsor = r.Cells["Sponsor"].Value is true,
                Remarks = Blank(r.Cells["Remarks"].Value?.ToString()),
            });
        }

        return list;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
