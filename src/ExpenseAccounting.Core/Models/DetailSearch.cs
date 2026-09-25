using System.Text.Json.Serialization;

namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 明細検索で返る 1 行。
///
/// 仕訳・経費・請求・発注・入金充当・支払充当・証書 —— 種類が違っても
/// この 1 つの形に揃えて返す。揃えないと、画面で種類ごとに
/// 出し分けることになり、列が合わなくなる。
/// </summary>
public sealed class DetailRow
{
    public string SourceType { get; set; } = "";
    public int SourceId { get; set; }
    public int? LineId { get; set; }
    public int? LineNo { get; set; }
    public string SlipNo { get; set; } = "";
    public DateTime SlipDate { get; set; }

    public string? AccountCode { get; set; }
    public string? AccountName { get; set; }
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public int? ProjectId { get; set; }
    public string? ProjectName { get; set; }

    /// <summary>仕訳は借方を正、貸方を負にしてある。</summary>
    public decimal Amount { get; set; }

    public decimal TaxAmount { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public string? Status { get; set; }
    public string? Description { get; set; }

    [JsonIgnore]
    public string SourceTypeName => Codes.DetailSourceName(SourceType);
}

/// <summary>
/// 明細検索の条件。
/// 使わない項目は null のままにすれば、その条件は素通しになる。
/// </summary>
public sealed class DetailFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    /// <summary>探す種類。空なら全部。</summary>
    public List<string> Sources { get; set; } = new();

    public string? AccountCode { get; set; }
    public string? AccountFrom { get; set; }
    public string? AccountTo { get; set; }
    public string? DeptCode { get; set; }
    public string? PartnerCode { get; set; }
    public int? ProjectId { get; set; }
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string? Status { get; set; }
    public string? Keyword { get; set; }

    /// <summary>返す最大件数。多すぎると画面が固まるため必ず掛ける。</summary>
    public int Limit { get; set; } = 500;

    /// <summary>
    /// 集計から降りてくるときの座標。
    /// 会計年度と期間を入れると、日付の範囲に直してから探す。
    /// </summary>
    public int? FiscalYear { get; set; }
    public int? FromPeriod { get; set; }
    public int? ToPeriod { get; set; }
}

/// <summary>明細検索の結果。</summary>
public sealed class DetailResult
{
    public List<DetailRow> Rows { get; set; } = new();
    public int Count => Rows.Count;

    /// <summary>上限に当たって、まだ先があるか。</summary>
    public bool HasMore { get; set; }

    public int Limit { get; set; }
    public decimal TotalAmount { get; set; }

    /// <summary>実際に探した日付の範囲。期間から直したときに入る。</summary>
    public DateTime? RangeFrom { get; set; }
    public DateTime? RangeTo { get; set; }
}

/// <summary>種類ごとの件数と金額。絞り込みの目安に使う。</summary>
public sealed class DetailBreakdownRow
{
    public string SourceType { get; set; } = "";
    public int Count { get; set; }
    public decimal TotalAmount { get; set; }

    [JsonIgnore]
    public string SourceTypeName => Codes.DetailSourceName(SourceType);
}
