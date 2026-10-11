using ExpenseAccounting.App.Controls;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G3 (見積・発注・請求・入金) の画面。通常の大きさと最小の窓の両方で開いて撮り、
/// 検索条件・下のボタン列が重ならないこと、編集画面の証憑欄に添付ファイルの一覧が見えることを確かめる。
/// </summary>
public class G3UiTests
{
    private static readonly Lazy<Session> S = new(() => UiHarness.Session("keiri"));

    private static IEnumerable<(string Name, Func<ViewBase> Create)> Views(Session s) => new (string, Func<ViewBase>)[]
    {
        ("見積一覧", () => new QuotationListView(s)),
        ("発注一覧", () => new PurchaseOrderListView(s)),
        ("請求一覧", () => new InvoiceListView(s)),
        ("入金一覧", () => new ReceiptListView(s)),
    };

    [Fact]
    public void 一覧画面を通常の大きさと最小の窓で開ける()
    {
        var s = S.Value;
        foreach (var (name, create) in Views(s))
        {
            Assert.Empty(UiHarness.OpenView(s, create, "G3_" + name));
            Assert.Empty(UiHarness.OpenView(s, create, "G3_最小_" + name, UiHarness.MinViewWidth, UiHarness.MinViewHeight));
        }
    }

    /// <summary>折り返して並べる行の中で、部品どうしが重ならず、行からはみ出さない。</summary>
    [Theory]
    [InlineData(UiHarness.MinViewWidth, UiHarness.MinViewHeight)]
    [InlineData(1180, 720)]
    [InlineData(1440, 860)]
    public void 検索条件とボタン列が重ならない(int width, int height)
    {
        var s = S.Value;
        foreach (var (name, create) in Views(s))
        {
            var problems = UiHarness.OnSta(() =>
            {
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(width, height), ShowInTaskbar = false,
                };
                var view = create();
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();

                var list = new List<string>();
                var rows = view.Controls.OfType<FlowLayoutPanel>().Where(f => f.AutoSize && f.WrapContents).ToList();
                Assert.Equal(2, rows.Count);   // 検索条件と下のボタン列
                foreach (var row in rows)
                {
                    var kids = row.Controls.Cast<Control>().Where(c => c.Visible).ToList();
                    foreach (var k in kids)
                    {
                        if (k.Left < 0 || k.Right > row.ClientSize.Width || k.Bottom > row.ClientSize.Height)
                            list.Add($"{name} {width}: はみ出し {k.Bounds} / {row.ClientSize}");
                    }
                    for (var i = 0; i < kids.Count; i++)
                        for (var j = i + 1; j < kids.Count; j++)
                            if (kids[i].Bounds.IntersectsWith(kids[j].Bounds))
                                list.Add($"{name} {width}: 重なり {kids[i].Bounds} {kids[j].Bounds}");
                }

                // 一覧の表が見えている (検索条件・ボタン列に押しつぶされていない)
                var grid = FindAll<DataGridView>(view).First();
                if (grid.Height < 120) list.Add($"{name} {width}: 一覧の高さが {grid.Height}");
                host.Close();
                return list;
            });
            Assert.Empty(problems);
        }
    }

    [Fact]
    public void 見積一覧の有効期限と発注一覧の見積番号が切れない()
    {
        var s = S.Value;
        UiHarness.OnSta(() =>
        {
            using var q = new QuotationListView(s);
            using var o = new PurchaseOrderListView(s);
            var qGrid = FindAll<DataGridView>(q).First();
            var oGrid = FindAll<DataGridView>(o).First();
            using var g = qGrid.CreateGraphics();
            var need = TextRenderer.MeasureText(g, "2026/09/28 (期限切れ)", Ui.FontBold).Width + 12;
            Assert.True(qGrid.Columns["Valid"]!.Width >= need, $"有効期限の列 {qGrid.Columns["Valid"]!.Width} < {need}");
            var quote = TextRenderer.MeasureText(g, "QUO-202608-0001", Ui.FontBase).Width + 12;
            Assert.True(oGrid.Columns["Quotation"]!.Width >= quote, $"見積の列 {oGrid.Columns["Quotation"]!.Width} < {quote}");
            Assert.True(oGrid.Columns["Request"]!.Width >= quote, $"根拠の申請の列 {oGrid.Columns["Request"]!.Width} < {quote}");
        });
    }

    /*================================================================
     * 編集画面 : 証憑欄に一覧が見える
     *==============================================================*/

    private static void AssertEvidenceListVisible(Form form)
    {
        var panel = FindAll<EvidencePanel>(form).Single();
        var grid = FindAll<DataGridView>(panel).Single();
        // 見出し (32) と 1 行 (26) 以上が見えること
        Assert.True(grid.Height >= 58, $"証憑の一覧の高さが {grid.Height}");
        // 画面の中に収まっている
        var bottom = form.PointToClient(grid.Parent!.PointToScreen(new Point(0, grid.Bottom))).Y;
        Assert.True(bottom <= form.ClientSize.Height, $"証憑の一覧が画面の外 ({bottom} > {form.ClientSize.Height})");
    }

    [Fact]
    public void 見積の編集画面で証憑の一覧が見える()
    {
        var s = S.Value;
        var existing = s.Quotation.Search(new ProcurementFilter()).First();
        var full = s.Quotation.Get(existing.QuotationId)!;
        Assert.Empty(UiHarness.OpenDialog(() => new QuotationEditForm(s, full), f => AssertEvidenceListVisible(f), "G3_見積の編集"));
        Assert.Empty(UiHarness.OpenDialog(() => new QuotationEditForm(s, new Quotation { QuotationDate = DateTime.Today, Status = Codes.QuoReceived }),
            f => AssertEvidenceListVisible(f), "G3_見積の登録"));
    }

    [Fact]
    public void 発注の編集画面で証憑の一覧が見える()
    {
        var s = S.Value;
        var existing = s.Order.Search(new ProcurementFilter()).First();
        var full = s.Order.Get(existing.PurchaseOrderId)!;
        Assert.Empty(UiHarness.OpenDialog(() => new PurchaseOrderEditForm(s, full), f => AssertEvidenceListVisible(f), "G3_発注の編集"));
        var user = s.CurrentUser;
        Assert.Empty(UiHarness.OpenDialog(() => new PurchaseOrderEditForm(s, new PurchaseOrder
        {
            DeptCode = user.DeptCode, DeptName = user.DeptName, OrderDate = DateTime.Today, Status = Codes.PoDraft,
        }), f => AssertEvidenceListVisible(f), "G3_発注の作成"));
    }

    [Fact]
    public void 請求の編集画面で証憑の一覧が見える()
    {
        var s = S.Value;
        var existing = s.Invoice.Search(new BillingFilter()).First();
        var full = s.Invoice.Get(existing.InvoiceId)!;
        Assert.Empty(UiHarness.OpenDialog(() => new InvoiceEditForm(s, full), f => AssertEvidenceListVisible(f), "G3_請求書の編集"));
        var user = s.CurrentUser;
        Assert.Empty(UiHarness.OpenDialog(() => new InvoiceEditForm(s, new Invoice
        {
            DeptCode = user.DeptCode, DeptName = user.DeptName, InvoiceDate = DateTime.Today,
            DueDate = DateTime.Today.AddMonths(1), Status = Codes.InvDraft,
        }), f => AssertEvidenceListVisible(f), "G3_請求書の作成"));
    }

    [Fact]
    public void 入金と検収と発行の画面を開ける()
    {
        var s = S.Value;
        var receipt = s.Receipt.Search(new BillingFilter()).First();
        Assert.Empty(UiHarness.OpenDialog(() => new ReceiptEditForm(s, s.Receipt.Get(receipt.ReceiptId)!), null, "G3_入金の編集"));
        Assert.Empty(UiHarness.OpenDialog(() => new ReceiptEditForm(s, new Receipt
        {
            ReceiptDate = DateTime.Today, DepositAccountCode = "1120", Status = Codes.RcpDraft,
        }), null, "G3_入金の登録"));

        var order = s.Order.Search(new ProcurementFilter()).First();
        Assert.Empty(UiHarness.OpenDialog(() => new ReceiveOrderForm(s, s.Order.Get(order.PurchaseOrderId)!), null, "G3_検収"));
        var inv = s.Invoice.Search(new BillingFilter()).First();
        Assert.Empty(UiHarness.OpenDialog(() => new IssueInvoiceForm(s, s.Invoice.Get(inv.InvoiceId)!), null, "G3_請求書の発行"));
    }

    private static IEnumerable<T> FindAll<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t) yield return t;
            foreach (var x in FindAll<T>(c)) yield return x;
        }
    }
}
