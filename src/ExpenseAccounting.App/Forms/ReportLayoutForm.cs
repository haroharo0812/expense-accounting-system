using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 帳票レイアウトの設定 (帳票の画面から開くほう)。
/// 開いた画面の帳票に固定して出すので、帳票の選択は動かせない。
/// </summary>
public sealed class ReportLayoutForm : Form
{
    public ReportLayoutForm(Session session, string reportKey)
    {
        Text = $"帳票レイアウト設定 - {ReportCatalog.NameOf(reportKey)}";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(1000, 620);
        Size = new Size(1180, 700);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        Padding = new Padding(16, 12, 16, 12);
        ShowInTaskbar = false;
        MinimizeBox = false;

        var editor = new ReportLayoutEditor(session, reportKey);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Ui.Surface };
        var close = Ui.NormalButton("閉じる", 100);
        close.Dock = DockStyle.Right;
        close.Click += (_, _) => Close();
        bottom.Controls.Add(close);

        Controls.Add(editor);
        Controls.Add(bottom);

        CancelButton = close;
    }
}

/// <summary>
/// 帳票レイアウトの設定 (メニューから開くほう)。
/// こちらは帳票を選べる。まとめて整えたいときに使う。
/// </summary>
public sealed class ReportLayoutView : ViewBase
{
    public ReportLayoutView(Session session) : base(session)
    {
        var header = Ui.PageHeader("帳票レイアウト設定",
            "帳票ごとに、出す列・順序・幅・寄せ・書式と、用紙や余白を決めます。"
            + "ここで決めた形が、Excel 出力と印刷の両方に効きます。");

        Controls.Add(new ReportLayoutEditor(session));
        Controls.Add(header);
    }
}
