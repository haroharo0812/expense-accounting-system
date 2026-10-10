using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Navigation;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 業務メニュー (ログイン直後の画面)。
/// 利用者が使える機能を、区分ごとに業務の流れの順でアイコンにして並べる。
/// 並びは <see cref="MenuLayout"/>、出す・出さないは左のメニューと同じく m_feature と利用者の表示設定で決まる。
/// </summary>
public sealed class BusinessMenuView : ViewBase
{
    private readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Ui.Surface };
    private readonly MenuBoard _board = new() { Location = new Point(0, 0) };

    public BusinessMenuView(Session session) : base(session)
    {
        Padding = new Padding(22, 18, 22, 6);

        _scroll.Controls.Add(_board);
        _scroll.Resize += (_, _) => FitBoard();
        _board.ItemClicked += key => RequestNavigate(key);

        Controls.Add(_scroll);
    }

    private void FitBoard()
    {
        // 縦スクロールバーの分を引いた幅に合わせる (横スクロールを出さない)
        var w = _scroll.ClientSize.Width - 2;
        if (w > 0 && _board.Width != w) _board.Width = w;
    }

    public override void ReloadData()
    {
        var user = Session.CurrentUser;
        var visible = Session.VisibleFeatures;
        var features = Session.Features.ListFeatures()
            .Where(f => visible.Contains(f.FeatureKey))
            .OrderBy(f => f.DisplayOrder)
            .ToList();

        var names = features.ToDictionary(f => f.FeatureKey, f => f.FeatureName);
        var descriptions = features
            .Where(f => !string.IsNullOrWhiteSpace(f.Description))
            .ToDictionary(f => f.FeatureKey, f => f.Description!);

        // ホーム (この画面・ダッシュボード・掲示板) は上の帯の近道に回す
        var groups = MenuLayout.Resolve(features.Select(f => f.FeatureKey).ToList(), includeHome: false)
            .Where(g => g.Id != "home")
            .ToList();

        var actions = new List<MenuBoard.QuickAction>();
        void Add(string key, string glyph, string text, bool emphasis = false)
        {
            if (visible.Contains(key)) actions.Add(new MenuBoard.QuickAction(key, glyph, text, emphasis));
        }
        Add(Codes.Features.ExpenseNew, MenuLayout.Glyphs.Add, "経費を申請する", emphasis: true);
        Add(Codes.Features.GeneralNew, MenuLayout.Glyphs.Folder, "稟議を申請する");
        Add(Codes.Features.Approval, MenuLayout.Glyphs.Check, "承認待ち");
        Add(Codes.Features.Dashboard, MenuLayout.Glyphs.Dashboard, "ダッシュボード");
        Add(Codes.Features.Board, MenuLayout.Glyphs.Message, "掲示板");

        var hour = DateTime.Now.Hour;
        var hello = hour < 11 ? "おはようございます" : hour < 18 ? "こんにちは" : "おつかれさまです";
        var company = Session.CurrentCompany?.CompanyName ?? Session.CompanyName;
        var subline = $"{DateTime.Today:yyyy年M月d日 (ddd)}   {company}   {user.DeptName} / {user.RoleName}";

        _board.SetContent($"{hello}、{user.UserName} さん", subline, actions, groups, names, descriptions);

        try
        {
            var waiting = Session.Report.GetDashboard(user).TotalApprovalWaitingCount;
            _board.SetBadge(Codes.Features.Approval, waiting);
        }
        catch
        {
            // 件数が取れなくてもメニューは使える
        }

        FitBoard();
    }
}
