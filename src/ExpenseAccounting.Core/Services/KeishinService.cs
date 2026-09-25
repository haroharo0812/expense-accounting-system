using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 経営事項審査。
///
/// 完成工事高は工事マスタから、技術職員数は技術職員名簿から集める。
/// 評点の計算式は m_keishin_score_rule に持たせてあり、告示が改正されても
/// 表の数値を入れ替えるだけで済む。
///
/// ※ 出てくる評点は「試算」である。実際の申請に使う前に、
///   換算表の数値が最新の告示と合っているかを必ず確かめること。
/// </summary>
public sealed class KeishinService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public KeishinService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 許可業種
     *==============================================================*/

    public List<ConstructionType> ListConstructionTypes(bool licensedOnly = false) => _db.Query(@"
SELECT ConstTypeCode, ConstTypeName, ShortName, IsGeneral, IsLicensed, IsSpecific,
       LicenseNo, LicenseDate, DisplayOrder, IsActive
FROM dbo.m_construction_type
WHERE IsActive = 1 AND (@LicensedOnly = 0 OR IsLicensed = 1)
ORDER BY DisplayOrder;",
        r => new ConstructionType
        {
            ConstTypeCode = Database.GetString(r, "ConstTypeCode"),
            ConstTypeName = Database.GetString(r, "ConstTypeName"),
            ShortName = Database.GetString(r, "ShortName"),
            IsGeneral = Database.GetBool(r, "IsGeneral"),
            IsLicensed = Database.GetBool(r, "IsLicensed"),
            IsSpecific = Database.GetBool(r, "IsSpecific"),
            LicenseNo = Database.GetStringOrNull(r, "LicenseNo"),
            LicenseDate = Database.GetDateOrNull(r, "LicenseDate"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@LicensedOnly", licensedOnly));

    public void SaveConstructionType(User actor, ConstructionType t)
    {
        _db.Execute(@"
UPDATE dbo.m_construction_type
SET IsLicensed = @Licensed, IsSpecific = @Specific, LicenseNo = @No, LicenseDate = @Date
WHERE ConstTypeCode = @Code;",
            ("@Code", t.ConstTypeCode), ("@Licensed", t.IsLicensed), ("@Specific", t.IsSpecific),
            ("@No", t.LicenseNo), ("@Date", t.LicenseDate));

        _audit.Log(actor, "KEISHIN_TYPE_SAVE", "CONST_TYPE", t.ConstTypeCode,
            $"{t.ConstTypeName} 許可={t.LicenseText}");
    }

    /*================================================================
     * 技術職員名簿
     *==============================================================*/

    private const string EngineerSelect = @"
SELECT e.EngineerId, e.EmployeeCode, e.EngineerName, e.EngineerKana, e.BirthDate, e.HireDate,
       e.GradeCode, e.QualificationName, e.ConstTypeCode1, e.ConstTypeCode2,
       t1.ConstTypeName AS TypeName1, t2.ConstTypeName AS TypeName2,
       e.CpdUnits, e.IsRetired, e.Remarks, e.IsActive, e.RowVer
FROM dbo.m_engineer e
LEFT JOIN dbo.m_construction_type t1 ON t1.ConstTypeCode = e.ConstTypeCode1
LEFT JOIN dbo.m_construction_type t2 ON t2.ConstTypeCode = e.ConstTypeCode2";

    private static Engineer MapEngineer(SqlDataReader r) => new()
    {
        EngineerId = Database.GetInt(r, "EngineerId"),
        EmployeeCode = Database.GetStringOrNull(r, "EmployeeCode"),
        EngineerName = Database.GetString(r, "EngineerName"),
        EngineerKana = Database.GetStringOrNull(r, "EngineerKana"),
        BirthDate = Database.GetDateOrNull(r, "BirthDate"),
        HireDate = Database.GetDateOrNull(r, "HireDate"),
        GradeCode = Database.GetString(r, "GradeCode"),
        QualificationName = Database.GetStringOrNull(r, "QualificationName"),
        ConstTypeCode1 = Database.GetStringOrNull(r, "ConstTypeCode1"),
        ConstTypeCode2 = Database.GetStringOrNull(r, "ConstTypeCode2"),
        ConstTypeName1 = Database.GetStringOrNull(r, "TypeName1"),
        ConstTypeName2 = Database.GetStringOrNull(r, "TypeName2"),
        CpdUnits = Database.GetDecimal(r, "CpdUnits"),
        IsRetired = Database.GetBool(r, "IsRetired"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        IsActive = Database.GetBool(r, "IsActive"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Engineer> ListEngineers(bool activeOnly = true) =>
        _db.Query(EngineerSelect + @"
WHERE (@ActiveOnly = 0 OR (e.IsActive = 1 AND e.IsRetired = 0))
ORDER BY e.EngineerName;", MapEngineer, ("@ActiveOnly", activeOnly));

    public Engineer? GetEngineer(int id) =>
        _db.QueryFirst(EngineerSelect + " WHERE e.EngineerId = @Id;", MapEngineer, ("@Id", id));

    public int SaveEngineer(User actor, Engineer e)
    {
        if (string.IsNullOrWhiteSpace(e.EngineerName))
            throw new BusinessException("氏名を入力してください。");
        if (e.ConstTypeCode1 is not null && e.ConstTypeCode1 == e.ConstTypeCode2)
            throw new BusinessException("評価対象の業種は、主と従で別の業種を指定してください。");

        var p = new (string, object?)[]
        {
            ("@Id", e.EngineerId),
            ("@Emp", string.IsNullOrWhiteSpace(e.EmployeeCode) ? null : e.EmployeeCode),
            ("@Name", e.EngineerName),
            ("@Kana", e.EngineerKana),
            ("@Birth", e.BirthDate),
            ("@Hire", e.HireDate),
            ("@Grade", e.GradeCode),
            ("@Qual", e.QualificationName),
            ("@T1", string.IsNullOrWhiteSpace(e.ConstTypeCode1) ? null : e.ConstTypeCode1),
            ("@T2", string.IsNullOrWhiteSpace(e.ConstTypeCode2) ? null : e.ConstTypeCode2),
            ("@Cpd", e.CpdUnits),
            ("@Retired", e.IsRetired),
            ("@Remarks", e.Remarks),
            ("@Active", e.IsActive),
        };

        if (e.EngineerId > 0)
        {
            _db.Execute(@"
UPDATE dbo.m_engineer
SET EmployeeCode = @Emp, EngineerName = @Name, EngineerKana = @Kana, BirthDate = @Birth,
    HireDate = @Hire, GradeCode = @Grade, QualificationName = @Qual,
    ConstTypeCode1 = @T1, ConstTypeCode2 = @T2, CpdUnits = @Cpd,
    IsRetired = @Retired, Remarks = @Remarks, IsActive = @Active, UpdatedAt = SYSDATETIME()
WHERE EngineerId = @Id;", p);
        }
        else
        {
            e.EngineerId = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.m_engineer
 (EmployeeCode, EngineerName, EngineerKana, BirthDate, HireDate, GradeCode, QualificationName,
  ConstTypeCode1, ConstTypeCode2, CpdUnits, IsRetired, Remarks, IsActive)
OUTPUT INSERTED.EngineerId
VALUES (@Emp, @Name, @Kana, @Birth, @Hire, @Grade, @Qual, @T1, @T2, @Cpd, @Retired, @Remarks, @Active);", p));
        }

        _audit.Log(actor, "ENGINEER_SAVE", "ENGINEER", e.EngineerId.ToString(),
            $"{e.EngineerName} {e.GradeName}");
        return e.EngineerId;
    }

    public void DeleteEngineer(User actor, int id)
    {
        var used = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.m_project WHERE ChiefEngineerId = @Id;", ("@Id", id)));
        if (used > 0)
            throw new BusinessException($"この技術者は {used} 件の工事に配置されています。削除ではなく退職の印を付けてください。");

        _db.Execute("DELETE FROM dbo.m_engineer WHERE EngineerId = @Id;", ("@Id", id));
        _audit.Log(actor, "ENGINEER_DELETE", "ENGINEER", id.ToString(), "技術者を削除");
    }

    /*================================================================
     * 評点の換算表
     *==============================================================*/

    public List<KeishinScoreRule> ListScoreRules(string? ruleType = null) => _db.Query(@"
SELECT ScoreRuleId, RuleType, RuleKey, LowerBound, UpperBound, Slope, Intercept,
       MinScore, MaxScore, Description, IsActive
FROM dbo.m_keishin_score_rule
WHERE IsActive = 1 AND (@Type IS NULL OR RuleType = @Type)
ORDER BY RuleType, RuleKey, LowerBound;",
        r => new KeishinScoreRule
        {
            ScoreRuleId = Database.GetInt(r, "ScoreRuleId"),
            RuleType = Database.GetString(r, "RuleType"),
            RuleKey = Database.GetStringOrNull(r, "RuleKey"),
            LowerBound = Database.GetDecimal(r, "LowerBound"),
            UpperBound = Database.GetDecimalOrNull(r, "UpperBound"),
            Slope = Database.GetDecimal(r, "Slope"),
            Intercept = Database.GetDecimal(r, "Intercept"),
            MinScore = Database.GetDecimalOrNull(r, "MinScore"),
            MaxScore = Database.GetDecimalOrNull(r, "MaxScore"),
            Description = Database.GetStringOrNull(r, "Description"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@Type", ruleType));

    public void SaveScoreRule(User actor, KeishinScoreRule rule)
    {
        _db.Execute(@"
UPDATE dbo.m_keishin_score_rule
SET LowerBound = @Lo, UpperBound = @Hi, Slope = @Slope, Intercept = @Int,
    MinScore = @Min, MaxScore = @Max, Description = @Desc
WHERE ScoreRuleId = @Id;",
            ("@Id", rule.ScoreRuleId), ("@Lo", rule.LowerBound), ("@Hi", rule.UpperBound),
            ("@Slope", rule.Slope), ("@Int", rule.Intercept),
            ("@Min", rule.MinScore), ("@Max", rule.MaxScore), ("@Desc", rule.Description));

        _audit.Log(actor, "KEISHIN_RULE_SAVE", "KEISHIN_RULE", rule.ScoreRuleId.ToString(),
            $"{rule.RuleType} {rule.Description}");
    }

    /// <summary>換算表のうち、告示の数値に入れ替えていないものの件数。</summary>
    public int CountProvisionalRules() => Convert.ToInt32(_db.Scalar(
        "SELECT COUNT(*) FROM dbo.m_keishin_score_rule WHERE IsActive = 1 AND Description LIKE N'%仮置き%';"));

    /// <summary>区分ごとの一次式を当てはめる。該当がなければ 0。</summary>
    private decimal ApplyRule(List<KeishinScoreRule> rules, string ruleType, decimal value, string? key = null)
    {
        var band = rules
            .Where(r => r.RuleType == ruleType && (key is null || r.RuleKey == key))
            .FirstOrDefault(r => r.Contains(value));

        // 上限を超えている場合は最後の区分を使う
        band ??= rules
            .Where(r => r.RuleType == ruleType && (key is null || r.RuleKey == key))
            .OrderByDescending(r => r.LowerBound)
            .FirstOrDefault();

        return band?.Apply(value) ?? 0m;
    }

    /*================================================================
     * 経審の申請
     *==============================================================*/

    private const string KeishinSelect = @"
SELECT KeishinId, KeishinNo, BaseDate, FiscalYear, Title, Status, AverageYears,
       TotalSales, ScoreX1, EquityAmount, AverageProfit, ScoreX2,
       AnalysisScoreA, ScoreY, AnalysisAgency, AnalysisDate,
       EngineerPoints, PrimeSales, ScoreZ, ScoreW,
       HasHealthInsurance, HasPensionInsurance, HasEmploymentInsurance, HasRetirementPlan,
       HasLegalWelfare, HasIso9001, HasIso14001, HasEcoAction21,
       YoungEngineerRate, ViolationCount, ScoreP, CalculatedAt, Remarks,
       CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, RowVer
FROM dbo.t_keishin";

    private static Keishin MapKeishin(SqlDataReader r) => new()
    {
        KeishinId = Database.GetInt(r, "KeishinId"),
        KeishinNo = Database.GetString(r, "KeishinNo"),
        BaseDate = Database.GetDate(r, "BaseDate"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        Title = Database.GetString(r, "Title"),
        Status = Database.GetString(r, "Status"),
        AverageYears = Database.GetByte(r, "AverageYears"),
        TotalSales = Database.GetDecimal(r, "TotalSales"),
        ScoreX1 = Database.GetDecimal(r, "ScoreX1"),
        EquityAmount = Database.GetDecimal(r, "EquityAmount"),
        AverageProfit = Database.GetDecimal(r, "AverageProfit"),
        ScoreX2 = Database.GetDecimal(r, "ScoreX2"),
        AnalysisScoreA = Database.GetDecimal(r, "AnalysisScoreA"),
        ScoreY = Database.GetDecimal(r, "ScoreY"),
        AnalysisAgency = Database.GetStringOrNull(r, "AnalysisAgency"),
        AnalysisDate = Database.GetDateOrNull(r, "AnalysisDate"),
        EngineerPoints = Database.GetDecimal(r, "EngineerPoints"),
        PrimeSales = Database.GetDecimal(r, "PrimeSales"),
        ScoreZ = Database.GetDecimal(r, "ScoreZ"),
        ScoreW = Database.GetDecimal(r, "ScoreW"),
        HasHealthInsurance = Database.GetBool(r, "HasHealthInsurance"),
        HasPensionInsurance = Database.GetBool(r, "HasPensionInsurance"),
        HasEmploymentInsurance = Database.GetBool(r, "HasEmploymentInsurance"),
        HasRetirementPlan = Database.GetBool(r, "HasRetirementPlan"),
        HasLegalWelfare = Database.GetBool(r, "HasLegalWelfare"),
        HasIso9001 = Database.GetBool(r, "HasIso9001"),
        HasIso14001 = Database.GetBool(r, "HasIso14001"),
        HasEcoAction21 = Database.GetBool(r, "HasEcoAction21"),
        YoungEngineerRate = Database.GetDecimal(r, "YoungEngineerRate"),
        ViolationCount = Database.GetInt(r, "ViolationCount"),
        ScoreP = Database.GetDecimal(r, "ScoreP"),
        CalculatedAt = Database.GetDateOrNull(r, "CalculatedAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Keishin> ListKeishin() =>
        _db.Query(KeishinSelect + " ORDER BY BaseDate DESC, KeishinId DESC;", MapKeishin);

    public Keishin? Get(int id)
    {
        var k = _db.QueryFirst(KeishinSelect + " WHERE KeishinId = @Id;", MapKeishin, ("@Id", id));
        if (k is null) return null;
        k.Works = ListWorks(id);
        k.Engineers = ListKeishinEngineers(id);
        return k;
    }

    public List<KeishinWork> ListWorks(int keishinId) => _db.Query(@"
SELECT w.KeishinWorkId, w.KeishinId, w.ConstTypeCode, t.ConstTypeName, w.FiscalYear,
       w.PrimePublicAmount, w.PrimePrivateAmount, w.SubAmount, w.ProjectCount, w.IsManual
FROM dbo.t_keishin_work w
INNER JOIN dbo.m_construction_type t ON t.ConstTypeCode = w.ConstTypeCode
WHERE w.KeishinId = @Id
ORDER BY t.DisplayOrder, w.FiscalYear DESC;",
        r => new KeishinWork
        {
            KeishinWorkId = Database.GetInt(r, "KeishinWorkId"),
            KeishinId = Database.GetInt(r, "KeishinId"),
            ConstTypeCode = Database.GetString(r, "ConstTypeCode"),
            ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
            FiscalYear = Database.GetInt(r, "FiscalYear"),
            PrimePublicAmount = Database.GetDecimal(r, "PrimePublicAmount"),
            PrimePrivateAmount = Database.GetDecimal(r, "PrimePrivateAmount"),
            SubAmount = Database.GetDecimal(r, "SubAmount"),
            ProjectCount = Database.GetInt(r, "ProjectCount"),
            IsManual = Database.GetBool(r, "IsManual"),
        }, ("@Id", keishinId));

    public List<KeishinEngineer> ListKeishinEngineers(int keishinId) => _db.Query(@"
SELECT e.KeishinEngineerId, e.KeishinId, e.ConstTypeCode, t.ConstTypeName,
       e.GradeCode, e.PersonCount, e.UnitPoint, e.TotalPoint
FROM dbo.t_keishin_engineer e
INNER JOIN dbo.m_construction_type t ON t.ConstTypeCode = e.ConstTypeCode
WHERE e.KeishinId = @Id
ORDER BY t.DisplayOrder, e.GradeCode;",
        r => new KeishinEngineer
        {
            KeishinEngineerId = Database.GetInt(r, "KeishinEngineerId"),
            KeishinId = Database.GetInt(r, "KeishinId"),
            ConstTypeCode = Database.GetString(r, "ConstTypeCode"),
            ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
            GradeCode = Database.GetString(r, "GradeCode"),
            PersonCount = Database.GetInt(r, "PersonCount"),
            UnitPoint = Database.GetDecimal(r, "UnitPoint"),
            TotalPoint = Database.GetDecimal(r, "TotalPoint"),
        }, ("@Id", keishinId));

    public int Create(User actor, int fiscalYear, DateTime baseDate, string title)
    {
        return _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextKeishinNo(con, tx, baseDate);

            var id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_keishin (KeishinNo, BaseDate, FiscalYear, Title, Status, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.KeishinId
VALUES (@No, @Date, @Year, @Title, @Status, @User, @User);",
                ("@No", no), ("@Date", baseDate.Date), ("@Year", fiscalYear),
                ("@Title", title), ("@Status", Codes.KsnDraft), ("@User", actor.UserId)));

            AuditService.Log(con, tx, actor, "KEISHIN_CREATED", "KEISHIN", id.ToString(), $"{no} {title}");
            return id;
        });
    }

    public void Delete(User actor, int id)
    {
        var k = Get(id) ?? throw new BusinessException("経審が見つかりません。");
        if (k.Status == Codes.KsnSubmitted)
            throw new BusinessException("提出済みの経審は削除できません。");

        _db.Execute("DELETE FROM dbo.t_keishin WHERE KeishinId = @Id;", ("@Id", id));
        _audit.Log(actor, "KEISHIN_DELETED", "KEISHIN", id.ToString(), k.KeishinNo);
    }

    public void Save(User actor, Keishin k)
    {
        if (!k.IsEditable) throw new BusinessException("提出済みの経審は変更できません。");

        _db.Execute(@"
UPDATE dbo.t_keishin
SET Title = @Title, BaseDate = @Date, FiscalYear = @Year, AverageYears = @Avg,
    EquityAmount = @Equity, AverageProfit = @Profit,
    AnalysisScoreA = @A, AnalysisAgency = @Agency, AnalysisDate = @AnalysisDate,
    HasHealthInsurance = @W1, HasPensionInsurance = @W2, HasEmploymentInsurance = @W3,
    HasRetirementPlan = @W4, HasLegalWelfare = @W5, HasIso9001 = @W6,
    HasIso14001 = @W7, HasEcoAction21 = @W8, ViolationCount = @W10,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE KeishinId = @Id;",
            ("@Id", k.KeishinId), ("@Title", k.Title), ("@Date", k.BaseDate.Date),
            ("@Year", k.FiscalYear), ("@Avg", (byte)k.AverageYears),
            ("@Equity", k.EquityAmount), ("@Profit", k.AverageProfit),
            ("@A", k.AnalysisScoreA), ("@Agency", k.AnalysisAgency), ("@AnalysisDate", k.AnalysisDate),
            ("@W1", k.HasHealthInsurance), ("@W2", k.HasPensionInsurance),
            ("@W3", k.HasEmploymentInsurance), ("@W4", k.HasRetirementPlan),
            ("@W5", k.HasLegalWelfare), ("@W6", k.HasIso9001),
            ("@W7", k.HasIso14001), ("@W8", k.HasEcoAction21), ("@W10", k.ViolationCount),
            ("@Remarks", k.Remarks), ("@User", actor.UserId));

        _audit.Log(actor, "KEISHIN_SAVED", "KEISHIN", k.KeishinId.ToString(), k.Title);
    }

    public void Submit(User actor, int id)
    {
        var k = Get(id) ?? throw new BusinessException("経審が見つかりません。");
        if (k.Status == Codes.KsnDraft) throw new BusinessException("先に評点を試算してください。");

        _db.Execute("UPDATE dbo.t_keishin SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User WHERE KeishinId = @Id;",
            ("@Id", id), ("@Status", Codes.KsnSubmitted), ("@User", actor.UserId));
        _audit.Log(actor, "KEISHIN_SUBMITTED", "KEISHIN", id.ToString(), k.KeishinNo);
    }

    /*================================================================
     * 完成工事高の集計
     *==============================================================*/

    /// <summary>
    /// 工事マスタから、業種別・年度別の完成工事高を集計して取り込む。
    ///
    /// 対象は「完成した工事」で、経審の対象に印が付いているもの。
    /// JV の工事は自社の出資比率をかけた額を計上する。
    /// 手で直した行 (IsManual) は上書きしない。
    /// </summary>
    public int CollectWorks(User actor, int keishinId)
    {
        var k = Get(keishinId) ?? throw new BusinessException("経審が見つかりません。");
        if (!k.IsEditable) throw new BusinessException("提出済みの経審は変更できません。");

        var years = k.TargetYears.ToList();

        var rows = _db.Query(@"
SELECT p.ConstTypeCode,
       p.CompletionFiscalYear AS Y,
       p.OrderType, p.IsPublicWork,
       SUM(p.ContractAmount * (CASE WHEN p.IsJv = 1 THEN p.JvShareRate ELSE 100 END) / 100.0) AS Amount,
       COUNT(*) AS Cnt
FROM dbo.m_project p
WHERE p.IsKeishinTarget = 1
  AND p.ConstTypeCode IS NOT NULL
  AND p.CompletionFiscalYear IS NOT NULL
  AND p.Status IN (N'DONE', N'CLOSED')
  AND p.CompletionFiscalYear IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@Years, ','))
GROUP BY p.ConstTypeCode, p.CompletionFiscalYear, p.OrderType, p.IsPublicWork;",
            r => (Type: Database.GetString(r, "ConstTypeCode"),
                  Year: Database.GetInt(r, "Y"),
                  OrderType: Database.GetString(r, "OrderType"),
                  IsPublic: Database.GetBool(r, "IsPublicWork"),
                  Amount: Database.GetDecimal(r, "Amount"),
                  Count: Database.GetInt(r, "Cnt")),
            ("@Years", string.Join(",", years)));

        var manual = ListWorks(keishinId).Where(w => w.IsManual)
            .Select(w => (w.ConstTypeCode, w.FiscalYear)).ToHashSet();

        return _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx,
                "DELETE FROM dbo.t_keishin_work WHERE KeishinId = @Id AND IsManual = 0;",
                ("@Id", keishinId));

            var agg = new Dictionary<(string Type, int Year), KeishinWork>();

            foreach (var r in rows)
            {
                if (manual.Contains((r.Type, r.Year))) continue;

                var key = (r.Type, r.Year);
                if (!agg.TryGetValue(key, out var w))
                {
                    w = new KeishinWork { KeishinId = keishinId, ConstTypeCode = r.Type, FiscalYear = r.Year };
                    agg[key] = w;
                }

                if (r.OrderType == Codes.OrderPrime)
                {
                    if (r.IsPublic) w.PrimePublicAmount += r.Amount;
                    else w.PrimePrivateAmount += r.Amount;
                }
                else
                {
                    w.SubAmount += r.Amount;
                }
                w.ProjectCount += r.Count;
            }

            foreach (var w in agg.Values)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_keishin_work
 (KeishinId, ConstTypeCode, FiscalYear, PrimePublicAmount, PrimePrivateAmount, SubAmount, ProjectCount, IsManual)
VALUES (@Id, @Type, @Year, @Pub, @Pri, @Sub, @Cnt, 0);",
                    ("@Id", keishinId), ("@Type", w.ConstTypeCode), ("@Year", w.FiscalYear),
                    ("@Pub", Math.Round(w.PrimePublicAmount, 0, MidpointRounding.AwayFromZero)),
                    ("@Pri", Math.Round(w.PrimePrivateAmount, 0, MidpointRounding.AwayFromZero)),
                    ("@Sub", Math.Round(w.SubAmount, 0, MidpointRounding.AwayFromZero)),
                    ("@Cnt", w.ProjectCount));
            }

            AuditService.Log(con, tx, actor, "KEISHIN_WORKS_COLLECTED", "KEISHIN", keishinId.ToString(),
                $"完成工事高を {agg.Count} 件集計");
            return agg.Count;
        });
    }

    public void SaveWork(User actor, KeishinWork w)
    {
        _db.Execute(@"
MERGE dbo.t_keishin_work WITH (HOLDLOCK) AS t
USING (SELECT @Id AS KeishinId, @Type AS ConstTypeCode, @Year AS FiscalYear) AS s
    ON t.KeishinId = s.KeishinId AND t.ConstTypeCode = s.ConstTypeCode AND t.FiscalYear = s.FiscalYear
WHEN MATCHED THEN UPDATE SET
    PrimePublicAmount = @Pub, PrimePrivateAmount = @Pri, SubAmount = @Sub, IsManual = 1
WHEN NOT MATCHED THEN INSERT
    (KeishinId, ConstTypeCode, FiscalYear, PrimePublicAmount, PrimePrivateAmount, SubAmount, IsManual)
    VALUES (@Id, @Type, @Year, @Pub, @Pri, @Sub, 1);",
            ("@Id", w.KeishinId), ("@Type", w.ConstTypeCode), ("@Year", w.FiscalYear),
            ("@Pub", w.PrimePublicAmount), ("@Pri", w.PrimePrivateAmount), ("@Sub", w.SubAmount));

        _audit.Log(actor, "KEISHIN_WORK_SAVED", "KEISHIN", w.KeishinId.ToString(),
            $"{w.ConstTypeCode} {w.FiscalYear}年度 を手入力");
    }

    /// <summary>技術職員名簿から、業種別・区分別の人数と点数を集計する。</summary>
    public int CollectEngineers(User actor, int keishinId)
    {
        var k = Get(keishinId) ?? throw new BusinessException("経審が見つかりません。");
        if (!k.IsEditable) throw new BusinessException("提出済みの経審は変更できません。");

        var rules = ListScoreRules(Codes.RuleEngineer);
        var engineers = ListEngineers().Where(e => e.IsEligibleAt(k.BaseDate)).ToList();

        var agg = new Dictionary<(string Type, string Grade), int>();
        foreach (var e in engineers)
        {
            foreach (var type in e.ConstTypes)
            {
                var key = (type, e.GradeCode);
                agg[key] = agg.GetValueOrDefault(key) + 1;
            }
        }

        return _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, "DELETE FROM dbo.t_keishin_engineer WHERE KeishinId = @Id;",
                ("@Id", keishinId));

            foreach (var ((type, grade), count) in agg)
            {
                var unit = rules.FirstOrDefault(r => r.RuleKey == grade)?.Intercept ?? 1m;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_keishin_engineer (KeishinId, ConstTypeCode, GradeCode, PersonCount, UnitPoint, TotalPoint)
VALUES (@Id, @Type, @Grade, @Cnt, @Unit, @Total);",
                    ("@Id", keishinId), ("@Type", type), ("@Grade", grade),
                    ("@Cnt", count), ("@Unit", unit), ("@Total", unit * count));
            }

            // 若年技術者の比率も一緒に入れておく
            var young = engineers.Count(e => e.IsYoungAt(k.BaseDate));
            var rate = engineers.Count == 0 ? 0m
                : Math.Round(young * 100m / engineers.Count, 4);

            Database.Execute(con, tx,
                "UPDATE dbo.t_keishin SET YoungEngineerRate = @Rate WHERE KeishinId = @Id;",
                ("@Id", keishinId), ("@Rate", rate));

            AuditService.Log(con, tx, actor, "KEISHIN_ENGINEERS_COLLECTED", "KEISHIN", keishinId.ToString(),
                $"技術職員 {engineers.Count} 名 / 区分 {agg.Count} 件");
            return agg.Count;
        });
    }

    /*================================================================
     * 評点の計算
     *==============================================================*/

    /// <summary>
    /// X1 / X2 / Y / Z / W から総合評定値 P を求める。
    ///
    ///   P = 0.25 X1 + 0.15 X2 + 0.20 Y + 0.25 Z + 0.15 W
    ///
    /// 金額は千円単位で換算表に当てる。
    /// </summary>
    public KeishinBreakdown Calculate(User actor, int keishinId)
    {
        var k = Get(keishinId) ?? throw new BusinessException("経審が見つかりません。");
        if (!k.IsEditable) throw new BusinessException("提出済みの経審は変更できません。");

        var rules = ListScoreRules();
        var b = new KeishinBreakdown();

        /*--- X1 : 完成工事高 (平均) ---*/
        var avgYears = k.AverageTargetYears.ToHashSet();
        var target = k.Works.Where(w => avgYears.Contains(w.FiscalYear)).ToList();
        var totalSales = target.Sum(w => w.TotalAmount) / Math.Max(1, k.AverageYears);
        var primeSales = target.Sum(w => w.PrimeAmount) / Math.Max(1, k.AverageYears);

        b.X1 = ApplyRule(rules, Codes.RuleX1Sales, ToThousand(totalSales));

        /*--- X2 : 自己資本額と平均利益額 ---*/
        var x2Capital = ApplyRule(rules, Codes.RuleX2Capital, ToThousand(k.EquityAmount));
        var x2Profit = ApplyRule(rules, Codes.RuleX2Profit, ToThousand(k.AverageProfit));
        b.X2 = Math.Round((x2Capital + x2Profit) / 2m, 0, MidpointRounding.AwayFromZero);

        /*--- Y : 経営状況分析 ---*/
        b.Y = ApplyRule(rules, Codes.RuleYScore, k.AnalysisScoreA);
        if (k.AnalysisScoreA == 0m)
            b.Notes.Add("経営状況分析の A 点が入っていません。登録経営状況分析機関の通知書の値を入れてください。");

        /*--- Z : 技術力 ---*/
        var engineerPoints = k.Engineers.Sum(e => e.TotalPoint);
        var zEngineer = ApplyRule(rules, Codes.RuleZEngineer, engineerPoints);
        var zSales = ApplyRule(rules, Codes.RuleZSales, ToThousand(primeSales));
        b.Z = Math.Round(zEngineer * 0.8m + zSales * 0.2m, 0, MidpointRounding.AwayFromZero);

        /*--- W : その他審査項目 ---*/
        decimal w = 0;
        decimal Item(string key) => rules.FirstOrDefault(
            r => r.RuleType == Codes.RuleWItem && r.RuleKey == key)?.Intercept ?? 0m;

        if (!k.HasHealthInsurance) w += Item("HEALTH");
        if (!k.HasPensionInsurance) w += Item("PENSION");
        if (!k.HasEmploymentInsurance) w += Item("EMPLOYMENT");
        if (k.HasRetirementPlan) w += Item("RETIREMENT");
        if (k.HasLegalWelfare) w += Item("WELFARE");
        if (k.HasIso9001) w += Item("ISO9001");
        if (k.HasIso14001) w += Item("ISO14001");
        if (k.HasEcoAction21) w += Item("ECOACTION");
        if (k.YoungEngineerRate >= 15m) w += Item("YOUNG");
        if (k.ViolationCount > 0) w += Item("VIOLATION") * k.ViolationCount;

        var scale = Item("SCALE");
        b.W = Math.Round(w * (scale == 0 ? 1m : scale), 0, MidpointRounding.AwayFromZero);

        /*--- P : 総合評定値 ---*/
        b.P = Math.Round(
            0.25m * b.X1 + 0.15m * b.X2 + 0.20m * b.Y + 0.25m * b.Z + 0.15m * b.W,
            0, MidpointRounding.AwayFromZero);

        var provisional = CountProvisionalRules();
        if (provisional > 0)
            b.Notes.Add($"評点の換算表に、告示の数値へ入れ替えていない行が {provisional} 件あります。" +
                        "この試算はそのまま申請には使えません。");

        _db.Execute(@"
UPDATE dbo.t_keishin
SET TotalSales = @Sales, ScoreX1 = @X1, ScoreX2 = @X2, ScoreY = @Y,
    EngineerPoints = @EP, PrimeSales = @PS, ScoreZ = @Z, ScoreW = @W, ScoreP = @P,
    Status = @Status, CalculatedAt = SYSDATETIME(), UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE KeishinId = @Id;",
            ("@Id", keishinId), ("@Sales", Math.Round(totalSales, 0, MidpointRounding.AwayFromZero)),
            ("@X1", b.X1), ("@X2", b.X2), ("@Y", b.Y),
            ("@EP", engineerPoints), ("@PS", Math.Round(primeSales, 0, MidpointRounding.AwayFromZero)),
            ("@Z", b.Z), ("@W", b.W), ("@P", b.P),
            ("@Status", Codes.KsnCalculated), ("@User", actor.UserId));

        _audit.Log(actor, "KEISHIN_CALCULATED", "KEISHIN", keishinId.ToString(),
            $"P={b.P} (X1={b.X1} X2={b.X2} Y={b.Y} Z={b.Z} W={b.W})");

        return b;
    }

    private static decimal ToThousand(decimal yen) => Math.Round(yen / 1000m, 0, MidpointRounding.AwayFromZero);

    /*================================================================
     * 帳票
     *==============================================================*/

    /// <summary>工事経歴書 (様式第二号) の元になる工事の一覧。</summary>
    public List<KeishinProjectRow> GetProjectHistory(int fiscalYear, string? constTypeCode = null) => _db.Query(@"
SELECT p.ProjectCode, p.ProjectName, pt.PartnerName, p.ConstTypeCode, ct.ConstTypeName,
       p.OrderType, p.IsPublicWork, p.IsJv, p.SiteAddress, p.StartDate, p.ActualEndDate,
       p.ContractAmount * (CASE WHEN p.IsJv = 1 THEN p.JvShareRate ELSE 100 END) / 100.0 AS Amount,
       p.CompletionFiscalYear, e.EngineerName, p.EngineerRole
FROM dbo.m_project p
LEFT JOIN dbo.m_partner pt ON pt.PartnerCode = p.PartnerCode
LEFT JOIN dbo.m_construction_type ct ON ct.ConstTypeCode = p.ConstTypeCode
LEFT JOIN dbo.m_engineer e ON e.EngineerId = p.ChiefEngineerId
WHERE p.IsKeishinTarget = 1
  AND p.Status IN (N'DONE', N'CLOSED')
  AND (@Year = 0 OR p.CompletionFiscalYear = @Year)
  AND (@Type IS NULL OR p.ConstTypeCode = @Type)
ORDER BY p.ContractAmount DESC;",
        r => new KeishinProjectRow
        {
            ProjectCode = Database.GetString(r, "ProjectCode"),
            ProjectName = Database.GetString(r, "ProjectName"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            ConstTypeCode = Database.GetStringOrNull(r, "ConstTypeCode"),
            ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
            OrderType = Database.GetString(r, "OrderType"),
            IsPublicWork = Database.GetBool(r, "IsPublicWork"),
            IsJv = Database.GetBool(r, "IsJv"),
            SiteAddress = Database.GetStringOrNull(r, "SiteAddress"),
            StartDate = Database.GetDateOrNull(r, "StartDate"),
            ActualEndDate = Database.GetDateOrNull(r, "ActualEndDate"),
            ContractAmount = Database.GetDecimal(r, "Amount"),
            CompletionFiscalYear = Database.GetIntOrNull(r, "CompletionFiscalYear"),
            ChiefEngineerName = Database.GetStringOrNull(r, "EngineerName"),
            EngineerRole = Database.GetStringOrNull(r, "EngineerRole"),
        }, ("@Year", fiscalYear), ("@Type", constTypeCode));
}
