using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class DashboardView : ViewBase
{
    private readonly FlowLayoutPanel _tiles = new()
    {
        Dock = DockStyle.Top,
        Height = 260,
        AutoScroll = false,
        BackColor = Ui.Surface,
        Padding = new Padding(0, 6, 0, 0),
    };

    private readonly DataGridView _recent = Ui.Grid();
    private readonly DataGridView _approval = Ui.Grid();
    private readonly Label _periodLabel = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    public DashboardView(Session session) : base(session)
    {
        var header = Ui.PageHeader("ダッシュボード", "自分の申請状況と、対応が必要な業務をまとめて表示します。");
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };

        /*--- 下段 : 2つのグリッド ---*/
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Ui.Surface,
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        split.Controls.Add(MakeGridCard("最近の自分の申請", _recent, "expense.list", "経費申請一覧へ"), 0, 0);
        split.Controls.Add(MakeGridCard("自分が承認するもの", _approval, Codes.Features.Approval, "承認画面へ"), 1, 0);

        _recent.Columns.AddRange(
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("RequestDate", "申請日", 90),
            Ui.Col("Title", "件名", 200),
            Ui.MoneyCol("TotalAmount", "金額"),
            Ui.Col("Status", "状態", 90));
        _recent.CellDoubleClick += (_, e) => OpenRecent(e.RowIndex);

        _approval.Columns.AddRange(
            Ui.Col("Kind", "区分", 70),
            Ui.Col("RequestNo", "申請番号", 130),
            Ui.Col("ApplicantName", "申請者", 90),
            Ui.Col("Title", "件名", 180),
            Ui.MoneyCol("TotalAmount", "金額"),
            Ui.Col("StepName", "ステップ", 100),
            Ui.Col("Elapsed", "経過", 60, rightAlign: true));
        _approval.CellDoubleClick += (_, e) => OpenApproval(e.RowIndex);

        body.Controls.Add(split);
        body.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Ui.Surface });
        body.Controls.Add(_tiles);
        body.Resize += (_, _) => FitTiles();

        Controls.Add(body);
        Controls.Add(header);
    }

    /*================================================================
     * タイルの領域の高さ
     *==============================================================*/

    /// <summary>タイル 1 枚の幅と高さ (余白を含む)。</summary>
    private const int TileW = 218 + 12, TileH = 108 + 12;

    /// <summary>
    /// タイルの領域を、必要な段数ぶんの高さにする。
    /// 今までは高さ 260 固定で、画面が狭いとタイルが 3 段以上になり、下の段が切れて見えなかった。
    /// 下の表が使えるだけの高さ (220) は残し、入りきらないときは段の切れ目で止めてスクロールさせる。
    /// </summary>
    private void FitTiles()
    {
        if (_tiles.Parent is not { } body || body.ClientSize.Width <= 0) return;

        int Needed(int width)
        {
            var n = _tiles.Controls.Count;
            if (n == 0) return 6;
            var perRow = Math.Max(1, width / TileW);
            return 6 + (n + perRow - 1) / perRow * TileH;
        }

        var available = body.ClientSize.Height - 8 - 220;
        var cap = Math.Max(available, TileH + 6);
        var needed = Needed(body.ClientSize.Width);
        if (needed > cap) needed = Needed(body.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);

        var target = Math.Max(needed, Math.Min(260, Math.Max(available, 0)));
        var scroll = target > cap;
        if (scroll) target = Math.Max(1, (cap - 6) / TileH) * TileH + 6;

        if (_tiles.AutoScroll != scroll) _tiles.AutoScroll = scroll;
        if (_tiles.Height != target) _tiles.Height = target;
    }

    private Control MakeGridCard(string title, DataGridView grid, string navKey, string linkText)
    {
        var card = Ui.Card(title);
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 0, 10, 0);

        var link = new LinkLabel
        {
            Text = linkText,
            Font = Ui.FontSub,
            AutoSize = true,
            Dock = DockStyle.Bottom,
            TextAlign = ContentAlignment.MiddleRight,
            LinkColor = Ui.Primary,
            Height = 22,
        };
        link.Click += (_, _) => RequestNavigate(navKey);

        card.Controls.Add(grid);
        card.Controls.Add(link);
        return card;
    }

    /*================================================================
     * タイル
     *==============================================================*/

    private Control MakeTile(string caption, string value, string? sub, Color color, string? navKey = null)
    {
        var p = new Panel
        {
            Width = 218,
            Height = 108,
            BackColor = Color.White,
            Margin = new Padding(0, 0, 12, 12),
            Cursor = navKey is null ? Cursors.Default : Cursors.Hand,
        };

        p.Paint += (s, e) =>
        {
            var panel = (Panel)s!;
            using var border = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(border, 0, 0, panel.Width - 1, panel.Height - 1);
            using var bar = new SolidBrush(color);
            e.Graphics.FillRectangle(bar, 0, 0, panel.Width, 4);

            using var capBrush = new SolidBrush(Ui.TextSub);
            e.Graphics.DrawString(caption, Ui.FontSub, capBrush, 14, 16);

            using var valBrush = new SolidBrush(color);
            e.Graphics.DrawString(value, Ui.FontBigNum, valBrush, 12, 36);

            if (sub is not null)
            {
                using var subBrush = new SolidBrush(Ui.TextSub);
                e.Graphics.DrawString(sub, Ui.FontSub, subBrush, 14, 82);
            }
        };

        if (navKey is not null) p.Click += (_, _) => RequestNavigate(navKey);
        return p;
    }

    /*================================================================
     * データ読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        var user = Session.CurrentUser;
        var s = Session.Report.GetDashboard(user);

        _tiles.Controls.Clear();

        _tiles.Controls.Add(MakeTile("承認待ち (自分の対応)", s.TotalApprovalWaitingCount.ToString("N0"),
            $"経費 {s.ApprovalWaitingCount} / 稟議等 {s.GeneralApprovalWaitingCount}",
            s.TotalApprovalWaitingCount > 0 ? Ui.Danger : Ui.Accent, Codes.Features.Approval));

        _tiles.Controls.Add(MakeTile("自分の経費申請 (承認中)", s.MyPendingCount.ToString("N0"), "件 が承認中",
            Ui.Primary, Codes.Features.ExpenseList));

        _tiles.Controls.Add(MakeTile("自分の稟議等 (承認中)", s.MyGeneralPendingCount.ToString("N0"), "件 が承認中",
            Ui.Primary, Codes.Features.GeneralList));

        _tiles.Controls.Add(MakeTile("差戻し", s.MyReturnedCount.ToString("N0"), "件 要修正",
            s.MyReturnedCount > 0 ? Ui.Warning : Ui.TextSub, Codes.Features.ExpenseList));

        _tiles.Controls.Add(MakeTile("下書き", (s.MyDraftCount + s.MyGeneralDraftCount).ToString("N0"), "件 未提出",
            Ui.TextSub, Codes.Features.ExpenseList));

        if (user.IsAccountingStaff)
        {
            _tiles.Controls.Add(MakeTile("仕訳未起票 (承認済)", s.UnjournalizedCount.ToString("N0"),
                $"{Ui.Yen(s.UnjournalizedAmount)} 円",
                s.UnjournalizedCount > 0 ? Ui.Warning : Ui.Accent, "acc.journalize"));

            _tiles.Controls.Add(MakeTile("未転記の仕訳", s.UnpostedJournalCount.ToString("N0"), "件",
                s.UnpostedJournalCount > 0 ? Ui.Warning : Ui.Accent, "acc.journal"));

            _tiles.Controls.Add(MakeTile("未払残高", Ui.Yen(s.OpenPayableAmount), $"{s.OpenPayableCount} 件",
                Ui.Primary, "acc.payable"));

            _tiles.Controls.Add(MakeTile("支払期日超過", s.OverduePayableCount.ToString("N0"), "件",
                s.OverduePayableCount > 0 ? Ui.Danger : Ui.Accent, "acc.payable"));
        }

        _tiles.Controls.Add(MakeTile("今月の経費申請", Ui.Yen(s.MonthExpenseAmount), s.CurrentPeriodLabel, Ui.Accent));
        FitTiles();

        /*--- 自分の申請 ---*/
        var mine = Session.Expense.Search(new Core.Services.ExpenseFilter { ApplicantUserId = user.UserId });
        _recent.Rows.Clear();
        foreach (var r in mine.Take(30))
        {
            var i = _recent.Rows.Add(r.RequestNo, r.RequestDate.ToString("yyyy/MM/dd"), r.Title, r.TotalAmount, r.StatusName);
            _recent.Rows[i].Tag = r.RequestId;
            if (r.Status == Codes.ReqReturned) _recent.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
            if (r.Status == Codes.ReqRejected) _recent.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        /*--- 承認待ち (経費精算と汎用申請をあわせて表示) ---*/
        _approval.Rows.Clear();

        void AddInbox(IEnumerable<ApprovalInboxItem> items, string kind, bool isExpense)
        {
            foreach (var a in items)
            {
                var i = _approval.Rows.Add(kind, a.RequestNo, a.ApplicantName, a.Title, a.TotalAmount,
                    a.StepName, a.ElapsedDays + "日");
                _approval.Rows[i].Tag = (isExpense, a.RequestId);
                if (a.ElapsedDays >= 5) _approval.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            }
        }

        AddInbox(Session.Expense.GetApprovalInbox(user), "経費", isExpense: true);
        AddInbox(Session.General.GetApprovalInbox(user), "稟議等", isExpense: false);
    }

    private void OpenRecent(int rowIndex)
    {
        if (rowIndex < 0 || _recent.Rows[rowIndex].Tag is not int id) return;
        OpenRequest(id);
    }

    private void OpenApproval(int rowIndex)
    {
        if (rowIndex < 0 || _approval.Rows[rowIndex].Tag is not ValueTuple<bool, int> tag) return;

        var (isExpense, id) = tag;
        Run(() =>
        {
            if (isExpense)
            {
                using var f = new ExpenseDetailForm(Session, id);
                f.ShowDialog(this);
            }
            else
            {
                using var f = new GeneralRequestDetailForm(Session, id);
                f.ShowDialog(this);
            }
            ReloadData();
        });
    }

    private void OpenRequest(int requestId)
    {
        Run(() =>
        {
            using var f = new ExpenseDetailForm(Session, requestId);
            f.ShowDialog(this);
            ReloadData();
        });
    }
}
