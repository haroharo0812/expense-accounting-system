using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 手形・債権管理。
///
/// 受取手形・支払手形・でんさい・ファクタリングを 1 枚ずつ管理する。
/// 上に一覧、下に選んだ 1 枚の動き (履歴) と、行える操作を出す。
///
/// 操作は状態によって変わる。保有中のものだけが動かせて、
/// 決済・裏書・割引が済んだものは記録を見るだけになる。
/// </summary>
public sealed class NoteView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _events = Ui.Grid();

    private readonly ComboBox _kind = Ui.Combo(110);
    private readonly ComboBox _instrument = Ui.Combo(140);
    private readonly ComboBox _status = Ui.Combo(110);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly CheckBox _openOnly = new()
    {
        Text = "保有中だけ", AutoSize = true, Font = Ui.FontBase, Checked = true,
    };
    private readonly TextBox _keyword = Ui.Text(160);

    private readonly Label _summary = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true,
    };
    private readonly Label _detailHead = new()
    {
        Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true,
    };

    private readonly Button _receive = Ui.PrimaryButton("受取を登録", 110);
    private readonly Button _issue = Ui.NormalButton("振出を登録", 110);
    private readonly Button _settle = Ui.PrimaryButton("決済", 80);
    private readonly Button _discount = Ui.NormalButton("割引", 80);
    private readonly Button _endorse = Ui.NormalButton("裏書譲渡", 90);
    private readonly Button _factor = Ui.NormalButton("ファクタリング", 120);
    private readonly Button _dishonor = Ui.DangerButton("不渡", 70);
    private readonly Button _jump = Ui.NormalButton("期日の延期", 100);
    private readonly Button _cancel = Ui.DangerButton("取り消し", 90);

    private List<Note> _rows = new();
    private Note? _current;

    /// <summary>操作の段 (ボタンと件数)。狭い窓では折り返す。</summary>
    private WrapRows? _actionRows;
    private List<Partner> _partners = new();

    public NoteView(Session session) : base(session)
    {
        var header = Ui.PageHeader("手形・債権管理",
            "受取手形・支払手形・でんさい・ファクタリングを 1 枚ずつ管理します。期日までの動きはすべて記録に残ります。");

        /*--- 検索条件 ---*/
        var filter = FilterPanel();

        /*--- 一覧 ---*/
        _grid.Columns.AddRange(
            Ui.Col("NoteNo", "番号", 130),
            Ui.Col("Kind", "区分", 50),
            Ui.Col("Instrument", "種類", 100),
            Ui.Col("Partner", "取引先", 170),
            Ui.Col("DraftNo", "手形番号", 110),
            Ui.Col("IssueDate", "振出日", 90),
            Ui.Col("DueDate", "期日", 90),
            Ui.MoneyCol("Amount", "金額"),
            Ui.Col("Status", "状態", 80),
            Ui.Col("JournalNo", "発生仕訳", 130));

        _grid.SelectionChanged += (_, _) => LoadDetail();

        /*--- 履歴 ---*/
        _events.Columns.AddRange(
            Ui.Col("EventDate", "日付", 90),
            Ui.Col("EventType", "できごと", 100),
            Ui.MoneyCol("Amount", "金額"),
            Ui.MoneyCol("Fee", "手数料", 90),
            Ui.Col("Counter", "相手先", 150),
            Ui.Col("Bank", "口座", 110),
            Ui.Col("JournalNo", "仕訳", 130),
            Ui.Col("Remarks", "備考", 220));

        /*--- 操作 ---*/
        var actions = ActionPanel();

        var top = Ui.Card();
        top.Dock = DockStyle.Fill;
        top.Controls.Add(_grid);
        _grid.Dock = DockStyle.Fill;

        var bottom = Ui.Card("この証書の動き");
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = 210;

        /* C# 版の不具合を修正: 下の「この証書の動き」が 210 で固定のため、メイン画面を最小 (中の高さ 約 610) にすると
           一覧がほとんど見えなかった。高さに合わせて 150〜210 の間で縮める (広い窓では今までどおり 210)。 */
        Resize += (_, _) => bottom.Height = Math.Clamp((Height - 300) / 2, 150, 210);
        bottom.Controls.Add(_events);
        _events.Dock = DockStyle.Fill;

        /* Dock=Fill は最初に足す。あとから足す Top/Bottom に隠されるため */
        Controls.Add(top);
        Controls.Add(bottom);
        Controls.Add(OutputBar(_grid, ReportCatalog.NoteList,
            () => "手形・債権一覧",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_kind.Text}　{_instrument.Text}　{_status.Text}"));
        Controls.Add(actions);
        Controls.Add(filter);
        Controls.Add(header);

        WireActions();
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private Panel FilterPanel()
    {
        var p = new Panel
        {
            Dock = DockStyle.Top, Height = 62, BackColor = Color.White,
            Padding = new Padding(12, 8, 12, 8),
        };
        p.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        /* C# 版の不具合を修正: 1 段に並べると幅が 1460 ほど要り、「検索」ボタンが右端からはみ出していた。
           座標は今までと同じまま、入らない組だけ次の段へ折り返す (段が増えた分だけ高さも伸ばす)。 */
        _kind.Items.AddRange(new object[] { "すべて", "受取", "支払" });
        _kind.SelectedIndex = 0;
        _instrument.Items.AddRange(new object[] { "すべて", "手形", "でんさい", "ファクタリング", "小切手" });
        _instrument.SelectedIndex = 0;
        _status.Items.AddRange(new object[]
        {
            "すべて", "保有", "裏書譲渡", "割引", "譲渡", "決済済", "不渡", "取消",
        });
        _status.SelectedIndex = 0;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        _to.Value = DateTime.Today.AddYears(1);
        _keyword.PlaceholderText = "番号・振出人";

        var search = Ui.PrimaryButton("検索", 80);
        search.Click += (_, _) => ReloadData();

        new WrapRows(p, 62)
            .Add(156, (Ui.Caption("区分"), 0, 4), (_kind, 36, 0))
            .Add(186, (Ui.Caption("種類"), 0, 4), (_instrument, 36, 0))
            .Add(156, (Ui.Caption("状態"), 0, 4), (_status, 36, 0))
            .Add(260, (Ui.Caption("取引先"), 0, 4), (_partner, 50, 0))
            .Add(338, (Ui.Caption("期日"), 0, 4), (_from, 36, 0), (Ui.Value("〜"), 174, 4), (_to, 196, 0))
            .Add(100, (_openOnly, 0, 5))
            .Add(170, (_keyword, 0, 0))
            .Add(80, (search, 0, -1))
            .Arrange();

        return p;
    }

    private Panel ActionPanel()
    {
        var p = new Panel
        {
            Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface,
            Padding = new Padding(12, 7, 12, 7),
        };

        /* C# 版の不具合を修正: ボタンと件数を 1 段に並べると、狭い窓では右端からはみ出していた。
           広い窓では今までと同じ並び、入らなければ次の段へ折り返す。 */
        _actionRows = new WrapRows(p, 46) { Top = 7, RowStep = 38 };
        foreach (var b in new[]
        {
            _receive, _issue, _settle, _discount, _endorse, _factor, _jump, _dishonor, _cancel,
        })
        {
            _actionRows.Add(b.Width + 6, (b, 0, 0));
        }

        _actionRows.Add(() => _summary.PreferredWidth + 10, (_summary, 10, 7));
        _actionRows.Arrange();

        _detailHead.Location = new Point(14, 26);
        return p;
    }


    /// <summary>Excel 出力・印刷・レイアウトのボタンを置く 1 段。</summary>
    private Panel OutputBar(DataGridView grid, string reportKey, Func<string> title, Func<string?> note)
    {
        var p = new Panel
        {
            Dock = DockStyle.Bottom, Height = 46, BackColor = Ui.Surface,
            Padding = new Padding(0, 8, 0, 0),
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface,
        };
        flow.Controls.AddRange(ReportOutput.Buttons(this, Session, grid, reportKey, title, note));

        p.Controls.Add(flow);
        return p;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private void WireActions()
    {
        _receive.Click += (_, _) => OpenNew(Codes.NoteReceivable);
        _issue.Click += (_, _) => OpenNew(Codes.NotePayable);

        _settle.Click += (_, _) => OpenAction(NoteActionForm.Mode.Settle);
        _discount.Click += (_, _) => OpenAction(NoteActionForm.Mode.Discount);
        _endorse.Click += (_, _) => OpenAction(NoteActionForm.Mode.Endorse);
        _factor.Click += (_, _) => OpenAction(NoteActionForm.Mode.Factor);
        _dishonor.Click += (_, _) => OpenAction(NoteActionForm.Mode.Dishonor);
        _jump.Click += (_, _) => OpenAction(NoteActionForm.Mode.Jump);

        _cancel.Click += (_, _) =>
        {
            if (_current is null) return;
            if (!Ui.Confirm(this,
                $"{_current.NoteNo} を取り消します。\n\n" +
                "発生の仕訳は赤伝で戻り、消し込みも元に戻ります。よろしいですか。",
                "証書の取り消し")) return;

            if (TryRun(() => Session.Notes.Cancel(Session.CurrentUser, _current.NoteId, null)))
                ReloadData();
        };
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() =>
        {
            if (_partners.Count == 0)
            {
                _partners = Session.Master.ListPartners();
                _partner.Items.Clear();
                _partner.Items.Add("すべて");
                foreach (var p in _partners) _partner.Items.Add($"{p.PartnerCode} {p.PartnerName}");
                _partner.SelectedIndex = 0;
            }

            _rows = Session.Notes.Search(new NoteFilter
            {
                NoteKind = _kind.SelectedIndex switch
                {
                    1 => Codes.NoteReceivable,
                    2 => Codes.NotePayable,
                    _ => null,
                },
                InstrumentType = _instrument.SelectedIndex switch
                {
                    1 => Codes.InstBill,
                    2 => Codes.InstDensai,
                    3 => Codes.InstFactoring,
                    4 => Codes.InstCheck,
                    _ => null,
                },
                Status = _status.SelectedIndex switch
                {
                    1 => Codes.NoteHeld,
                    2 => Codes.NoteEndorsed,
                    3 => Codes.NoteDiscounted,
                    4 => Codes.NoteFactored,
                    5 => Codes.NoteSettled,
                    6 => Codes.NoteDishonored,
                    7 => Codes.NoteCanceled,
                    _ => null,
                },
                PartnerCode = _partner.SelectedIndex > 0
                    ? _partners[_partner.SelectedIndex - 1].PartnerCode : null,
                DueFrom = _from.Value.Date,
                DueTo = _to.Value.Date,
                Keyword = string.IsNullOrWhiteSpace(_keyword.Text) ? null : _keyword.Text.Trim(),
                OpenOnly = _openOnly.Checked,
            });
        });

        _grid.Rows.Clear();
        foreach (var n in _rows)
        {
            var i = Ui.AddRow(_grid,
                n.NoteNo, n.KindName, n.InstrumentName, n.PartnerName, n.DraftNo,
                n.IssueDate.ToString("yyyy-MM-dd"), n.DueDate.ToString("yyyy-MM-dd"),
                n.Amount, n.StatusName, n.JournalNo);

            /* 期日が過ぎているものは目に付くようにする */
            if (n.IsOverdue) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        var held = _rows.Where(r => r.IsOpen).ToList();
        var inAmount = held.Where(r => r.IsReceivable).Sum(r => r.Amount);
        var outAmount = held.Where(r => !r.IsReceivable).Sum(r => r.Amount);
        _summary.Text = $"{_rows.Count} 枚 (保有 {held.Count} 枚)   " +
                        $"受取 {inAmount:N0} 円 / 支払 {outAmount:N0} 円 / 差引 {inAmount - outAmount:N0} 円";
        _actionRows?.Arrange();

        LoadDetail();
    }

    private void LoadDetail()
    {
        _current = _grid.CurrentRow is { Index: >= 0 and var i } && i < _rows.Count
            ? _rows[i] : null;

        _events.Rows.Clear();

        if (_current is not null)
        {
            Run(() => _current = Session.Notes.Get(_current!.NoteId) ?? _current);

            foreach (var e in _current!.Events)
            {
                Ui.AddRow(_events,
                    e.EventDate.ToString("yyyy-MM-dd"), e.EventTypeName, e.Amount, e.FeeAmount,
                    e.CounterPartnerName, e.BankAccountName, e.JournalNo, e.Remarks);
            }
        }

        UpdateButtons();
    }

    /// <summary>状態に応じて、できる操作だけを押せるようにする。</summary>
    private void UpdateButtons()
    {
        var open = _current?.IsOpen == true;
        var receivable = open && _current!.IsReceivable;

        _settle.Enabled = open;
        _jump.Enabled = open;
        _cancel.Enabled = open;
        _discount.Enabled = receivable;
        _endorse.Enabled = receivable;
        _factor.Enabled = receivable;
        _dishonor.Enabled = receivable;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void OpenNew(string kind)
    {
        using var f = new NoteEditForm(Session, kind);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void OpenAction(NoteActionForm.Mode mode)
    {
        if (_current is null) return;

        using var f = new NoteActionForm(Session, _current, mode);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }
}
