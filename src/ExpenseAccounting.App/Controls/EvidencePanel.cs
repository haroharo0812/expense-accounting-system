using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 証憑 (領収書・請求書などの添付) の一覧と操作。
///
/// 申請がまだ保存されていない (SourceId = 0) 状態でも追加操作を受け付け、
/// 保存後に <see cref="CommitPending"/> でまとめて登録する。
/// </summary>
public sealed class EvidencePanel : UserControl
{
    private readonly Session _session;
    private readonly string _sourceType;

    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly Button _add;
    private readonly Button _open;
    private readonly Button _openFolder;
    private readonly Button _remove;
    private readonly Button _lock;
    private readonly Button _unlock;
    private readonly Button _verify;

    private int _sourceId;
    private readonly List<PendingEvidence> _pending = new();

    private sealed record PendingEvidence(string FilePath, string StorageMode, bool LockAfter, string? Remarks);

    public EvidencePanel(Session session, string sourceType)
    {
        _session = session;
        _sourceType = sourceType;

        Dock = DockStyle.Fill;
        BackColor = Color.White;

        _grid.Columns.AddRange(
            Ui.Col("FileName", "ファイル名", 220),
            Ui.Col("Mode", "登録方法", 130),
            Ui.Col("Size", "サイズ", 80, rightAlign: true),
            Ui.Col("Lock", "フォルダ", 90),
            Ui.Col("RegisteredBy", "登録者", 90),
            Ui.Col("RegisteredAt", "登録日時", 130),
            Ui.Col("Path", "保存先", 300),
            Ui.Col("State", "状態", 200));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenFile(); };

        _add = Ui.PrimaryButton("証憑を添付", 110);
        _add.Click += (_, _) => AddEvidence();

        _open = Ui.NormalButton("開く", 80);
        _open.Click += (_, _) => OpenFile();

        _openFolder = Ui.NormalButton("フォルダを開く", 120);
        _openFolder.Click += (_, _) => OpenFolder();

        _remove = Ui.NormalButton("登録解除", 90);
        _remove.Click += (_, _) => RemoveEvidence();

        _lock = Ui.NormalButton("フォルダをロック", 130);
        _lock.Click += (_, _) => LockFolder();

        _unlock = Ui.NormalButton("ロック解除", 100);
        _unlock.Click += (_, _) => UnlockFolder();

        _verify = Ui.NormalButton("整合性チェック", 120);
        _verify.Click += (_, _) => Verify();

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 84,
            AutoSize = false,
            WrapContents = true,
            BackColor = Color.White,
            Padding = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.AddRange(new Control[] { _add, _open, _openFolder, _remove, _lock, _unlock, _verify });

        var summaryPanel = new Panel { Dock = DockStyle.Bottom, Height = 22, BackColor = Color.White };
        _summary.Location = new Point(2, 3);
        summaryPanel.Controls.Add(_summary);

        Controls.Add(_grid);
        Controls.Add(summaryPanel);
        Controls.Add(buttons);
    }

    /// <summary>編集不可にする (承認済みの申請など)。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(
        System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ReadOnlyMode { get; set; }

    public bool HasPending => _pending.Count > 0;

    /// <summary>表示対象を設定する。保存前は 0 を渡す。</summary>
    public void Bind(int sourceId)
    {
        _sourceId = sourceId;
        Reload();
    }

    /// <summary>保存後に、保留中の添付をまとめて登録する。</summary>
    public void CommitPending(int sourceId)
    {
        _sourceId = sourceId;
        if (_pending.Count == 0) return;

        var failures = new List<string>();

        foreach (var p in _pending.ToList())
        {
            try
            {
                var ev = _session.Evidence.Register(
                    _session.CurrentUser, _sourceType, sourceId, null, p.FilePath, p.StorageMode, p.Remarks);

                if (p.LockAfter) _session.Evidence.LockFolder(_session.CurrentUser, ev.EvidenceId);
            }
            catch (Exception ex)
            {
                failures.Add($"{Path.GetFileName(p.FilePath)} : {ex.Message}");
            }
        }

        _pending.Clear();

        if (failures.Count > 0)
            Ui.Warn(this, "一部の証憑を登録できませんでした。\n\n" + string.Join("\n", failures));

        Reload();
    }

    /*================================================================
     * 表示
     *==============================================================*/

    public void Reload()
    {
        _grid.Rows.Clear();

        var registered = new List<Evidence>();
        if (_sourceId > 0)
        {
            try
            {
                registered = _session.Evidence.List(_sourceType, _sourceId);
            }
            catch (Exception ex)
            {
                Ui.ShowException(this, ex);
            }
        }

        foreach (var e in registered)
        {
            var state = e.Exists ? "" : "ファイルが見つかりません";
            var i = _grid.Rows.Add(
                e.FileName, e.StorageModeName, e.SizeText,
                e.IsFolderLocked ? "ロック中" : "―",
                e.RegisteredByName ?? "", e.RegisteredAt.ToString("yyyy/MM/dd HH:mm"),
                e.FilePath, state);
            _grid.Rows[i].Tag = e;

            if (e.IsFolderLocked) _grid.Rows[i].Cells["Lock"].Style.ForeColor = Ui.Accent;
            if (!e.Exists) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        foreach (var p in _pending)
        {
            var info = new FileInfo(p.FilePath);
            var i = _grid.Rows.Add(
                info.Name,
                p.StorageMode == EvidenceStorage.Copy ? "保管フォルダへ取込" : "元の場所を参照",
                info.Exists ? $"{info.Length / 1024.0:0.#} KB" : "",
                p.LockAfter ? "保存後にロック" : "―",
                _session.CurrentUser.UserName, "(保存時に登録)",
                p.FilePath, "保存すると登録されます");
            _grid.Rows[i].Tag = p;
            _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
        }

        var locked = registered.Count(e => e.IsFolderLocked);
        _summary.Text = _sourceId == 0 && _pending.Count > 0
            ? $"添付予定 {_pending.Count} 件 (申請を保存すると登録されます)"
            : $"登録済み {registered.Count} 件" +
              (locked > 0 ? $" / フォルダロック {locked} 件" : "") +
              (_pending.Count > 0 ? $" / 添付予定 {_pending.Count} 件" : "");

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var selected = _grid.CurrentRow?.Tag;
        var evidence = selected as Evidence;

        _add.Enabled = !ReadOnlyMode;
        _open.Enabled = selected is not null;
        _openFolder.Enabled = selected is not null;
        _remove.Enabled = !ReadOnlyMode && selected is not null;
        _lock.Enabled = evidence is { IsFolderLocked: false };
        _unlock.Enabled = evidence is { IsFolderLocked: true } && _session.CurrentUser.IsAccountingStaff;
        _verify.Enabled = _sourceId > 0;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void AddEvidence()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "証憑ファイルの選択",
            Filter = "証憑ファイル (*.pdf;*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.xlsx;*.docx)|"
                   + "*.pdf;*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.xlsx;*.docx|すべてのファイル (*.*)|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var opt = new EvidenceAddForm(_session, dlg.FileNames);
        if (opt.ShowDialog(this) != DialogResult.OK) return;

        foreach (var path in dlg.FileNames)
        {
            if (_sourceId > 0)
            {
                try
                {
                    var ev = _session.Evidence.Register(
                        _session.CurrentUser, _sourceType, _sourceId, null, path, opt.StorageMode, opt.Remarks);

                    if (opt.LockFolder) _session.Evidence.LockFolder(_session.CurrentUser, ev.EvidenceId);
                }
                catch (Exception ex)
                {
                    Ui.ShowException(this, ex);
                }
            }
            else
            {
                _pending.Add(new PendingEvidence(path, opt.StorageMode, opt.LockFolder, opt.Remarks));
            }
        }

        Reload();
    }

    private void RemoveEvidence()
    {
        var tag = _grid.CurrentRow?.Tag;

        if (tag is PendingEvidence p)
        {
            _pending.Remove(p);
            Reload();
            return;
        }

        if (tag is not Evidence e)
        {
            Ui.Warn(this, "対象の証憑を選択してください。");
            return;
        }

        if (!Ui.Confirm(this, $"{e.FileName}\n\nこの証憑の登録を解除しますか?\n(ファイルの実体は削除しません)")) return;

        try
        {
            _session.Evidence.Remove(_session.CurrentUser, e.EvidenceId);
            Reload();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void OpenFile()
    {
        var path = _grid.CurrentRow?.Tag switch
        {
            Evidence e => e.FilePath,
            PendingEvidence p => p.FilePath,
            _ => null,
        };

        if (path is null) { Ui.Warn(this, "対象の証憑を選択してください。"); return; }
        if (!File.Exists(path)) { Ui.Warn(this, $"ファイルが見つかりません。\n{path}"); return; }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void OpenFolder()
    {
        var path = _grid.CurrentRow?.Tag switch
        {
            Evidence e => e.FolderPath,
            PendingEvidence p => Path.GetDirectoryName(p.FilePath),
            _ => null,
        };

        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
        {
            Ui.Warn(this, "フォルダが見つかりません。");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void LockFolder()
    {
        if (_grid.CurrentRow?.Tag is not Evidence e) { Ui.Warn(this, "対象の証憑を選択してください。"); return; }

        var error = EvidenceService.ValidateLockTarget(e.FolderPath);
        if (error is not null) { Ui.Warn(this, error); return; }

        var count = Directory.Exists(e.FolderPath) ? Directory.GetFiles(e.FolderPath).Length : 0;

        if (!Ui.Confirm(this,
            $"次のフォルダをロックします。\n\n{e.FolderPath}\n(このフォルダ内 {count} ファイル)\n\n" +
            "・Users グループに対して、書き込み・削除・属性変更を拒否します\n" +
            "・フォルダ内のファイルも同じ設定を継承します\n" +
            "・解除は経理・システム管理者のみ行えます\n\n実行してよろしいですか?", "フォルダのロック")) return;

        try
        {
            _session.Evidence.LockFolder(_session.CurrentUser, e.EvidenceId);
            Ui.Info(this, "フォルダをロックしました。");
            Reload();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void UnlockFolder()
    {
        if (_grid.CurrentRow?.Tag is not Evidence e) { Ui.Warn(this, "対象の証憑を選択してください。"); return; }

        using var dlg = new CommentForm("フォルダのロック解除",
            $"{e.FolderPath}\n\nロックを解除する理由を入力してください。(監査ログに記録されます)",
            required: true, okText: "解除する");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            _session.Evidence.UnlockFolder(_session.CurrentUser, e.EvidenceId, dlg.Comment);
            Ui.Info(this, "ロックを解除しました。");
            Reload();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Verify()
    {
        if (_sourceId == 0) return;

        try
        {
            var results = _session.Evidence.VerifyAll(_sourceType, _sourceId);
            if (results.Count == 0) { Ui.Info(this, "登録されている証憑がありません。"); return; }

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.Tag is not Evidence e) continue;
                var r = results.FirstOrDefault(x => x.Evidence.EvidenceId == e.EvidenceId);
                if (r is null) continue;

                row.Cells["State"].Value = r.Message;
                row.Cells["State"].Style.ForeColor = r.IsHealthy ? Ui.Accent : Ui.Danger;
            }

            var bad = results.Count(r => !r.IsHealthy);
            if (bad == 0) Ui.Info(this, $"{results.Count} 件すべて、登録時と同一のファイルであることを確認しました。");
            else Ui.Warn(this, $"{results.Count} 件中 {bad} 件に問題があります。一覧の「状態」列を確認してください。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}

/// <summary>証憑の登録方法を選ぶダイアログ。</summary>
public sealed class EvidenceAddForm : Form
{
    private readonly RadioButton _copy = new()
    {
        Text = "証憑保管フォルダへ取り込む (推奨)",
        Font = Ui.FontBase, AutoSize = true, Checked = true,
    };
    private readonly RadioButton _link = new()
    {
        Text = "選択した場所のファイルパスを登録する",
        Font = Ui.FontBase, AutoSize = true,
    };
    private readonly CheckBox _lock = new()
    {
        Text = "登録後、そのフォルダをロックする (書き込み・削除を拒否)",
        Font = Ui.FontBase, AutoSize = true,
    };
    private readonly TextBox _remarks = Ui.Text(430);
    private readonly Label _target = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
        Width = 470, Height = 52,
    };
    private readonly Label _warning = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false,
        Width = 470, Height = 52,
    };

    private readonly Session _session;
    private readonly string[] _files;

    public string StorageMode => _copy.Checked ? EvidenceStorage.Copy : EvidenceStorage.Link;
    public bool LockFolder => _lock.Checked;
    public string? Remarks => string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

    public EvidenceAddForm(Session session, string[] files)
    {
        _session = session;
        _files = files;

        Text = "証憑の登録方法";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 400);

        var y = 16;
        var head = Ui.Heading("証憑の登録方法");
        head.Location = new Point(20, y);
        Controls.Add(head);
        y += 40;

        var fileLabel = new Label
        {
            Text = files.Length == 1
                ? $"対象 : {Path.GetFileName(files[0])}"
                : $"対象 : {files.Length} ファイル",
            Font = Ui.FontBase, ForeColor = Ui.TextMain, AutoSize = false,
            Width = 470, Height = 20, Location = new Point(20, y),
        };
        Controls.Add(fileLabel);
        y += 28;

        _copy.Location = new Point(24, y);
        Controls.Add(_copy);
        y += 24;

        Controls.Add(new Label
        {
            Text = "システムの保管フォルダへコピーし、読み取り専用にします。元のファイルを移動・削除しても証憑は残ります。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
            Width = 450, Height = 32, Location = new Point(44, y),
        });
        y += 36;

        _link.Location = new Point(24, y);
        Controls.Add(_link);
        y += 24;

        Controls.Add(new Label
        {
            Text = "ファイルはその場に置いたまま、パスだけを登録します。共有フォルダで原本を管理している場合に使います。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false,
            Width = 450, Height = 32, Location = new Point(44, y),
        });
        y += 36;

        _lock.Location = new Point(24, y);
        Controls.Add(_lock);
        y += 26;

        _target.Location = new Point(44, y);
        Controls.Add(_target);
        y += 52;

        _warning.Location = new Point(44, y);
        Controls.Add(_warning);
        y += 46;

        var cap = Ui.Caption("備考");
        cap.Location = new Point(20, y + 4);
        Controls.Add(cap);
        _remarks.Location = new Point(66, y);
        Controls.Add(_remarks);

        var ok = Ui.PrimaryButton("登録する", 110);
        ok.Location = new Point(280, ClientSize.Height - 44);
        ok.Click += (_, _) => Commit();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(400, ClientSize.Height - 44);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;

        _copy.CheckedChanged += (_, _) => UpdateTarget();
        _link.CheckedChanged += (_, _) => UpdateTarget();
        _lock.CheckedChanged += (_, _) => UpdateTarget();
        UpdateTarget();
    }

    private void UpdateTarget()
    {
        var folder = _copy.Checked
            ? "(保存時に決まる証憑保管フォルダ)"
            : Path.GetDirectoryName(_files[0]) ?? "";

        _target.Text = $"ロック対象フォルダ : {folder}";
        _target.Visible = _lock.Checked;

        if (!_lock.Checked)
        {
            _warning.Text = "";
            return;
        }

        if (_copy.Checked)
        {
            _warning.ForeColor = Ui.TextSub;
            _warning.Text = "証憑保管フォルダは申請ごとに作られるため、他の業務ファイルには影響しません。";
            return;
        }

        var error = EvidenceService.ValidateLockTarget(Path.GetDirectoryName(_files[0]) ?? "");
        if (error is not null)
        {
            _warning.ForeColor = Ui.Danger;
            _warning.Text = "このフォルダはロックできません : " + error.Replace("\n", " ");
        }
        else
        {
            var count = Directory.GetFiles(Path.GetDirectoryName(_files[0])!).Length;
            _warning.ForeColor = Ui.Warning;
            _warning.Text = $"このフォルダ内の {count} ファイルすべてが書き込み・削除できなくなります。証憑専用のフォルダか確認してください。";
        }
    }

    private void Commit()
    {
        if (_lock.Checked && _link.Checked)
        {
            var folder = Path.GetDirectoryName(_files[0]) ?? "";
            var error = EvidenceService.ValidateLockTarget(folder);
            if (error is not null) { Ui.Warn(this, error); return; }

            if (!Ui.Confirm(this,
                $"次のフォルダをロックします。\n\n{folder}\n\n" +
                "フォルダ内のすべてのファイルが書き込み・削除できなくなります。\nよろしいですか?", "フォルダのロック")) return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
