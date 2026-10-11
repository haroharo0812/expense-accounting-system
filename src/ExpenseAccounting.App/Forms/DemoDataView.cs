using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// デモデータ切替。
///
/// できることは 2 つ。
///   ・建設業 29 業種から選んで、その業種のデモに入れ替える
///   ・伝票データを全部消して、本番として使い始める状態にする
///
/// 消す操作は取り返しがつかないので、
///   1. 何がどれだけ消えるかを先に一覧で見せる
///   2. 決められた語を入力させる
/// の 2 段にしてある。確認のダイアログだけでは、押し慣れた人ほど素通りする。
///
/// マスタ (科目・部門・取引先・商品・利用者) は消さない。
/// 消してしまうと、次にデモを入れることも本番を始めることもできなくなる。
/// </summary>
public sealed class DemoDataView : ViewBase
{
    private readonly DataGridView _counts = Ui.Grid();
    private readonly DataGridView _types = Ui.Grid();
    private readonly DataGridView _history = Ui.Grid();

    private readonly Label _state = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _rows = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _warning = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false,
        Dock = DockStyle.Top, Height = 34, Padding = new Padding(2, 6, 2, 0),
    };

    private readonly TextBox _note = Ui.Text(320);

    private readonly Panel _countCard = Ui.Card("いま入っている伝票データ (切り替えると、ここが消えます)");
    private readonly Panel _historyCard = Ui.Card("切り替えた記録");

    private DemoState _current = new();
    private List<(ConstructionDemoPreset Preset, bool HasMaster)> _presets = new();

    public DemoDataView(Session session) : base(session)
    {
        var header = Ui.PageHeader("デモデータ切替",
            "建設業 29 業種から選んでデモを入れ替えます。"
            + "データ無し (本番開始) への切替もここで行います。マスタは消しません。");

        /*--- 操作 ---*/
        var apply = Ui.PrimaryButton("この業種のデモにする", 190);
        apply.Click += (_, _) => ApplyConstruction();

        var clear = Ui.DangerButton("データ無しにする", 160);
        clear.Click += (_, _) => Clear();

        var reload = Ui.NormalButton("最新にする", 110);
        reload.Click += (_, _) => ReloadData();

        var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[] { apply, clear, Cap("メモ"), _note, reload });
        bar.Controls.Add(flow);

        var right = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = Color.White };
        _state.Location = new Point(0, 4);
        _rows.Location = new Point(0, 24);
        right.Controls.Add(_state);
        right.Controls.Add(_rows);
        bar.Controls.Add(right);
        _relayouts.Add(G9bLayout.ResponsiveBar(bar, flow, right, 48, 400, 46));

        /*--- 業種 ---*/
        _types.Columns.AddRange(
            Ui.Col("Code", "業種", 60),
            Ui.Col("Name", "業種名", 220),
            Ui.Col("Projects", "工事", 60, rightAlign: true, format: "#,##0"),
            Ui.MoneyCol("Contract", "受注金額の合計", 150),
            Ui.Col("Sample", "作る工事の例", 320),
            Ui.Col("Master", "マスタ", 80));

        var typeCard = Ui.Card("建設業 29 業種 (建設業法の許可業種)");
        typeCard.Dock = DockStyle.Fill;
        typeCard.Controls.Add(_types);

        /*--- いまの件数 ---*/
        _counts.Columns.AddRange(
            Ui.Col("Feature", "機能", 220),
            Ui.Col("Table", "テーブル", 200),
            Ui.Col("Rows", "行数", 110, rightAlign: true, format: "#,##0"));

        var countCard = _countCard;
        countCard.Dock = DockStyle.Right;
        countCard.Width = 560;
        countCard.Controls.Add(_counts);

        var top = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };
        top.Controls.Add(typeCard);
        top.Controls.Add(countCard);

        /*--- 記録 ---*/
        _history.Columns.AddRange(
            Ui.Col("At", "日時", 140),
            Ui.Col("Action", "操作", 70),
            Ui.Col("Mode", "内容", 160),
            Ui.Col("Type", "業種", 180),
            Ui.Col("Deleted", "削除", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Inserted", "投入", 100, rightAlign: true, format: "#,##0"),
            Ui.Col("Note", "メモ", 260),
            Ui.Col("User", "実施者", 110));

        var historyCard = _historyCard;
        historyCard.Dock = DockStyle.Bottom;
        historyCard.Height = 200;
        historyCard.Controls.Add(_history);

        Controls.Add(top);
        Controls.Add(historyCard);
        Controls.Add(_warning);
        Controls.Add(bar);
        Controls.Add(header);

        Resize += (_, _) => Relayout();
    }


    /*--- 幅・高さに合わせた組み替え ---*/

    private readonly List<Action<int>> _relayouts = new();

    /// <summary>
    /// 幅・高さに合わせて組み替える。
    /// C# 版の不具合を修正: 以前は狭い画面 (メイン画面の最小 1180×720) で、右の集計が最後のボタンに重なり、
    /// 下の一覧が見えなくなっていた。
    /// </summary>
    private void Relayout()
    {
        var w = ClientSize.Width - Padding.Horizontal;
        var h = ClientSize.Height - Padding.Vertical;
        if (w <= 0 || h <= 0) return;
        foreach (var r in _relayouts) r(w);
        /* 狭い画面では件数の欄を細くして、業種の一覧が読めるようにする (広いときは 560) */
        _countCard.Width = Math.Min(560, w * 45 / 100);
        _historyCard.Height = G9bLayout.Scale(h, 578, 130, 828, 200);
    }

    private static Label Cap(string text) => new()
    {
        Text = text, Font = Ui.FontBase, ForeColor = Ui.TextSub,
        AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() =>
        {
            _current = Session.DemoData.GetState();
            _presets = Session.DemoData.ListConstructionTypes();
        });

        FillTypes();
        FillCounts();
        FillHistory();

        _state.Text = _current.Label;
        _rows.Text = _current.IsEmpty
            ? "伝票データはありません (本番として使い始められます)"
            : $"伝票データ {_current.TransactionRows:N0} 行"
              + (_current.LastAppliedAt is { } at ? $" ／ 最終切替 {at:yyyy/MM/dd HH:mm}" : "");

        _warning.Text = Session.CurrentUser.IsAdmin
            ? "切り替えると、いま入っている伝票データは消えます。元に戻すことはできません。"
            : "デモデータの切替はシステム管理者だけが行えます。";
        _warning.ForeColor = Session.CurrentUser.IsAdmin ? Ui.Warning : Ui.Danger;
    }

    private void FillTypes()
    {
        _types.Rows.Clear();

        foreach (var (preset, hasMaster) in _presets)
        {
            var index = Ui.AddRow(_types,
                preset.ConstTypeCode, preset.ConstTypeName, preset.Projects.Length,
                preset.TotalContract,
                string.Join(" / ", preset.Projects.Take(2).Select(p => p.Name)),
                hasMaster ? "あり" : "なし");

            if (preset.ConstTypeCode == _current.ConstTypeCode)
            {
                _types.Rows[index].DefaultCellStyle.BackColor = Ui.PrimaryLight;
                _types.Rows[index].Selected = true;
            }

            // マスタに無い業種はデモを入れられない
            if (!hasMaster) _types.Rows[index].Cells["Master"].Style.ForeColor = Ui.Danger;
        }
    }

    private void FillCounts()
    {
        _counts.Rows.Clear();

        foreach (var c in _current.Counts.Where(c => c.RowCount > 0))
            Ui.AddRow(_counts, c.FeatureName, c.TableName, c.RowCount);

        if (_counts.Rows.Count == 0)
            Ui.AddRow(_counts, "(伝票データはありません)", "", 0);
    }

    private void FillHistory()
    {
        _history.Rows.Clear();

        List<DemoHistory> rows = new();
        Run(() => rows = Session.DemoData.ListHistory());

        foreach (var h in rows)
        {
            Ui.AddRow(_history,
                h.AppliedAt.ToString("yyyy/MM/dd HH:mm"), h.ActionName, h.ModeName,
                h.ConstTypeName ?? "", h.DeletedRows, h.InsertedRows,
                h.Note ?? "", h.AppliedByName ?? "");
        }
    }

    /*================================================================
     * 切替
     *==============================================================*/

    private ConstructionDemoPreset? Selected()
    {
        var index = _types.CurrentRow?.Index ?? -1;
        return index >= 0 && index < _presets.Count ? _presets[index].Preset : null;
    }

    private void ApplyConstruction()
    {
        var preset = Selected();
        if (preset is null) { Ui.Warn(this, "業種を選んでください。"); return; }

        if (!Ui.Confirm(this,
            $"デモデータを「{preset.ConstTypeName}」に入れ替えます。\n\n"
            + $"・いま入っている伝票データ {_current.TransactionRows:N0} 行を消します\n"
            + $"・{preset.ConstTypeName} の工事 {preset.Projects.Length} 件と実行予算・原価・出来高を作ります\n\n"
            + "元に戻すことはできません。よろしいですか。"))
            return;

        DemoSwitchResult? result = null;
        if (!TryRun(() => result = Session.DemoData.ApplyConstruction(
                Session.CurrentUser, preset.ConstTypeCode, Note())))
            return;

        ShowResult(result!, $"「{preset.ConstTypeName}」のデモに入れ替えました。");
        _note.Clear();
        ReloadData();
    }

    private void Clear()
    {
        var keyword = Session.Config.TryGetValue(Codes.CfgDemoClearKeyword, out var k) && k.Length > 0
            ? k : "削除";

        using var form = new DemoClearForm(_current, keyword);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        DemoSwitchResult? result = null;
        if (!TryRun(() => result = Session.DemoData.Clear(
                Session.CurrentUser, form.Confirmation, Note(), form.ClearAuditLog)))
            return;

        ShowResult(result!, "伝票データを消しました。本番として使い始められます。");
        _note.Clear();
        ReloadData();
    }

    private string? Note() => _note.Text.Trim().Length == 0 ? null : _note.Text.Trim();

    private void ShowResult(DemoSwitchResult result, string title)
    {
        var text = title + "\n\n" + result.Summary;

        if (result.Created.Count > 0)
            text += "\n\n作ったもの\n" + string.Join("\n", result.Created.Take(10));

        if (result.Warnings.Count > 0)
            text += "\n\n注意\n" + string.Join("\n", result.Warnings.Take(10));

        Ui.Info(this, text);
    }
}

/// <summary>
/// 伝票データを消す前の確認。
///
/// 決められた語を入力させる。
/// 「はい / いいえ」だけだと、押し慣れた人ほど中身を読まずに押す。
/// </summary>
public sealed class DemoClearForm : Form
{
    private readonly TextBox _input = Ui.Text(200);
    private readonly Button _ok;
    private readonly string _keyword;
    private readonly CheckBox _audit = new()
    {
        Text = "監査ログも消す (通常は残します)", Font = Ui.FontBase, AutoSize = true,
    };

    public string Confirmation => _input.Text;
    public bool ClearAuditLog => _audit.Checked;

    public DemoClearForm(DemoState state, string keyword)
    {
        _keyword = keyword;

        Text = "伝票データを消す";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(720, 520);
        MinimumSize = new Size(680, 480);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;

        var grid = Ui.Grid();
        grid.Dock = DockStyle.Fill;
        grid.Columns.AddRange(
            Ui.Col("Feature", "機能", 220),
            Ui.Col("Table", "テーブル", 190),
            Ui.Col("Rows", "消える行数", 110, rightAlign: true, format: "#,##0"));

        foreach (var c in state.Counts.Where(c => c.RowCount > 0))
            Ui.AddRow(grid, c.FeatureName, c.TableName, c.RowCount);

        var card = Ui.Card("これから消えるもの");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 130, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var message = new Label
        {
            Text = $"伝票データ {state.TransactionRows:N0} 行を消します。元に戻すことはできません。\n"
                 + $"続ける場合は、下の欄に「{keyword}」と入力してください。",
            Font = Ui.FontBase, ForeColor = Ui.Danger, AutoSize = false,
            Dock = DockStyle.Top, Height = 44,
        };

        _ok = Ui.DangerButton("消す", 100);
        _ok.Enabled = false;
        _ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var cancel = Ui.NormalButton("やめる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        _input.TextChanged += (_, _) => _ok.Enabled = _input.Text.Trim() == _keyword;

        var flow = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { _input, _ok, cancel });

        bottom.Controls.Add(flow);
        /* C# 版の不具合を修正: 位置を指定しておらず (0,0) で上の文に重なっていた。文の下に置く */
        _audit.Location = new Point(0, 58);
        bottom.Controls.Add(_audit);
        bottom.Controls.Add(message);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(Ui.PageHeader("伝票データを消す",
            "マスタ (科目・部門・取引先・商品・利用者) は消しません。"));
    }
}
