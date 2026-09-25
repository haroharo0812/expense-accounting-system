using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ExpenseAccounting.Web.Tests;

/// <summary>
/// データを変える操作を、画面と同じ手順 (フォームの POST) で通す。
/// すべて複製したデータベース (WorkflowFixture) の上で行う。
/// </summary>
[Collection("workflow")]
public class WorkflowTests
{
    private readonly WorkflowFixture _w;

    public WorkflowTests(WorkflowFixture w) { _w = w; }

    private void SkipIfUnavailable() => Skip.If(_w.SkipReason is not null, _w.SkipReason ?? "");

    /// <summary>POST の結果を確かめる。失敗のお知らせが出ていたら、その文言で落とす。</summary>
    private static async Task<string> ExpectSuccess(HttpClient client, HttpResponseMessage res, string what)
    {
        var page = await FormPost.FollowAsync(client, res);
        Assert.True(res.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.OK, $"{what}: HTTP {(int)res.StatusCode}");
        Assert.DoesNotContain("An unhandled exception", page);
        var error = Regex.Match(page, "class=\"flash error[^\"]*\"[^>]*>(.*?)<button", RegexOptions.Singleline);
        Assert.False(error.Success, $"{what}: {WebUtility.HtmlDecode(error.Groups[1].Value).Trim()}");
        return page;
    }

    private int Count(string sql, params (string, object?)[] p) => Convert.ToInt32(_w.Db.Scalar(sql, p));

    /*================================================================
     * 経費精算 : 申請 → 承認 (全段階) → 仕訳の起票
     *==============================================================*/

    [SkippableFact]
    public async Task 経費を申請し_承認を回して_仕訳を起票できる()
    {
        SkipIfUnavailable();
        var title = "Web試験 経費 " + Guid.NewGuid().ToString("N")[..8];

        /*--- 申請者 (一般社員) が入力して申請する ---*/
        var yamada = await _w.LoginAsync("yamada");
        var edit = await yamada.GetStringAsync("/Expense/Edit");
        var f = FormPost.Fields(edit, "PaymentMethod")
            .Set("Title", title)
            .Set("RequestDate", DateTime.Today.ToString("yyyy-MM-dd"))
            .Add("Lines.Index", "t1")
            .Add("Lines[t1].LineId", "0")
            .Add("Lines[t1].ExpenseDate", DateTime.Today.ToString("yyyy-MM-dd"))
            .Add("Lines[t1].CategoryCode", "E010")
            .Add("Lines[t1].DeptCode", "D100")
            .Add("Lines[t1].Description", "品川→横浜 往復")
            .Add("Lines[t1].Amount", "1,320")
            .Add("Lines[t1].TaxCode", "T10")
            .Add("Lines[t1].HasReceipt", "true")
            .Set("WarningsConfirmed", "true");

        var res = await FormPost.PostAsync(yamada, "/Expense/Edit?handler=Submit", f);
        var after = await ExpectSuccess(yamada, res, "経費の申請");
        Assert.Contains("申請しました。", after);

        var id = Convert.ToInt32(_w.Db.Scalar("SELECT RequestId FROM dbo.t_expense_request WHERE Title = @T;", ("@T", title)));
        Assert.Equal("PENDING", _w.Db.Scalar("SELECT Status FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id)));
        Assert.Equal(1320m, Convert.ToDecimal(_w.Db.Scalar("SELECT TotalAmount FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id))));

        /*--- 承認 : そのとき承認ボタンが出る人が承認する (段階の数だけ繰り返す) ---*/
        var approvers = new[] { "suzuki", "keiri", "kbucho", "yakuin" };
        var clients = new Dictionary<string, HttpClient>();
        foreach (var a in approvers) clients[a] = await _w.LoginAsync(a);

        for (var round = 0; round < 8; round++)
        {
            var status = (string)_w.Db.Scalar("SELECT Status FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id))!;
            if (status != "PENDING") break;

            var acted = false;
            foreach (var a in approvers)
            {
                var detail = await clients[a].GetStringAsync($"/Expense/Detail?id={id}");
                if (!detail.Contains("handler=Approve")) continue;

                var form = FormPost.Fields(detail, "handler=Approve").Set("comment", $"{a} 承認 (Web試験)");
                var r = await FormPost.PostAsync(clients[a], $"/Expense/Detail?id={id}&handler=Approve", form);
                await ExpectSuccess(clients[a], r, $"{a} の承認");
                acted = true;
                break;
            }
            Assert.True(acted, $"承認できる人が見つかりません (第 {round + 1} 回)");
        }

        Assert.Equal("APPROVED", _w.Db.Scalar("SELECT Status FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id)));

        /*--- 経理が仕訳を起票する (プレビュー画面から) ---*/
        var keiri = clients["keiri"];
        var preview = await keiri.GetStringAsync($"/Accounting/JournalPreview?requestId={id}&journalDate={DateTime.Today:yyyy-MM-dd}");
        Assert.Contains("貸借一致", preview);

        var pf = FormPost.Fields(preview, "起票する");
        var pr = await FormPost.PostAsync(keiri, "/Accounting/JournalPreview", pf);
        await ExpectSuccess(keiri, pr, "仕訳の起票");

        Assert.Equal("JOURNALIZED", _w.Db.Scalar("SELECT Status FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id)));
        var journalId = Convert.ToInt32(_w.Db.Scalar("SELECT JournalId FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id)));
        Assert.Equal(0, Count(@"
SELECT COUNT(*) FROM (
  SELECT SUM(CASE WHEN DrCr = N'D' THEN Amount ELSE -Amount END) AS Diff
  FROM dbo.t_journal_line WHERE JournalId = @J) x WHERE x.Diff <> 0;", ("@J", journalId)));
    }

    [SkippableFact]
    public async Task 経費の下書きを保存して削除できる()
    {
        SkipIfUnavailable();
        var title = "Web試験 下書き " + Guid.NewGuid().ToString("N")[..8];

        var yamada = await _w.LoginAsync("yamada");
        var edit = await yamada.GetStringAsync("/Expense/Edit");
        var f = FormPost.Fields(edit, "PaymentMethod").Set("Title", title);
        var res = await FormPost.PostAsync(yamada, "/Expense/Edit?handler=Save", f);
        await ExpectSuccess(yamada, res, "下書き保存");

        var id = Convert.ToInt32(_w.Db.Scalar("SELECT RequestId FROM dbo.t_expense_request WHERE Title = @T;", ("@T", title)));

        var list = await yamada.GetStringAsync("/Expense");
        var del = FormPost.Fields(list, "handler=Delete").Set("id", id.ToString());
        var r = await FormPost.PostAsync(yamada, "/Expense?handler=Delete", del);
        await ExpectSuccess(yamada, r, "下書きの削除");

        Assert.Equal(0, Count("SELECT COUNT(*) FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", id)));
    }

    [SkippableFact]
    public async Task 申請に証憑ファイルを添付でき_開くと同じ中身が返る()
    {
        SkipIfUnavailable();
        var title = "Web試験 証憑 " + Guid.NewGuid().ToString("N")[..8];

        var yamada = await _w.LoginAsync("yamada");
        var edit = await yamada.GetStringAsync("/Expense/Edit");
        var res = await FormPost.PostAsync(yamada, "/Expense/Edit?handler=Save", FormPost.Fields(edit, "PaymentMethod").Set("Title", title));
        await ExpectSuccess(yamada, res, "下書き保存");
        var id = Convert.ToInt32(_w.Db.Scalar("SELECT RequestId FROM dbo.t_expense_request WHERE Title = @T;", ("@T", title)));

        var page = await yamada.GetStringAsync($"/Expense/Edit?id={id}");
        var token = WebFixture.Token(page);
        var bytes = System.Text.Encoding.UTF8.GetBytes("領収書のテスト " + title);

        var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(EvidenceSourceExpense), "sourceType" },
            { new StringContent(id.ToString()), "sourceId" },
            { new StringContent("COPY"), "mode" },
            { new StringContent($"/Expense/Edit?id={id}"), "returnUrl" },
        };
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Add(file, "files", "receipt.txt");

        var up = await yamada.PostAsync("/Evidence?handler=Upload", content);
        var after = await ExpectSuccess(yamada, up, "証憑の添付");
        Assert.Contains("証憑を 1 件登録しました。", after);

        var evId = Convert.ToInt32(_w.Db.Scalar(
            "SELECT TOP 1 EvidenceId FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
            ("@T", EvidenceSourceExpense), ("@Id", id)));

        var dl = await yamada.GetByteArrayAsync($"/Evidence?handler=Download&id={evId}");
        Assert.Equal(bytes, dl);
    }

    private const string EvidenceSourceExpense = "EXPENSE_REQUEST";

    /*================================================================
     * 振替伝票
     *==============================================================*/

    [SkippableFact]
    public async Task 振替伝票を入力して保存できる()
    {
        SkipIfUnavailable();
        var desc = "Web試験 振替 " + Guid.NewGuid().ToString("N")[..8];
        var before = Count("SELECT COUNT(*) FROM dbo.t_journal;");

        var keiri = await _w.LoginAsync("keiri");
        var page = await keiri.GetStringAsync("/Accounting/Voucher");
        var f = FormPost.Fields(page, "Rows.Index");
        var keys = f.Where(x => x.Key == "Rows.Index").Select(x => x.Value).ToList();
        Assert.True(keys.Count >= 2, "伝票の行がありません");

        f.Set("JournalDate", DateTime.Today.ToString("yyyy-MM-dd"))
         .Set("Description", desc)
         .Set($"Rows[{keys[0]}].DrAccount", "6210")
         .Set($"Rows[{keys[0]}].DrAmount", "10000")
         .Set($"Rows[{keys[0]}].Description", desc)
         .Set($"Rows[{keys[0]}].CrAccount", "1120")
         .Set($"Rows[{keys[0]}].CrAmount", "10000");

        var res = await FormPost.PostAsync(keiri, "/Accounting/Voucher?handler=Save", f);
        await ExpectSuccess(keiri, res, "振替伝票の保存");

        Assert.Equal(before + 1, Count("SELECT COUNT(*) FROM dbo.t_journal;"));
        var jid = Convert.ToInt32(_w.Db.Scalar("SELECT MAX(JournalId) FROM dbo.t_journal;"));
        Assert.Equal(10000m, Convert.ToDecimal(_w.Db.Scalar(
            "SELECT SUM(Amount) FROM dbo.t_journal_line WHERE JournalId = @J AND DrCr = N'D';", ("@J", jid))));
        Assert.Equal(10000m, Convert.ToDecimal(_w.Db.Scalar(
            "SELECT SUM(Amount) FROM dbo.t_journal_line WHERE JournalId = @J AND DrCr = N'C';", ("@J", jid))));
    }

    /*================================================================
     * 汎用申請 (稟議)
     *==============================================================*/

    [SkippableFact]
    public async Task 稟議を申請できる()
    {
        SkipIfUnavailable();
        var title = "Web試験 稟議 " + Guid.NewGuid().ToString("N")[..8];

        var yamada = await _w.LoginAsync("yamada");
        var page = await yamada.GetStringAsync("/General/Edit?type=RINGI");
        var f = FormPost.Fields(page, "handler=Submit")
            .Set("Title", title)
            .Set("Amount", "50000")
            .Set("Body", "Web 版からの申請試験です。")
            .Set("WarningsConfirmed", "true");

        /* 種別ごとの入力項目 (m_request_field) の必須欄は、空なら埋める */
        foreach (var k in f.Where(x => x.Key.StartsWith("Values[") && x.Value.Length == 0).Select(x => x.Key).ToList())
            f.Set(k, k.Contains("Date", StringComparison.OrdinalIgnoreCase) ? DateTime.Today.ToString("yyyy-MM-dd") : "試験");

        var res = await FormPost.PostAsync(yamada, "/General/Edit?type=RINGI&handler=Submit", f);
        await ExpectSuccess(yamada, res, "稟議の申請");

        Assert.Equal("PENDING", _w.Db.Scalar("SELECT Status FROM dbo.t_general_request WHERE Title = @T;", ("@T", title)));
    }

    /*================================================================
     * 掲示板
     *==============================================================*/

    [SkippableFact]
    public async Task 掲示を作成して掲載できる()
    {
        SkipIfUnavailable();
        var title = "Web試験 掲示 " + Guid.NewGuid().ToString("N")[..8];

        var admin = await _w.LoginAsync("admin", "Admin#2026");
        var page = await admin.GetStringAsync("/Board/Edit");
        var f = FormPost.Fields(page, "handler=SavePublish")
            .Set("Title", title)
            .Set("Body", "Web 版から掲示の試験です。")
            .Set("WarningsConfirmed", "true");

        var res = await FormPost.PostAsync(admin, "/Board/Edit?handler=SavePublish", f);
        await ExpectSuccess(admin, res, "掲示の掲載");

        Assert.Equal(1, Count("SELECT COUNT(*) FROM dbo.t_bulletin WHERE Title = @T;", ("@T", title)));

        /* 一般社員の掲示板に出る */
        var yamada = await _w.LoginAsync("yamada");
        var board = await yamada.GetStringAsync("/Board");
        Assert.Contains(title, board);
    }

    /*================================================================
     * 請求
     *==============================================================*/

    [SkippableFact]
    public async Task 請求書を作成できる()
    {
        SkipIfUnavailable();
        var title = "Web試験 請求 " + Guid.NewGuid().ToString("N")[..8];

        var keiri = await _w.LoginAsync("keiri");
        var page = await keiri.GetStringAsync("/Sales/InvoiceEdit");
        var f = FormPost.Fields(page, "handler=Save");

        var partner = Regex.Match(page, "<option value=\"(P\\d+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(partner), "得意先の候補がありません");

        f.Set("Title", title).Set("PartnerCode", partner).Set("InvoiceDate", DateTime.Today.ToString("yyyy-MM-dd"))
         .Set("WarningsConfirmed", "true");

        var keys = f.Where(x => x.Key == "Lines.Index").Select(x => x.Value).ToList();
        var k = keys.Count > 0 ? keys[0] : "t1";
        if (keys.Count == 0) f.Add("Lines.Index", k);
        f.Set($"Lines[{k}].ItemName", "保守点検作業").Set($"Lines[{k}].Quantity", "1")
         .Set($"Lines[{k}].UnitPrice", "110000").Set($"Lines[{k}].TaxCode", "T10S");

        var res = await FormPost.PostAsync(keiri, "/Sales/InvoiceEdit?handler=Save", f);
        await ExpectSuccess(keiri, res, "請求書の保存");

        Assert.Equal(1, Count("SELECT COUNT(*) FROM dbo.t_invoice WHERE Title = @T;", ("@T", title)));
    }

    /// <summary>
    /// 販売見積から作った請求書 (商品・原価・見積とのつながりを持つ) を画面で直して保存しても、
    /// 原価と見積とのつながりが消えない。以前は保存のたびに消え、粗利管理から外れていた。
    /// 数量を変えたときは、原価も仕入単価 × 数量で計算し直される。
    /// </summary>
    [SkippableFact]
    public async Task 見積から作った請求書を直しても原価と見積のつながりが残る()
    {
        SkipIfUnavailable();
        var db = _w.Db;
        var audit = new ExpenseAccounting.Core.Services.AuditService(db);
        var master = new ExpenseAccounting.Core.Services.MasterService(db, audit);
        var invoices = new ExpenseAccounting.Core.Services.InvoiceService(db, audit, master);

        var quoteId = _w.Db.Scalar("SELECT TOP 1 SalesQuotationId FROM dbo.t_sales_quotation ORDER BY SalesQuotationId;");
        Skip.If(quoteId is null || quoteId is DBNull, "販売見積のデータがないためスキップします。");
        var product = (string?)_w.Db.Scalar("SELECT TOP 1 ProductCode FROM dbo.m_product ORDER BY ProductCode;");
        var partner = (string)_w.Db.Scalar("SELECT TOP 1 PartnerCode FROM dbo.m_partner WHERE PartnerCode LIKE N'P%' ORDER BY PartnerCode;")!;
        var keiriUser = master.ListUsers().First(u => u.LoginId == "keiri");

        /* 見積から作った請求書と同じ形のものを、サービスで直接作る */
        var title = "Web試験 原価 " + Guid.NewGuid().ToString("N")[..8];
        var inv = new ExpenseAccounting.Core.Models.Invoice
        {
            PartnerCode = partner, DeptCode = keiriUser.DeptCode, Title = title,
            InvoiceDate = DateTime.Today, DueDate = DateTime.Today.AddMonths(1),
            Status = ExpenseAccounting.Core.Models.Codes.InvDraft,
            SalesQuotationId = Convert.ToInt32(quoteId),
        };
        inv.Lines.Add(new ExpenseAccounting.Core.Models.InvoiceLine
        {
            ProductCode = product, ItemName = "空調機 据付", Quantity = 2m, UnitName = "台",
            UnitPrice = 110000m, CostUnitPrice = 66000m,
            AccountCode = master.GetConfig(ExpenseAccounting.Core.Models.Codes.CfgAccSales, "4120"),
            DeptCode = keiriUser.DeptCode, TaxCode = "T10S",
        });
        invoices.Recalculate(inv);
        var id = invoices.Save(keiriUser, inv);
        Assert.True(Convert.ToDecimal(_w.Db.Scalar("SELECT CostAmount FROM dbo.t_invoice WHERE InvoiceId = @Id;", ("@Id", id))) > 0m);

        /* 画面で件名と数量を直して保存する */
        var keiri = await _w.LoginAsync("keiri");
        var page = await keiri.GetStringAsync($"/Sales/InvoiceEdit?id={id}");
        Assert.Contains("粗利", page);   // 合計欄に原価と粗利が出る

        var f = FormPost.Fields(page, "handler=Save").Set("Title", title + " 修正").Set("WarningsConfirmed", "true");
        var k = f.First(x => x.Key == "Lines.Index").Value;
        f.Set($"Lines[{k}].Quantity", "3");

        /* 画面から送られた原価の値は、保存済みの明細には使わない (書き換えても DB の値が残る) */
        f.Set($"Lines[{k}].CostUnitPrice", "1");

        var res = await FormPost.PostAsync(keiri, $"/Sales/InvoiceEdit?id={id}&handler=Save", f);
        await ExpectSuccess(keiri, res, "請求書の修正");

        var row = _w.Db.QueryFirst(
            "SELECT Title, SalesQuotationId, CostAmount FROM dbo.t_invoice WHERE InvoiceId = @Id;",
            r => new { Title = r.GetString(0), Quote = r.IsDBNull(1) ? (int?)null : r.GetInt32(1), Cost = r.GetDecimal(2) },
            ("@Id", id))!;
        Assert.Equal(title + " 修正", row.Title);
        Assert.Equal(Convert.ToInt32(quoteId), row.Quote);
        Assert.Equal(66000m * 3, row.Cost);

        var line = _w.Db.QueryFirst(
            "SELECT ProductCode, CostUnitPrice FROM dbo.t_invoice_line WHERE InvoiceId = @Id;",
            r => new { Product = r.IsDBNull(0) ? null : r.GetString(0), Price = r.GetDecimal(1) },
            ("@Id", id))!;
        Assert.Equal(product, line.Product);
        Assert.Equal(66000m, line.Price);
    }

    /*================================================================
     * マスタ保守
     *==============================================================*/

    [SkippableFact]
    public async Task 部門マスタを登録できる_一般社員は開けない()
    {
        SkipIfUnavailable();
        var code = "W" + Random.Shared.Next(100, 999);

        var admin = await _w.LoginAsync("admin", "Admin#2026");
        var page = await admin.GetStringAsync("/Admin/MasterEdit?kind=dept");
        var f = FormPost.Fields(page);
        var codeField = f.Select(x => x.Key).First(k => k.Contains("DeptCode", StringComparison.OrdinalIgnoreCase) || k.EndsWith("Code"));
        var nameField = f.Select(x => x.Key).First(k => k.Contains("DeptName", StringComparison.OrdinalIgnoreCase) || k.EndsWith("Name"));
        f.Set(codeField, code).Set(nameField, "Web試験部");

        var action = Regex.Match(page, "formaction=\"([^\"]*handler=Save[^\"]*)\"").Groups[1].Value;
        var url = action.Length > 0 ? WebUtility.HtmlDecode(action) : "/Admin/MasterEdit?kind=dept";
        var res = await FormPost.PostAsync(admin, url, f);
        await ExpectSuccess(admin, res, "部門の登録");

        Assert.Equal(1, Count("SELECT COUNT(*) FROM dbo.m_department WHERE DeptCode = @C;", ("@C", code)));

        var yamada = await _w.LoginAsync("yamada");
        var denied = await yamada.GetAsync("/Admin/MasterEdit?kind=dept");
        Assert.Contains("/Denied", denied.Headers.Location?.OriginalString ?? "");
    }
}
