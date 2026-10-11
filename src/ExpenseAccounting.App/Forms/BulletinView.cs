using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 掲示板。自分宛て (全社・部門・ロール・個人) のお知らせを読む画面。
/// 部門長以上は掲示の作成・公開もここから行う。
/// </summary>
public sealed class BulletinView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly RichTextBox _body = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        Font = Ui.FontBase,
        BackColor = Color.White,
    };
    private readonly Label _detailTitle = new() { Font = Ui.FontHeading, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _detailInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly ComboBox _category = Ui.Combo(140);
    private readonly TextBox _keyword = Ui.Text(200);
    private readonly CheckBox _unreadOnly = new() { Text = "未読のみ", AutoSize = true, Font = Ui.FontBase };
    private readonly CheckBox _allPosts = new() { Text = "自分宛て以外も表示", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<Bulletin> _rows = new();

    public BulletinView(Session session) : base(session)
    {
        var header = Ui.PageHeader("掲示板",
            "全社・部門・ロール・個人あてのお知らせです。宛先に含まれる掲示だけが表示されます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("分類"), x, 14); x += 40;
        _category.Items.AddRange(new object[] { "すべて", "お知らせ", "規程・通達", "システム連絡", "行事", "その他" });
        _category.SelectedIndex = 0;
        _category.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _category, x, 10); x += 152;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・本文";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 212;

        _unreadOnly.CheckedChanged += (_, _) => ReloadData();
        Add(filter, _unreadOnly, x, 14); x += 100;

        _allPosts.CheckedChanged += (_, _) => ReloadData();
        Add(filter, _allPosts, x, 14); x += 160;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        // 一覧 (左) と本文 (右) を横に並べる
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Ui.Surface,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));

        var listCard = Ui.Card();
        listCard.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Read", "既読", 58),
            Ui.Col("Importance", "重要度", 66),
            Ui.Col("Category", "分類", 90),
            Ui.Col("Title", "件名", 240),
            Ui.Col("Target", "宛先", 120),
            Ui.Col("Period", "掲載期間", 140),
            Ui.Col("Author", "作成者", 90),
            Ui.Col("Status", "状態", 72));
        _grid.SelectionChanged += (_, _) => ShowDetail();
        listCard.Controls.Add(_grid);

        var detailCard = Ui.Card("本文");
        detailCard.Dock = DockStyle.Fill;

        // 情報の行 (分類・期間・宛先・作成者) は 1 行で、本文欄が狭いと右が切れていた (C# 版の不具合を修正)。
        // 欄の幅で折り返すようにする (高さも 2 行分に広げた)
        var detailHeader = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Color.White, Padding = new Padding(6, 6, 0, 0) };
        _detailTitle.AutoSize = false;
        _detailTitle.AutoEllipsis = true;
        _detailTitle.Dock = DockStyle.Top;
        _detailTitle.Height = 32;
        _detailInfo.AutoSize = false;
        _detailInfo.Dock = DockStyle.Fill;
        detailHeader.Controls.Add(_detailInfo);
        detailHeader.Controls.Add(_detailTitle);

        detailCard.Controls.Add(_body);
        detailCard.Controls.Add(detailHeader);

        layout.Controls.Add(listCard, 0, 0);
        layout.Controls.Add(detailCard, 1, 0);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("掲示を作成", 110);
        newBtn.Click += (_, _) => NewBulletin();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var publishBtn = Ui.NormalButton("公開", 80);
        publishBtn.Click += (_, _) => Publish();

        var closeBtn = Ui.NormalButton("掲載終了", 100);
        closeBtn.Click += (_, _) => CloseBulletin();

        var readBtn = Ui.NormalButton("既読状況", 100);
        readBtn.Click += (_, _) => ShowReaders();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, publishBtn, closeBtn, readBtn, deleteBtn });

        _summary.Location = new Point(0, 14);
        var right = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 400, 48, 34);

        Controls.Add(layout);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private string? SelectedCategory => _category.SelectedIndex switch
    {
        1 => Codes.BoardNotice,
        2 => Codes.BoardRule,
        3 => Codes.BoardSystem,
        4 => Codes.BoardEvent,
        5 => Codes.BoardOther,
        _ => null,
    };

    public override void ReloadData()
    {
        _rows = Session.Bulletin.Search(Session.CurrentUser, new BulletinFilter
        {
            Category = SelectedCategory,
            Keyword = _keyword.Text.Trim(),
            MineOnly = !_allPosts.Checked,
            UnreadOnly = _unreadOnly.Checked,
            // 自分宛ての一覧は掲載中のものだけ。作成者向けの表示では下書きも見せる
            Status = _allPosts.Checked ? null : Codes.BoardPublished,
            IncludeExpired = _allPosts.Checked,
        });

        _grid.Rows.Clear();
        foreach (var b in _rows)
        {
            var i = _grid.Rows.Add(
                b.IsRead ? "" : "●", b.ImportanceName, b.CategoryName, b.Title,
                b.TargetText, b.PeriodText, b.CreatedByName ?? "", b.StatusName);
            _grid.Rows[i].Tag = b.BulletinId;

            if (!b.IsRead)
            {
                _grid.Rows[i].Cells["Read"].Style.ForeColor = Ui.Danger;
                _grid.Rows[i].Cells["Title"].Style.Font = Ui.FontBold;
            }

            _grid.Rows[i].Cells["Importance"].Style.ForeColor = b.Importance switch
            {
                Codes.ImpUrgent => Ui.Danger,
                Codes.ImpHigh => Ui.Warning,
                _ => Ui.TextSub,
            };

            if (b.IsPinned) _grid.Rows[i].Cells["Title"].Style.ForeColor = Ui.PrimaryDark;
            if (b.Status != Codes.BoardPublished) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var unread = _rows.Count(r => !r.IsRead);
        _summary.Text = $"{_rows.Count} 件" + (unread > 0 ? $"   未読 {unread} 件" : "   未読はありません");
        _summary.ForeColor = unread > 0 ? Ui.Danger : Ui.PrimaryDark;

        ShowDetail();
    }

    private Bulletin? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id) return null;
        return _rows.FirstOrDefault(r => r.BulletinId == id);
    }

    /// <summary>選んだ掲示の本文を出し、掲載中なら既読にする。</summary>
    private void ShowDetail()
    {
        var b = Selected();

        if (b is null)
        {
            _detailTitle.Text = "";
            _detailInfo.Text = "掲示を選ぶと本文が表示されます。";
            _body.Text = "";
            return;
        }

        _detailTitle.Text = b.Title;
        _detailInfo.Text = $"{b.CategoryName} / {b.ImportanceName}   {b.PeriodText}   "
            + $"宛先 : {b.TargetText}   作成 : {b.CreatedByName}";
        _body.Text = b.Body;

        if (!b.IsRead && b.IsPublished)
        {
            try
            {
                Session.Bulletin.MarkRead(Session.CurrentUser, b.BulletinId);
                b.IsRead = true;

                if (_grid.CurrentRow is { } row)
                {
                    row.Cells["Read"].Value = "";
                    row.Cells["Title"].Style.Font = Ui.FontBase;
                }

                var unread = _rows.Count(r => !r.IsRead);
                _summary.Text = $"{_rows.Count} 件" + (unread > 0 ? $"   未読 {unread} 件" : "   未読はありません");
                _summary.ForeColor = unread > 0 ? Ui.Danger : Ui.PrimaryDark;
            }
            catch (Exception)
            {
                // 既読の記録に失敗しても閲覧は妨げない
            }
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewBulletin()
    {
        Run(() =>
        {
            using var f = new BulletinEditForm(Session, BulletinService.CreateNew());
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) { Ui.Warn(this, "対象の掲示を選択してください。"); return; }

        Run(() =>
        {
            var b = Session.Bulletin.Get(Session.CurrentUser, row.BulletinId);
            if (b is null) { Ui.Warn(this, "掲示が見つかりません。"); return; }

            using var f = new BulletinEditForm(Session, b);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Publish()
    {
        if (Selected() is not { } row) { Ui.Warn(this, "対象の掲示を選択してください。"); return; }

        if (!Ui.Confirm(this,
            $"「{row.Title}」を公開します。" + Environment.NewLine
            + $"宛先 : {row.TargetText}" + Environment.NewLine + "よろしいですか?")) return;

        Run(() =>
        {
            Session.Bulletin.Publish(Session.CurrentUser, row.BulletinId);
            ReloadData();
        });
    }

    private void CloseBulletin()
    {
        if (Selected() is not { } row) { Ui.Warn(this, "対象の掲示を選択してください。"); return; }
        if (!Ui.Confirm(this, $"「{row.Title}」の掲載を終了します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Bulletin.Close(Session.CurrentUser, row.BulletinId);
            ReloadData();
        });
    }

    private void ShowReaders()
    {
        if (Selected() is not { } row) { Ui.Warn(this, "対象の掲示を選択してください。"); return; }

        Run(() =>
        {
            var detail = Session.Bulletin.Get(Session.CurrentUser, row.BulletinId);
            var readers = Session.Bulletin.ListReaders(row.BulletinId);
            var unread = Session.Bulletin.ListUnreadUsers(row.BulletinId);

            var lines = new List<string>
            {
                $"{row.Title}",
                "",
                $"既読 {readers.Count} 人 / 宛先 {detail?.TargetUserCount ?? 0} 人"
                    + (detail is null ? "" : $" ({detail.ReadRate:0.#}%)"),
                "",
                "── 既読 ──",
            };

            lines.AddRange(readers.Take(20).Select(r => $"　{r.DeptName} {r.UserName} ({r.ReadAt:MM/dd HH:mm})"));
            if (readers.Count == 0) lines.Add("　(まだいません)");

            lines.Add("");
            lines.Add("── 未読 ──");
            lines.AddRange(unread.Take(20).Select(u => $"　{u.DeptName} {u.UserName}"));
            if (unread.Count == 0) lines.Add("　(全員が読みました)");

            Ui.Info(this, string.Join(Environment.NewLine, lines), "既読状況");
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) { Ui.Warn(this, "対象の掲示を選択してください。"); return; }
        if (!Ui.Confirm(this, $"「{row.Title}」を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Bulletin.Delete(Session.CurrentUser, row.BulletinId);
            ReloadData();
        });
    }
}

/// <summary>掲示の作成・編集。宛先は複数指定できる。</summary>
public sealed class BulletinEditForm : Form
{
    private readonly Session _session;
    private readonly Bulletin _bulletin;

    private readonly TextBox _title = Ui.Text(520);
    private readonly ComboBox _category = Ui.Combo(160);
    private readonly ComboBox _importance = Ui.Combo(140);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly CheckBox _noEnd = new() { Text = "期限なし", AutoSize = true, Font = Ui.FontBase };
    private readonly CheckBox _pinned = new() { Text = "先頭に固定", AutoSize = true, Font = Ui.FontBase };
    private readonly CheckBox _ack = new() { Text = "既読の確認を求める", AutoSize = true, Font = Ui.FontBase };
    private readonly RichTextBox _body = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, BorderStyle = BorderStyle.None,
    };
    private readonly DataGridView _targets = Ui.Grid();

    public BulletinEditForm(Session session, Bulletin bulletin)
    {
        _session = session;
        _bulletin = bulletin;

        Text = bulletin.BulletinId == 0 ? "掲示の作成" : $"掲示の編集 - {bulletin.Title}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1040, 760);
        MinimumSize = new Size(900, 660);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildTargets());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("掲示",
            "宛先は複数指定できます。全社を選ぶと全員に、部門やロールを選ぶとその範囲に届きます。"));

        LoadBulletin();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("件名"), 16, y + 4);
        Add(top, _title, 90, y);
        y += 32;

        Add(top, Ui.Caption("分類"), 16, y + 4);
        _category.FormattingEnabled = true;
        _category.Items.AddRange(new object[]
        {
            Codes.BoardNotice, Codes.BoardRule, Codes.BoardSystem, Codes.BoardEvent, Codes.BoardOther,
        });
        _category.Format += (s, e) => e.Value = Codes.BoardCategoryName((string)e.ListItem!);
        Add(top, _category, 90, y);

        Add(top, Ui.Caption("重要度"), 270, y + 4);
        _importance.FormattingEnabled = true;
        _importance.Items.AddRange(new object[] { Codes.ImpNormal, Codes.ImpHigh, Codes.ImpUrgent });
        _importance.Format += (s, e) => e.Value = Codes.ImportanceName((string)e.ListItem!);
        Add(top, _importance, 330, y);

        Add(top, _pinned, 490, y + 4);
        Add(top, _ack, 590, y + 4);
        y += 32;

        Add(top, Ui.Caption("掲載期間"), 16, y + 4);
        Add(top, _from, 90, y);
        Add(top, Ui.Value("〜"), 228, y + 4);
        Add(top, _to, 252, y);
        _noEnd.CheckedChanged += (_, _) => _to.Enabled = !_noEnd.Checked;
        Add(top, _noEnd, 396, y + 4);

        return top;
    }

    private Panel BuildTargets()
    {
        var card = Ui.Card("宛先");
        card.Dock = DockStyle.Bottom;
        card.Height = 190;

        var typeCol = new DataGridViewComboBoxColumn
        {
            Name = "Type", HeaderText = "種別", Width = 100,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        typeCol.Items.AddRange(new object[] { "全社", "部門", "ロール", "個人" });

        var keyCol = new DataGridViewComboBoxColumn
        {
            Name = "Key", HeaderText = "宛先", Width = 300,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        // 部門・ロール・利用者をまとめて候補にする (種別で選び分ける)
        keyCol.Items.Add("");
        foreach (var d in _session.Master.ListDepartments())
            keyCol.Items.Add($"部門:{d.DeptCode} {d.DeptName}");
        foreach (var role in new[]
        {
            Codes.RoleEmployee, Codes.RoleManager, Codes.RoleAccounting, Codes.RoleExecutive, Codes.RoleAdmin,
        })
        {
            keyCol.Items.Add($"ロール:{role} {Codes.RoleName(role)}");
        }
        foreach (var u in _session.Master.ListUsers())
            keyCol.Items.Add($"個人:{u.UserId} {u.UserName}");

        _targets.Columns.AddRange(typeCol, keyCol, Ui.Col("Note", "説明", 380));
        // C# 版の不具合を修正: Ui.Grid() の ReadOnly = true のままで、宛先の行を追加・編集できなかった。
        // 種別と宛先は編集できるようにする (説明は自動で入るので読み取り専用のまま。
        // 表全体の ReadOnly を外すと列の ReadOnly も外れるため、列の設定より先に外す)。
        _targets.ReadOnly = false;
        _targets.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _targets.Columns["Note"]!.ReadOnly = true;
        _targets.AllowUserToAddRows = true;
        _targets.AllowUserToDeleteRows = true;
        _targets.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _targets.DataError += (_, e) => e.ThrowException = false;
        _targets.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_targets.IsCurrentCellDirty) _targets.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _targets.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateTargetNote(e.RowIndex); };

        card.Controls.Add(_targets);
        return card;
    }

    private Control BuildBody()
    {
        var card = Ui.Card("本文");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_body);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save(publish: false);

        var savePublish = Ui.PrimaryButton("保存して公開", 130);
        savePublish.Click += (_, _) => Save(publish: true);

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, savePublish, close });
        bottom.Controls.Add(flow);
        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private void LoadBulletin()
    {
        _title.Text = _bulletin.Title;
        _body.Text = _bulletin.Body;
        _category.SelectedItem = _bulletin.Category;
        if (_category.SelectedIndex < 0) _category.SelectedIndex = 0;
        _importance.SelectedItem = _bulletin.Importance;
        if (_importance.SelectedIndex < 0) _importance.SelectedIndex = 0;
        _from.Value = _bulletin.PublishFrom;
        _noEnd.Checked = _bulletin.PublishTo is null;
        _to.Value = _bulletin.PublishTo ?? DateTime.Today.AddMonths(1);
        _to.Enabled = !_noEnd.Checked;
        _pinned.Checked = _bulletin.IsPinned;
        _ack.Checked = _bulletin.RequiresAck;

        _targets.Rows.Clear();
        foreach (var t in _bulletin.Targets)
        {
            var type = Codes.TargetTypeName(t.TargetType);
            var key = t.TargetType switch
            {
                Codes.TargetAll => "",
                Codes.TargetDept => $"部門:{t.TargetKey} {t.TargetName}",
                Codes.TargetRole => $"ロール:{t.TargetKey} {t.TargetName}",
                _ => $"個人:{t.TargetKey} {t.TargetName}",
            };
            _targets.Rows.Add(type, key, t.DisplayName);
        }
    }

    private void UpdateTargetNote(int rowIndex)
    {
        var row = _targets.Rows[rowIndex];
        if (row.IsNewRow) return;

        var type = row.Cells["Type"].Value?.ToString();
        var key = row.Cells["Key"].Value?.ToString();

        row.Cells["Note"].Value = type switch
        {
            "全社" => "全利用者に届きます",
            "部門" => string.IsNullOrWhiteSpace(key) ? "部門を選んでください" : $"{key} に所属する人",
            "ロール" => string.IsNullOrWhiteSpace(key) ? "ロールを選んでください" : $"{key} の人",
            "個人" => string.IsNullOrWhiteSpace(key) ? "利用者を選んでください" : key,
            _ => "",
        };
    }

    private void Save(bool publish)
    {
        try
        {
            _bulletin.Title = _title.Text.Trim();
            _bulletin.Body = _body.Text.Trim();
            _bulletin.Category = _category.SelectedItem as string ?? Codes.BoardNotice;
            _bulletin.Importance = _importance.SelectedItem as string ?? Codes.ImpNormal;
            _bulletin.PublishFrom = _from.Value.Date;
            _bulletin.PublishTo = _noEnd.Checked ? null : _to.Value.Date;
            _bulletin.IsPinned = _pinned.Checked;
            _bulletin.RequiresAck = _ack.Checked;
            _bulletin.Targets = CollectTargets();

            var issues = _session.Bulletin.Validate(_bulletin);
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

            Ui.Busy(this, () =>
            {
                var id = _session.Bulletin.Save(_session.CurrentUser, _bulletin);
                if (publish) _session.Bulletin.Publish(_session.CurrentUser, id);
            });

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private List<BulletinTarget> CollectTargets()
    {
        var list = new List<BulletinTarget>();

        foreach (DataGridViewRow r in _targets.Rows)
        {
            if (r.IsNewRow) continue;

            var type = r.Cells["Type"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(type)) continue;

            if (type == "全社")
            {
                list.Add(new BulletinTarget { TargetType = Codes.TargetAll });
                continue;
            }

            var display = r.Cells["Key"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(display) || !display.Contains(':')) continue;

            var body = display[(display.IndexOf(':') + 1)..];
            var key = body.Split(' ')[0];

            list.Add(new BulletinTarget
            {
                TargetType = type switch
                {
                    "部門" => Codes.TargetDept,
                    "ロール" => Codes.TargetRole,
                    _ => Codes.TargetUser,
                },
                TargetKey = key,
            });
        }

        return list;
    }
}
