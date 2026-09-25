namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 経営事項審査
 *==================================================================*/

/// <summary>建設業の許可業種 (建設業法の 29 業種)。</summary>
public sealed class ConstructionType
{
    public string ConstTypeCode { get; set; } = "";
    public string ConstTypeName { get; set; } = "";
    public string ShortName { get; set; } = "";
    public bool IsGeneral { get; set; }
    public bool IsLicensed { get; set; }
    public bool IsSpecific { get; set; }
    public string? LicenseNo { get; set; }
    public DateTime? LicenseDate { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string LicenseText => !IsLicensed ? "" : IsSpecific ? "特定" : "一般";
    public string Display => $"{ConstTypeCode} {ConstTypeName}";
}

/// <summary>技術職員名簿の 1 人。</summary>
public sealed class Engineer
{
    public int EngineerId { get; set; }
    public string? EmployeeCode { get; set; }
    public string EngineerName { get; set; } = "";
    public string? EngineerKana { get; set; }
    public DateTime? BirthDate { get; set; }
    public DateTime? HireDate { get; set; }
    public string GradeCode { get; set; } = Codes.GradeL6;
    public string? QualificationName { get; set; }
    public string? ConstTypeCode1 { get; set; }
    public string? ConstTypeCode2 { get; set; }
    public string? ConstTypeName1 { get; set; }
    public string? ConstTypeName2 { get; set; }
    public decimal CpdUnits { get; set; }
    public bool IsRetired { get; set; }
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[]? RowVer { get; set; }

    public string GradeName => Codes.EngineerGradeName(GradeCode);

    public int? AgeAt(DateTime date)
    {
        if (BirthDate is not { } b) return null;
        var age = date.Year - b.Year;
        if (date < b.AddYears(age)) age--;
        return age;
    }

    /// <summary>審査基準日に若年 (35 歳未満) か。W 点の加点の判定に使う。</summary>
    public bool IsYoungAt(DateTime baseDate) => AgeAt(baseDate) is { } a && a < 35;

    /// <summary>
    /// 審査基準日に評価の対象になるか。
    /// 在籍が 6 か月を超えていることが要件。
    /// </summary>
    public bool IsEligibleAt(DateTime baseDate)
    {
        if (IsRetired || !IsActive) return false;
        if (HireDate is not { } h) return true;
        return h.AddMonths(6) <= baseDate;
    }

    /// <summary>評価対象の業種 (最大 2 つ)。</summary>
    public IEnumerable<string> ConstTypes
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ConstTypeCode1)) yield return ConstTypeCode1!;
            if (!string.IsNullOrWhiteSpace(ConstTypeCode2)) yield return ConstTypeCode2!;
        }
    }
}

/// <summary>評点の換算規則。区分ごとの一次式。</summary>
public sealed class KeishinScoreRule
{
    public int ScoreRuleId { get; set; }
    public string RuleType { get; set; } = "";
    public string? RuleKey { get; set; }
    public decimal LowerBound { get; set; }
    public decimal? UpperBound { get; set; }
    public decimal Slope { get; set; }
    public decimal Intercept { get; set; }
    public decimal? MinScore { get; set; }
    public decimal? MaxScore { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public bool Contains(decimal value) =>
        value >= LowerBound && (UpperBound is null || value < UpperBound);

    /// <summary>この区分の式を当てはめる。</summary>
    public decimal Apply(decimal value)
    {
        var score = Slope * value + Intercept;
        if (MinScore is { } min && score < min) score = min;
        if (MaxScore is { } max && score > max) score = max;
        return Math.Round(score, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>告示の数値で置き換える前の仮置きか。</summary>
    public bool IsProvisional => Description?.Contains("仮置き") == true;
}

/// <summary>業種別・年度別の完成工事高。</summary>
public sealed class KeishinWork
{
    public int KeishinWorkId { get; set; }
    public int KeishinId { get; set; }
    public string ConstTypeCode { get; set; } = "";
    public string? ConstTypeName { get; set; }
    public int FiscalYear { get; set; }
    public decimal PrimePublicAmount { get; set; }
    public decimal PrimePrivateAmount { get; set; }
    public decimal SubAmount { get; set; }
    public int ProjectCount { get; set; }
    public bool IsManual { get; set; }

    public decimal PrimeAmount => PrimePublicAmount + PrimePrivateAmount;
    public decimal TotalAmount => PrimeAmount + SubAmount;
}

/// <summary>技術職員の区分別人数。</summary>
public sealed class KeishinEngineer
{
    public int KeishinEngineerId { get; set; }
    public int KeishinId { get; set; }
    public string ConstTypeCode { get; set; } = "";
    public string? ConstTypeName { get; set; }
    public string GradeCode { get; set; } = "";
    public int PersonCount { get; set; }
    public decimal UnitPoint { get; set; }
    public decimal TotalPoint { get; set; }

    public string GradeName => Codes.EngineerGradeName(GradeCode);
}

/// <summary>経営事項審査の申請 1 件。</summary>
public sealed class Keishin
{
    public int KeishinId { get; set; }
    public string KeishinNo { get; set; } = "";
    public DateTime BaseDate { get; set; } = DateTime.Today;
    public int FiscalYear { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = Codes.KsnDraft;

    /*--- X1 : 完成工事高 ---*/
    public int AverageYears { get; set; } = 2;
    public decimal TotalSales { get; set; }
    public decimal ScoreX1 { get; set; }

    /*--- X2 : 自己資本額・平均利益額 ---*/
    public decimal EquityAmount { get; set; }
    public decimal AverageProfit { get; set; }
    public decimal ScoreX2 { get; set; }

    /*--- Y : 経営状況分析 ---*/
    public decimal AnalysisScoreA { get; set; }
    public decimal ScoreY { get; set; }
    public string? AnalysisAgency { get; set; }
    public DateTime? AnalysisDate { get; set; }

    /*--- Z : 技術力 ---*/
    public decimal EngineerPoints { get; set; }
    public decimal PrimeSales { get; set; }
    public decimal ScoreZ { get; set; }

    /*--- W : その他審査項目 ---*/
    public decimal ScoreW { get; set; }
    public bool HasHealthInsurance { get; set; } = true;
    public bool HasPensionInsurance { get; set; } = true;
    public bool HasEmploymentInsurance { get; set; } = true;
    public bool HasRetirementPlan { get; set; }
    public bool HasLegalWelfare { get; set; }
    public bool HasIso9001 { get; set; }
    public bool HasIso14001 { get; set; }
    public bool HasEcoAction21 { get; set; }
    public decimal YoungEngineerRate { get; set; }
    public int ViolationCount { get; set; }

    /*--- P : 総合評定値 ---*/
    public decimal ScoreP { get; set; }
    public DateTime? CalculatedAt { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<KeishinWork> Works { get; set; } = new();
    public List<KeishinEngineer> Engineers { get; set; } = new();

    public string StatusName => Codes.KeishinStatusName(Status);
    public bool IsEditable => Status != Codes.KsnSubmitted;

    /// <summary>直前 3 年の年度 (新しい順)。</summary>
    public IEnumerable<int> TargetYears =>
        Enumerable.Range(0, 3).Select(i => FiscalYear - i);

    /// <summary>平均に使う年度 (2 年平均か 3 年平均か)。</summary>
    public IEnumerable<int> AverageTargetYears =>
        Enumerable.Range(0, AverageYears).Select(i => FiscalYear - i);
}

/// <summary>経審の計算結果の内訳 (画面に出す)。</summary>
public sealed class KeishinBreakdown
{
    public decimal X1 { get; set; }
    public decimal X2 { get; set; }
    public decimal Y { get; set; }
    public decimal Z { get; set; }
    public decimal W { get; set; }
    public decimal P { get; set; }

    /// <summary>総合評定値の重み。</summary>
    public static readonly (string Key, string Name, decimal Weight)[] Weights =
    {
        ("X1", "完成工事高",         0.25m),
        ("X2", "自己資本額・利益額", 0.15m),
        ("Y",  "経営状況",           0.20m),
        ("Z",  "技術力",             0.25m),
        ("W",  "その他審査項目",     0.15m),
    };

    public decimal ValueOf(string key) => key switch
    {
        "X1" => X1, "X2" => X2, "Y" => Y, "Z" => Z, "W" => W, _ => 0m,
    };

    public List<string> Notes { get; } = new();
}

/// <summary>工事経歴書の 1 行。</summary>
public sealed class KeishinProjectRow
{
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? PartnerName { get; set; }
    public string? ConstTypeCode { get; set; }
    public string? ConstTypeName { get; set; }
    public string OrderType { get; set; } = Codes.OrderPrime;
    public bool IsPublicWork { get; set; }
    public bool IsJv { get; set; }
    public string? SiteAddress { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public decimal ContractAmount { get; set; }
    public int? CompletionFiscalYear { get; set; }
    public string? ChiefEngineerName { get; set; }
    public string? EngineerRole { get; set; }

    public string OrderTypeName => Codes.OrderTypeName(OrderType);
    public string PublicText => IsPublicWork ? "公共" : "民間";
    public string JvText => IsJv ? "JV" : "単独";
    public string EngineerRoleName => EngineerRole switch
    {
        "SUPER" => "監理技術者",
        "CHIEF" => "主任技術者",
        _ => "",
    };
}
