using System.Text;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 発注書の発行と、注文請書の受領管理。
///
/// EDI に対応できない外注先が相手でも、紙・メール・FAX で発注書を渡し、
/// 返ってきた請書を受け取った記録を残せるようにする。
/// 期限を過ぎても返ってこないものは、督促の一覧に出る。
/// </summary>
public sealed class OrderAcceptanceService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public OrderAcceptanceService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    private const string Select = @"
SELECT a.AcceptanceId, a.PurchaseOrderId, o.OrderNo, o.PartnerCode, p.PartnerName,
       o.Title AS OrderTitle, o.OrderDate, o.Amount AS OrderAmount,
       a.SendMethod, a.SentDate, a.SentByUserId, a.Status, a.DueDate,
       a.ReceivedDate, a.ReceivedByUserId, a.ReceiveMethod,
       a.AcceptedAmount, a.AmountDiff, a.EvidenceId, a.ReminderCount, a.LastReminderAt,
       a.Remarks, a.CreatedAt, a.CreatedByUserId, a.UpdatedAt, a.UpdatedByUserId, a.RowVer
FROM dbo.t_order_acceptance a
INNER JOIN dbo.t_purchase_order o ON o.PurchaseOrderId = a.PurchaseOrderId
LEFT JOIN dbo.m_partner p ON p.PartnerCode = o.PartnerCode";

    private static OrderAcceptance Map(SqlDataReader r) => new()
    {
        AcceptanceId = Database.GetInt(r, "AcceptanceId"),
        PurchaseOrderId = Database.GetInt(r, "PurchaseOrderId"),
        OrderNo = Database.GetStringOrNull(r, "OrderNo"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        OrderTitle = Database.GetStringOrNull(r, "OrderTitle"),
        OrderDate = Database.GetDateOrNull(r, "OrderDate"),
        OrderAmount = Database.GetDecimal(r, "OrderAmount"),
        SendMethod = Database.GetString(r, "SendMethod"),
        SentDate = Database.GetDateOrNull(r, "SentDate"),
        SentByUserId = Database.GetIntOrNull(r, "SentByUserId"),
        Status = Database.GetString(r, "Status"),
        DueDate = Database.GetDateOrNull(r, "DueDate"),
        ReceivedDate = Database.GetDateOrNull(r, "ReceivedDate"),
        ReceivedByUserId = Database.GetIntOrNull(r, "ReceivedByUserId"),
        ReceiveMethod = Database.GetStringOrNull(r, "ReceiveMethod"),
        AcceptedAmount = Database.GetDecimal(r, "AcceptedAmount"),
        AmountDiff = Database.GetDecimal(r, "AmountDiff"),
        EvidenceId = Database.GetIntOrNull(r, "EvidenceId"),
        ReminderCount = Database.GetInt(r, "ReminderCount"),
        LastReminderAt = Database.GetDateOrNull(r, "LastReminderAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<OrderAcceptance> Search(AcceptanceFilter f) => _db.Query(Select + @"
WHERE (@Status IS NULL OR a.Status = @Status)
  AND (@Partner IS NULL OR o.PartnerCode = @Partner)
  AND (@From IS NULL OR o.OrderDate >= @From)
  AND (@To IS NULL OR o.OrderDate <= @To)
  AND (@OverdueOnly = 0 OR (a.Status = @Waiting AND a.DueDate IS NOT NULL AND a.DueDate < CAST(GETDATE() AS DATE)))
ORDER BY
  CASE WHEN a.Status = @Waiting AND a.DueDate < CAST(GETDATE() AS DATE) THEN 0 ELSE 1 END,
  a.DueDate, a.AcceptanceId DESC;", Map,
        ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
        ("@Partner", string.IsNullOrWhiteSpace(f.PartnerCode) ? null : f.PartnerCode),
        ("@From", f.From?.Date), ("@To", f.To?.Date),
        ("@OverdueOnly", f.OverdueOnly), ("@Waiting", Codes.AccWaiting));

    public OrderAcceptance? Get(int acceptanceId) =>
        _db.QueryFirst(Select + " WHERE a.AcceptanceId = @Id;", Map, ("@Id", acceptanceId));

    public OrderAcceptance? GetByOrder(int purchaseOrderId) =>
        _db.QueryFirst(Select + " WHERE a.PurchaseOrderId = @Id;", Map, ("@Id", purchaseOrderId));

    /// <summary>まだ請書の管理を始めていない、発注済みの発注。</summary>
    public List<(int OrderId, string OrderNo, string PartnerName, string Title, DateTime OrderDate, decimal Amount)>
        ListOrdersWithoutAcceptance() => _db.Query(@"
SELECT o.PurchaseOrderId, o.OrderNo, ISNULL(p.PartnerName, N'') AS PartnerName,
       o.Title, o.OrderDate, o.Amount
FROM dbo.t_purchase_order o
LEFT JOIN dbo.m_partner p ON p.PartnerCode = o.PartnerCode
WHERE o.Status IN (N'ORDERED', N'RECEIVED')
  AND NOT EXISTS (SELECT 1 FROM dbo.t_order_acceptance a WHERE a.PurchaseOrderId = o.PurchaseOrderId)
ORDER BY o.OrderDate DESC;",
        r => (Database.GetInt(r, "PurchaseOrderId"),
              Database.GetString(r, "OrderNo"),
              Database.GetString(r, "PartnerName"),
              Database.GetString(r, "Title"),
              Database.GetDate(r, "OrderDate"),
              Database.GetDecimal(r, "Amount")));

    /*================================================================
     * 発注書を出す
     *==============================================================*/

    /// <summary>
    /// 発注書を出したことを記録し、請書の受領待ちにする。
    /// 返送期限は、発注日からの日数 (システム設定) で決める。
    /// </summary>
    public int Issue(User actor, int purchaseOrderId, string sendMethod, DateTime sentDate, DateTime? dueDate = null)
    {
        var order = _db.QueryFirst(@"
SELECT OrderNo, Status, Amount, OrderDate FROM dbo.t_purchase_order WHERE PurchaseOrderId = @Id;",
            r => (No: Database.GetString(r, "OrderNo"),
                  Status: Database.GetString(r, "Status"),
                  Amount: Database.GetDecimal(r, "Amount"),
                  OrderDate: Database.GetDate(r, "OrderDate")),
            ("@Id", purchaseOrderId));

        if (order.No is null) throw new BusinessException("発注が見つかりません。");
        if (order.Status == Codes.PoDraft)
            throw new BusinessException("発注が確定していません。先に発注を確定してください。");

        var days = int.TryParse(_master.GetConfig("ACCEPTANCE_DUE_DAYS", "14"), out var d) ? d : 14;
        var due = dueDate ?? sentDate.Date.AddDays(days);

        var existing = GetByOrder(purchaseOrderId);
        if (existing is not null)
        {
            _db.Execute(@"
UPDATE dbo.t_order_acceptance
SET SendMethod = @Method, SentDate = @Sent, SentByUserId = @User, DueDate = @Due,
    Status = CASE WHEN Status = @Received THEN Status ELSE @Waiting END,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AcceptanceId = @Id;",
                ("@Id", existing.AcceptanceId), ("@Method", sendMethod), ("@Sent", sentDate.Date),
                ("@Due", due), ("@User", actor.UserId),
                ("@Received", Codes.AccReceived), ("@Waiting", Codes.AccWaiting));

            _audit.Log(actor, "ACCEPTANCE_REISSUED", "ACCEPTANCE", existing.AcceptanceId.ToString(),
                $"{order.No} 発注書を再発行 ({Codes.SendMethodName(sendMethod)})");
            return existing.AcceptanceId;
        }

        var id = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.t_order_acceptance
 (PurchaseOrderId, SendMethod, SentDate, SentByUserId, Status, DueDate, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.AcceptanceId
VALUES (@Order, @Method, @Sent, @User, @Status, @Due, @User, @User);",
            ("@Order", purchaseOrderId), ("@Method", sendMethod), ("@Sent", sentDate.Date),
            ("@Status", Codes.AccWaiting), ("@Due", due), ("@User", actor.UserId)));

        _audit.Log(actor, "ACCEPTANCE_ISSUED", "ACCEPTANCE", id.ToString(),
            $"{order.No} 発注書を発行 ({Codes.SendMethodName(sendMethod)}) 請書期限 {due:yyyy/MM/dd}");
        return id;
    }

    /*================================================================
     * 請書を受け取る
     *==============================================================*/

    /// <summary>
    /// 請書を受領した記録を残す。
    /// 請書の金額が発注額と違う場合は差額を残し、確認できるようにする。
    /// </summary>
    public void Receive(User actor, int acceptanceId, DateTime receivedDate, string receiveMethod,
                        decimal acceptedAmount, int? evidenceId = null, string? remarks = null)
    {
        var a = Get(acceptanceId) ?? throw new BusinessException("請書の記録が見つかりません。");
        if (a.Status == Codes.AccReceived) throw new BusinessException("既に受領済みです。");
        if (a.SentDate is { } sent && receivedDate.Date < sent.Date)
            throw new BusinessException("受領日は発注書の送付日以降の日付にしてください。");

        var diff = acceptedAmount - a.OrderAmount;

        _db.Execute(@"
UPDATE dbo.t_order_acceptance
SET Status = @Status, ReceivedDate = @Date, ReceivedByUserId = @User, ReceiveMethod = @Method,
    AcceptedAmount = @Amount, AmountDiff = @Diff, EvidenceId = @Evidence,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AcceptanceId = @Id;",
            ("@Id", acceptanceId), ("@Status", Codes.AccReceived), ("@Date", receivedDate.Date),
            ("@User", actor.UserId), ("@Method", receiveMethod), ("@Amount", acceptedAmount),
            ("@Diff", diff), ("@Evidence", evidenceId), ("@Remarks", remarks));

        _audit.Log(actor, "ACCEPTANCE_RECEIVED", "ACCEPTANCE", acceptanceId.ToString(),
            $"{a.OrderNo} 請書を受領 {acceptedAmount:N0}" + (diff == 0 ? "" : $" (発注額との差 {diff:N0})"));
    }

    /// <summary>請書を差し戻す (金額違い・押印漏れなど)。</summary>
    public void Reject(User actor, int acceptanceId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("差戻しの理由を入力してください。");

        _db.Execute(@"
UPDATE dbo.t_order_acceptance
SET Status = @Status, Remarks = ISNULL(Remarks + CHAR(13) + CHAR(10), N'') + @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AcceptanceId = @Id;",
            ("@Id", acceptanceId), ("@Status", Codes.AccRejected),
            ("@Reason", $"[差戻] {DateTime.Today:yyyy/MM/dd} {reason}"), ("@User", actor.UserId));

        _audit.Log(actor, "ACCEPTANCE_REJECTED", "ACCEPTANCE", acceptanceId.ToString(), reason);
    }

    /// <summary>請書を省略する (少額・継続取引など、社内の決まりで不要な場合)。</summary>
    public void Waive(User actor, int acceptanceId, string reason)
    {
        _db.Execute(@"
UPDATE dbo.t_order_acceptance
SET Status = @Status, Remarks = ISNULL(Remarks + CHAR(13) + CHAR(10), N'') + @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AcceptanceId = @Id;",
            ("@Id", acceptanceId), ("@Status", Codes.AccWaived),
            ("@Reason", $"[省略] {reason}"), ("@User", actor.UserId));

        _audit.Log(actor, "ACCEPTANCE_WAIVED", "ACCEPTANCE", acceptanceId.ToString(), reason);
    }

    /// <summary>督促した記録を残す。</summary>
    public void Remind(User actor, int acceptanceId)
    {
        var a = Get(acceptanceId) ?? throw new BusinessException("請書の記録が見つかりません。");
        if (a.Status != Codes.AccWaiting) throw new BusinessException("受領待ちのものだけ督促できます。");

        _db.Execute(@"
UPDATE dbo.t_order_acceptance
SET ReminderCount = ReminderCount + 1, LastReminderAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AcceptanceId = @Id;", ("@Id", acceptanceId), ("@User", actor.UserId));

        _audit.Log(actor, "ACCEPTANCE_REMINDED", "ACCEPTANCE", acceptanceId.ToString(),
            $"{a.OrderNo} {a.PartnerName} へ督促 ({a.ReminderCount + 1} 回目)");
    }

    public void Delete(User actor, int acceptanceId)
    {
        _db.Execute("DELETE FROM dbo.t_order_acceptance WHERE AcceptanceId = @Id;", ("@Id", acceptanceId));
        _audit.Log(actor, "ACCEPTANCE_DELETED", "ACCEPTANCE", acceptanceId.ToString(), "請書の記録を削除");
    }

    /*================================================================
     * 発注書の印刷
     *==============================================================*/

    /// <summary>
    /// 発注書を印刷・PDF 化するための HTML を組み立てる。
    /// EDI に対応できない相手に、そのまま渡せる形にする。
    /// </summary>
    public string BuildOrderSheetHtml(int purchaseOrderId)
    {
        var order = _db.QueryFirst(@"
SELECT o.OrderNo, o.Title, o.OrderDate, o.DeliveryDate, o.DeliveryPlace, o.PaymentTerms,
       o.Amount, o.TaxAmount, o.NetAmount, o.Remarks,
       o.PartnerCode, ISNULL(p.PartnerName, N'') AS PartnerName,
       ISNULL(d.DeptName, N'') AS DeptName
FROM dbo.t_purchase_order o
LEFT JOIN dbo.m_partner p ON p.PartnerCode = o.PartnerCode
LEFT JOIN dbo.m_department d ON d.DeptCode = o.DeptCode
WHERE o.PurchaseOrderId = @Id;",
            r => new
            {
                No = Database.GetString(r, "OrderNo"),
                Title = Database.GetString(r, "Title"),
                OrderDate = Database.GetDate(r, "OrderDate"),
                DeliveryDate = Database.GetDateOrNull(r, "DeliveryDate"),
                DeliveryPlace = Database.GetStringOrNull(r, "DeliveryPlace"),
                PaymentTerms = Database.GetStringOrNull(r, "PaymentTerms"),
                Amount = Database.GetDecimal(r, "Amount"),
                TaxAmount = Database.GetDecimal(r, "TaxAmount"),
                NetAmount = Database.GetDecimal(r, "NetAmount"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
                PartnerName = Database.GetString(r, "PartnerName"),
                DeptName = Database.GetString(r, "DeptName"),
            }, ("@Id", purchaseOrderId));

        if (order is null) throw new BusinessException("発注が見つかりません。");

        var lines = _db.Query(@"
SELECT [LineNo], ItemName, Spec, Quantity, UnitName, UnitPrice, Amount
FROM dbo.t_purchase_order_line WHERE PurchaseOrderId = @Id ORDER BY [LineNo];",
            r => new
            {
                No = Database.GetInt(r, "LineNo"),
                Name = Database.GetString(r, "ItemName"),
                Spec = Database.GetStringOrNull(r, "Spec"),
                Qty = Database.GetDecimal(r, "Quantity"),
                Unit = Database.GetStringOrNull(r, "UnitName"),
                Price = Database.GetDecimal(r, "UnitPrice"),
                Amount = Database.GetDecimal(r, "Amount"),
            }, ("@Id", purchaseOrderId));

        var company = _master.GetConfig(Codes.CfgCompanyName, "");
        var sb = new StringBuilder();

        sb.Append("""
<!DOCTYPE html><html lang="ja"><head><meta charset="UTF-8"><title>注文書</title>
<style>
 @page { size: A4; margin: 18mm 16mm; }
 body { font-family: "Yu Gothic", "Meiryo", sans-serif; font-size: 11pt; color:#111; }
 h1 { text-align:center; font-size:20pt; letter-spacing:.6em; margin:0 0 6mm; }
 .head { display:flex; justify-content:space-between; margin-bottom:6mm; }
 .to { font-size:13pt; border-bottom:1px solid #111; padding-bottom:2mm; min-width:70mm; }
 .from { text-align:right; font-size:10pt; line-height:1.7; }
 table { width:100%; border-collapse:collapse; margin:4mm 0; }
 th,td { border:1px solid #444; padding:2mm 3mm; }
 th { background:#eee; text-align:center; }
 td.num { text-align:right; }
 .total { font-size:14pt; font-weight:bold; }
 .terms th { width:28mm; text-align:left; background:#f7f7f7; }
 .sign { margin-top:10mm; border:1px solid #444; padding:4mm; }
 .sign .box { display:inline-block; width:34mm; height:22mm; border:1px solid #888; margin-left:4mm; }
 .note { font-size:9pt; color:#555; margin-top:3mm; }
</style></head><body>
""");

        sb.Append("<h1>注文書</h1>");
        sb.Append("<div class=\"head\">");
        sb.Append($"<div class=\"to\">{Esc(order.PartnerName)} 御中</div>");
        sb.Append("<div class=\"from\">");
        sb.Append($"注文番号 : {Esc(order.No)}<br>");
        sb.Append($"注文日 : {order.OrderDate:yyyy年M月d日}<br>");
        sb.Append($"{Esc(company)}<br>{Esc(order.DeptName)}");
        sb.Append("</div></div>");

        sb.Append($"<p>下記のとおり注文いたします。</p>");
        sb.Append($"<p><b>件名 : {Esc(order.Title)}</b></p>");

        sb.Append("<table><thead><tr><th style=\"width:10mm\">No</th><th>品名</th><th>規格</th>"
                + "<th style=\"width:18mm\">数量</th><th style=\"width:14mm\">単位</th>"
                + "<th style=\"width:26mm\">単価</th><th style=\"width:30mm\">金額</th></tr></thead><tbody>");

        foreach (var l in lines)
        {
            sb.Append($"<tr><td class=\"num\">{l.No}</td><td>{Esc(l.Name)}</td><td>{Esc(l.Spec ?? "")}</td>"
                    + $"<td class=\"num\">{l.Qty:N2}</td><td>{Esc(l.Unit ?? "")}</td>"
                    + $"<td class=\"num\">{l.Price:N0}</td><td class=\"num\">{l.Amount:N0}</td></tr>");
        }

        sb.Append($"<tr><td colspan=\"6\" style=\"text-align:right\">税抜金額</td>"
                + $"<td class=\"num\">{order.NetAmount:N0}</td></tr>");
        sb.Append($"<tr><td colspan=\"6\" style=\"text-align:right\">消費税</td>"
                + $"<td class=\"num\">{order.TaxAmount:N0}</td></tr>");
        sb.Append($"<tr class=\"total\"><td colspan=\"6\" style=\"text-align:right\">合計金額 (税込)</td>"
                + $"<td class=\"num\">{order.Amount:N0}</td></tr>");
        sb.Append("</tbody></table>");

        sb.Append("<table class=\"terms\">");
        sb.Append($"<tr><th>納期</th><td>{(order.DeliveryDate is { } dd ? $"{dd:yyyy年M月d日}" : "別途協議")}</td></tr>");
        sb.Append($"<tr><th>納入場所</th><td>{Esc(order.DeliveryPlace ?? "貴社指定場所")}</td></tr>");
        sb.Append($"<tr><th>支払条件</th><td>{Esc(order.PaymentTerms ?? "月末締め翌月末払い")}</td></tr>");
        if (!string.IsNullOrWhiteSpace(order.Remarks))
            sb.Append($"<tr><th>備考</th><td>{Esc(order.Remarks!)}</td></tr>");
        sb.Append("</table>");

        sb.Append("<div class=\"sign\">");
        sb.Append("<b>注文請書</b>　上記のとおり注文をお請けいたします。");
        sb.Append("<div style=\"margin-top:4mm\">");
        sb.Append("受注日 : 　　　年　　月　　日　　貴社名 : ＿＿＿＿＿＿＿＿＿＿＿＿＿＿＿＿　");
        sb.Append("<span class=\"box\"></span></div>");
        sb.Append("</div>");

        sb.Append("<p class=\"note\">この用紙の下段に押印のうえ、1 部をご返送ください。"
                + "EDI をご利用いただける場合は、電子データでの受発注も承ります。</p>");

        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /*================================================================
     * 督促
     *==============================================================*/

    /// <summary>返送期限を過ぎている請書の件数。ダッシュボードに出す。</summary>
    public int CountOverdue() => Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_order_acceptance
WHERE Status = @Waiting AND DueDate IS NOT NULL AND DueDate < CAST(GETDATE() AS DATE);",
        ("@Waiting", Codes.AccWaiting)));
}
