using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 期日管理・資金繰り。
///
/// 入金 (請求書・受取証書) と支払 (債務・支払証書) の期日を 1 つに並べ、
/// 「いつ、いくら出入りするか」を見えるようにする。
///
/// 明細はビュー v_due_schedule が持っている。
/// ここは、そのビューを期間・単位 (月/週) でまとめ直すだけ。
/// 集計と明細で条件がずれないよう、どちらも同じ WHERE を通す。
/// </summary>
public sealed class DueScheduleService
{
    private readonly Database _db;

    public DueScheduleService(Database db)
    {
        _db = db;
    }

    /// <summary>期日の明細 1 行ぶん。集計もドリルダウンも、この形で返す。</summary>
    private const string DueSelect = @"
SELECT d.Direction, d.SourceType, d.SourceId, d.SourceNo, d.DueDate,
       d.PartnerCode, d.InstrumentType, d.Amount,
       p.PartnerName,
       d.Description
FROM dbo.v_due_schedule d
LEFT JOIN dbo.m_partner p ON p.PartnerCode = d.PartnerCode";

    /// <summary>集計と明細で同じ条件を使うため、1 か所に置く。</summary>
    private const string DueWhere = @"
WHERE (@From IS NULL OR d.DueDate >= @From)
  AND (@To   IS NULL OR d.DueDate <= @To)
  AND (@Dir  IS NULL OR d.Direction = @Dir)
  AND (@Partner IS NULL OR d.PartnerCode = @Partner)
  AND (@Inst IS NULL OR d.InstrumentType = @Inst)";

    private static (string, object?)[] Params(DueFilter f) => new (string, object?)[]
    {
        ("@From", f.From),
        ("@To", f.To),
        ("@Dir", f.Direction),
        ("@Partner", f.PartnerCode),
        ("@Inst", f.InstrumentType),
    };

    private static DueScheduleRow MapRow(Microsoft.Data.SqlClient.SqlDataReader r) => new()
    {
        Direction = Database.GetString(r, "Direction"),
        SourceType = Database.GetString(r, "SourceType"),
        SourceId = Database.GetInt(r, "SourceId"),
        SourceNo = Database.GetString(r, "SourceNo"),
        DueDate = Database.GetDate(r, "DueDate"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        InstrumentType = Database.GetString(r, "InstrumentType"),
        Amount = Database.GetDecimal(r, "Amount"),
        Description = Database.GetStringOrNull(r, "Description"),
    };

    /// <summary>期日の一覧 (明細)。集計からのドリルダウン先にもなる。</summary>
    public List<DueScheduleRow> List(DueFilter f) => _db.Query(
        DueSelect + DueWhere + "\nORDER BY d.DueDate, d.Direction DESC, d.SourceNo;",
        MapRow, Params(f));

    /// <summary>
    /// 月別 / 週別のまとめ。
    /// ビューには期日が来ていないものしか入っていないため、これは予定であって実績ではない。
    /// </summary>
    public List<DueSummaryRow> Summary(DueFilter f)
    {
        var unit = f.Unit == "WEEK" ? "WEEK" : "MONTH";

        /* 期の切り出し方だけが違うので、その部分を差し替える。
           週は DATEFIRST に左右されないよう、基準日からの日数で月曜に丸める。 */
        var bucket = unit == "WEEK"
            ? "CONVERT(DATE, DATEADD(DAY, -((DATEDIFF(DAY, '19000101', d.DueDate)) % 7), d.DueDate))"
            : "DATEFROMPARTS(YEAR(d.DueDate), MONTH(d.DueDate), 1)";

        var rows = _db.Query($@"
SELECT {bucket} AS Bucket,
       SUM(CASE WHEN d.Direction = N'IN'  THEN d.Amount ELSE 0 END) AS InAmount,
       SUM(CASE WHEN d.Direction = N'OUT' THEN d.Amount ELSE 0 END) AS OutAmount,
       SUM(CASE WHEN d.Direction = N'IN'  THEN 1 ELSE 0 END) AS InCount,
       SUM(CASE WHEN d.Direction = N'OUT' THEN 1 ELSE 0 END) AS OutCount
FROM dbo.v_due_schedule d
{DueWhere}
GROUP BY {bucket}
ORDER BY Bucket;", r => new DueSummaryRow
        {
            Bucket = Database.GetDate(r, "Bucket"),
            Unit = unit,
            InAmount = Database.GetDecimal(r, "InAmount"),
            OutAmount = Database.GetDecimal(r, "OutAmount"),
            InCount = Database.GetInt(r, "InCount"),
            OutCount = Database.GetInt(r, "OutCount"),
        }, Params(f));

        /* 残高の推移は、並べ直したあとでないと出せないのでここで足す */
        var running = f.OpeningBalance;
        foreach (var row in rows)
        {
            running += row.NetAmount;
            row.Balance = running;
        }

        return rows;
    }

    /// <summary>取引先ごとのまとめ。誰からいくら入り、誰へいくら出るか。</summary>
    public List<DuePartnerRow> ByPartner(DueFilter f) => _db.Query($@"
SELECT d.PartnerCode,
       MAX(p.PartnerName) AS PartnerName,
       SUM(CASE WHEN d.Direction = N'IN'  THEN d.Amount ELSE 0 END) AS InAmount,
       SUM(CASE WHEN d.Direction = N'OUT' THEN d.Amount ELSE 0 END) AS OutAmount,
       MIN(d.DueDate) AS NextDueDate,
       COUNT(*) AS Cnt
FROM dbo.v_due_schedule d
LEFT JOIN dbo.m_partner p ON p.PartnerCode = d.PartnerCode
{DueWhere}
GROUP BY d.PartnerCode
ORDER BY SUM(d.Amount) DESC;", r => new DuePartnerRow
    {
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName") ?? "(取引先なし)",
        InAmount = Database.GetDecimal(r, "InAmount"),
        OutAmount = Database.GetDecimal(r, "OutAmount"),
        NextDueDate = Database.GetDate(r, "NextDueDate"),
        Count = Database.GetInt(r, "Cnt"),
    }, Params(f));

    /// <summary>決済手段ごとのまとめ。振込と手形の比率を見るのに使う。</summary>
    public List<DueInstrumentRow> ByInstrument(DueFilter f) => _db.Query($@"
SELECT d.Direction, d.InstrumentType, SUM(d.Amount) AS Amount, COUNT(*) AS Cnt
FROM dbo.v_due_schedule d
{DueWhere}
GROUP BY d.Direction, d.InstrumentType
ORDER BY d.Direction DESC, SUM(d.Amount) DESC;", r => new DueInstrumentRow
    {
        Direction = Database.GetString(r, "Direction"),
        InstrumentType = Database.GetString(r, "InstrumentType"),
        Amount = Database.GetDecimal(r, "Amount"),
        Count = Database.GetInt(r, "Cnt"),
    }, Params(f));

    /// <summary>
    /// 期日が近いもの・過ぎたもの。画面の上に出す注意書きに使う。
    /// </summary>
    public List<DueScheduleRow> Alerts(DateTime asOf, int alertDays = 14) => _db.Query(
        DueSelect + @"
WHERE d.DueDate <= DATEADD(DAY, @Days, @AsOf)
ORDER BY d.DueDate, d.Direction DESC;",
        MapRow, ("@AsOf", asOf.Date), ("@Days", alertDays));
}
