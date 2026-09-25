using System.Text.Json.Serialization;

namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 期日が来る予定の 1 件。
/// 請求書・受取証書 (入金) と、債務・支払証書 (支払) を 1 つに並べたもの。
/// 元はビュー v_due_schedule。
/// </summary>
public sealed class DueScheduleRow
{
    public string Direction { get; set; } = Codes.DueIn;
    public string SourceType { get; set; } = "";
    public int SourceId { get; set; }
    public string SourceNo { get; set; } = "";
    public DateTime DueDate { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public string InstrumentType { get; set; } = Codes.SettleTransfer;
    public decimal Amount { get; set; }
    public string? Description { get; set; }

    [JsonIgnore]
    public string DirectionName => Codes.DueDirectionName(Direction);

    [JsonIgnore]
    public string InstrumentName => Codes.DueInstrumentName(InstrumentType);

    [JsonIgnore]
    public string SourceTypeName => SourceType switch
    {
        "NOTE"    => "証書",
        "INVOICE" => "請求",
        "PAYABLE" => "債務",
        _         => SourceType,
    };

    [JsonIgnore]
    public bool IsIn => Direction == Codes.DueIn;

    [JsonIgnore]
    public bool IsOverdue => DueDate < DateTime.Today;

    /// <summary>入金なら正、支払なら負。資金の増減として見るときに使う。</summary>
    [JsonIgnore]
    public decimal SignedAmount => IsIn ? Amount : -Amount;
}

/// <summary>月別 / 週別のまとめ 1 行。</summary>
public sealed class DueSummaryRow
{
    public DateTime Bucket { get; set; }
    public string Unit { get; set; } = "MONTH";
    public decimal InAmount { get; set; }
    public decimal OutAmount { get; set; }
    public int InCount { get; set; }
    public int OutCount { get; set; }

    /// <summary>この期までの累計残高。並べ直したあとに入れる。</summary>
    public decimal Balance { get; set; }

    [JsonIgnore]
    public decimal NetAmount => InAmount - OutAmount;

    [JsonIgnore]
    public string BucketName => Unit == "WEEK"
        ? $"{Bucket:MM/dd} の週"
        : $"{Bucket:yyyy年M月}";
}

/// <summary>取引先ごとのまとめ 1 行。</summary>
public sealed class DuePartnerRow
{
    public string? PartnerCode { get; set; }
    public string PartnerName { get; set; } = "";
    public decimal InAmount { get; set; }
    public decimal OutAmount { get; set; }
    public DateTime NextDueDate { get; set; }
    public int Count { get; set; }

    [JsonIgnore]
    public decimal NetAmount => InAmount - OutAmount;
}

/// <summary>決済手段ごとのまとめ 1 行。振込と手形の比率を見る。</summary>
public sealed class DueInstrumentRow
{
    public string Direction { get; set; } = Codes.DueIn;
    public string InstrumentType { get; set; } = "";
    public decimal Amount { get; set; }
    public int Count { get; set; }

    [JsonIgnore]
    public string DirectionName => Codes.DueDirectionName(Direction);

    [JsonIgnore]
    public string InstrumentName => Codes.DueInstrumentName(InstrumentType);
}

/// <summary>期日の絞り込み条件。集計と明細で同じものを使う。</summary>
public sealed class DueFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    /// <summary>IN / OUT。null なら両方。</summary>
    public string? Direction { get; set; }

    public string? PartnerCode { get; set; }
    public string? InstrumentType { get; set; }

    /// <summary>MONTH または WEEK。</summary>
    public string Unit { get; set; } = "MONTH";

    /// <summary>残高の推移を出すときの、始まりの残高。</summary>
    public decimal OpeningBalance { get; set; }
}
