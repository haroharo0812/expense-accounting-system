using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 伝票番号の採番。MERGE + HOLDLOCK により同時実行でも重複しない。
/// 必ず業務処理と同じトランザクション内で呼び出す。
/// </summary>
public static class NumberGenerator
{
    private const string MergeSql = @"
MERGE dbo.t_number_sequence WITH (HOLDLOCK) AS t
USING (SELECT @Key AS SequenceKey) AS s
    ON t.SequenceKey = s.SequenceKey
WHEN MATCHED THEN
    UPDATE SET LastNumber = t.LastNumber + 1
WHEN NOT MATCHED THEN
    INSERT (SequenceKey, LastNumber) VALUES (@Key, 1)
OUTPUT INSERTED.LastNumber;";

    private static int Next(SqlConnection con, SqlTransaction tx, string key)
    {
        var v = Database.Scalar(con, tx, MergeSql, ("@Key", key));
        return Convert.ToInt32(v);
    }

    /// <summary>
    /// 接頭辞と桁数を指定して採る。
    /// 決まった名前を用意するほどでもないものに使う。
    ///   NextByPrefix(con, tx, "NTR", date, 4) → NTR-202609-0001
    /// </summary>
    public static string NextByPrefix(SqlConnection con, SqlTransaction tx,
                                      string prefix, DateTime date, int digits = 4)
        => Format(prefix, date, digits, Next(con, tx, $"{prefix}-{date:yyyyMM}"));

    /// <summary>経費申請番号 : EXP-202609-0001</summary>
    public static string NextExpenseNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("EXP", date, 4, Next(con, tx, $"EXP-{date:yyyyMM}"));

    /// <summary>仕訳番号 : JNL-202609-00001</summary>
    public static string NextJournalNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("JNL", date, 5, Next(con, tx, $"JNL-{date:yyyyMM}"));

    /// <summary>債務番号 : PAY-202609-0001</summary>
    public static string NextPayableNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("PAY", date, 4, Next(con, tx, $"PAY-{date:yyyyMM}"));

    /// <summary>汎用申請番号 : RNG-202609-0001 (接頭辞は申請種別マスタから)</summary>
    public static string NextGeneralNo(SqlConnection con, SqlTransaction tx, string prefix, DateTime date)
        => Format(prefix, date, 4, Next(con, tx, $"{prefix}-{date:yyyyMM}"));

    /// <summary>見積番号 : QUO-202609-0001</summary>
    public static string NextQuotationNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("QUO", date, 4, Next(con, tx, $"QUO-{date:yyyyMM}"));

    /// <summary>販売見積番号 : SQ-202609-0001</summary>
    public static string NextSalesQuoteNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("SQ", date, 4, Next(con, tx, $"SQ-{date:yyyyMM}"));

    /// <summary>発注番号 : PO-202609-0001</summary>
    public static string NextOrderNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("PO", date, 4, Next(con, tx, $"PO-{date:yyyyMM}"));

    /// <summary>作業依頼番号 : TSK-202609-0001</summary>
    public static string NextTaskNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("TSK", date, 4, Next(con, tx, $"TSK-{date:yyyyMM}"));

    /// <summary>製造ロット番号 : LOT-202609-0001</summary>
    public static string NextLotNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("LOT", date, 4, Next(con, tx, $"LOT-{date:yyyyMM}"));

    /// <summary>請求番号 : INV-202609-0001</summary>
    public static string NextInvoiceNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("INV", date, 4, Next(con, tx, $"INV-{date:yyyyMM}"));

    /// <summary>入金番号 : RCP-202609-0001</summary>
    public static string NextReceiptNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("RCP", date, 4, Next(con, tx, $"RCP-{date:yyyyMM}"));

    /// <summary>支払番号 : PMT-202609-0001</summary>
    public static string NextPaymentNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("PMT", date, 4, Next(con, tx, $"PMT-{date:yyyyMM}"));

    /// <summary>連結番号 : CNS-202609-0001</summary>
    public static string NextConsolidationNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("CNS", date, 4, Next(con, tx, $"CNS-{date:yyyyMM}"));

    /// <summary>経営事項審査 : KSN-202609-0001</summary>
    public static string NextKeishinNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("KSN", date, 4, Next(con, tx, $"KSN-{date:yyyyMM}"));

    /// <summary>積算番号 : EST-202609-0001</summary>
    public static string NextEstimateNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("EST", date, 4, Next(con, tx, $"EST-{date:yyyyMM}"));

    /// <summary>生産計画番号 : MPS-202609-0001</summary>
    public static string NextProductionPlanNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("MPS", date, 4, Next(con, tx, $"MPS-{date:yyyyMM}"));

    /// <summary>所要量計算番号 : MRP-202609-0001</summary>
    public static string NextMrpRunNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("MRP", date, 4, Next(con, tx, $"MRP-{date:yyyyMM}"));

    /// <summary>外注加工番号 : SBC-202609-0001</summary>
    public static string NextSubcontractNo(SqlConnection con, SqlTransaction tx, DateTime date)
        => Format("SBC", date, 4, Next(con, tx, $"SBC-{date:yyyyMM}"));

    private static string Format(string prefix, DateTime date, int digits, int seq)
        => $"{prefix}-{date:yyyyMM}-{seq.ToString().PadLeft(digits, '0')}";
}
