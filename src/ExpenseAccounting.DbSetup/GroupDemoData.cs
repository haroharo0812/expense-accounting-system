using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.DbSetup;

/// <summary>
/// 追加機能 (グループ会社・連結・工事の経審と積算・生産管理) のデモデータ。
///
/// 会社ごとに別のデータベースへ投入されるため、
/// 「どの会社として振る舞うか」を会社コードで切り替える。
///
/// 内部取引は、親会社と子会社で同じ金額を両建てで計上する。
/// こうしておくと、連結の消去仕訳が実際に効いていることを確かめられる。
/// </summary>
public sealed class GroupDemoData
{
    private readonly Database _db;
    private readonly MasterService _master;
    private readonly JournalService _journal;
    private readonly ProjectService _project;
    private readonly EstimateService _estimate;
    private readonly KeishinService _keishin;
    private readonly ProductionService _production;
    private readonly OrderAcceptanceService _acceptance;
    private readonly Dictionary<string, User> _users;

    private readonly string _companyCode;

    /*--- 内部取引の金額 (親会社と子会社で同じ値を使う) ---*/
    private const decimal SalesToC002 = 22_000_000m;   // 親 → C002 の売上 (税込)
    private const decimal SalesToC003 = 13_200_000m;   // 親 → C003 の売上 (税込)
    private const decimal ReceivableC002 = 5_500_000m; // 期末に残る売掛金 / 買掛金
    private const decimal ReceivableC003 = 3_300_000m;
    private const decimal InvestmentC002 = 60_000_000m;  // 親が持つ C002 株式 (のれんが出る額)
    private const decimal InvestmentC003 = 40_000_000m;  // 親が持つ C003 株式 (60%)

    public GroupDemoData(Database db)
    {
        _db = db;
        var audit = new AuditService(db);
        _master = new MasterService(db, audit);
        _journal = new JournalService(db, audit);
        _project = new ProjectService(db, audit, _master);
        _estimate = new EstimateService(db, audit, _master);
        _keishin = new KeishinService(db, audit, _master);

        var product = new ProductService(db, audit, _master);
        var inventory = new InventoryService(db, audit);
        _production = new ProductionService(db, audit, _master, product, inventory);
        _acceptance = new OrderAcceptanceService(db, audit, _master);

        _users = _master.ListUsers().ToDictionary(u => u.LoginId, StringComparer.OrdinalIgnoreCase);

        _companyCode = _master.GetConfig("COMPANY_CODE", "C001");
    }

    private User U(string loginId) =>
        _users.TryGetValue(loginId, out var u) ? u
        : throw new InvalidOperationException($"利用者 '{loginId}' が見つかりません。");

    private bool IsParent => _companyCode == "C001";

    public void Run()
    {
        Console.WriteLine($"  グループ・追加機能のデモ ({_companyCode}) ...");

        var interco = CreateIntercompanyJournals();
        Console.WriteLine($"    内部取引 {interco} 件");

        var keishin = SetupKeishinData();
        Console.WriteLine($"    経審の項目 {keishin} 件");

        var estimate = CreateEstimate();
        Console.WriteLine($"    積算 {estimate} 件");

        var acceptance = CreateAcceptances();
        Console.WriteLine($"    発注書・請書 {acceptance} 件");

        var production = CreateProductionPlan();
        Console.WriteLine($"    生産計画・外注 {production} 件");
    }

    /*================================================================
     * 1. 内部取引と投資
     *==============================================================*/

    /// <summary>
    /// グループ会社との取引を計上する。
    ///
    ///   親会社 : 子会社へ売った売上と、残っている売掛金、子会社株式の取得
    ///   子会社 : 親会社から買った仕入と、残っている買掛金
    ///
    /// 売上と仕入、売掛金と買掛金が同じ金額になるようにしてあるので、
    /// 連結の自動消去がきれいに消えることを確かめられる。
    /// </summary>
    private int CreateIntercompanyJournals()
    {
        var keiri = U("keiri");
        var count = 0;

        if (IsParent)
        {
            /*--- 子会社への売上 (期中) ---*/
            count += Post(keiri, new DateTime(2026, 6, 25), "グループ会社への売上 (空調サービス)",
                new[]
                {
                    Line(Codes.Debit,  "1140", "D100", SalesToC002, "G002", "売掛金 (空調サービス)"),
                    Line(Codes.Credit, "4120", "D100", SalesToC002, "G002", "内部売上 (空調サービス)"),
                });

            count += Post(keiri, new DateTime(2026, 7, 25), "グループ会社への売上 (設備工業)",
                new[]
                {
                    Line(Codes.Debit,  "1140", "D100", SalesToC003, "G003", "売掛金 (設備工業)"),
                    Line(Codes.Credit, "4120", "D100", SalesToC003, "G003", "内部売上 (設備工業)"),
                });

            /*--- 一部を回収し、期末に債権を残す ---*/
            count += Post(keiri, new DateTime(2026, 8, 31), "グループ会社からの入金",
                new[]
                {
                    Line(Codes.Debit,  "1120", "*", SalesToC002 - ReceivableC002, null, "普通預金 (空調サービス)"),
                    Line(Codes.Credit, "1140", "D100", SalesToC002 - ReceivableC002, "G002", "売掛金の回収"),
                    Line(Codes.Debit,  "1120", "*", SalesToC003 - ReceivableC003, null, "普通預金 (設備工業)"),
                    Line(Codes.Credit, "1140", "D100", SalesToC003 - ReceivableC003, "G003", "売掛金の回収"),
                });

            /*--- 子会社株式の取得 ---*/
            count += Post(keiri, new DateTime(2026, 4, 1), "子会社株式の取得",
                new[]
                {
                    Line(Codes.Debit,  "1650", "*", InvestmentC002, "G002", "サンプル空調サービス株式 (100%)"),
                    Line(Codes.Debit,  "1650", "*", InvestmentC003, "G003", "サンプル設備工業株式 (60%)"),
                    Line(Codes.Credit, "1120", "*", InvestmentC002 + InvestmentC003, null, "普通預金より支払"),
                });
        }
        else
        {
            /*--- 親会社からの仕入 ---*/
            var purchase = _companyCode == "C002" ? SalesToC002 : SalesToC003;
            var payable = _companyCode == "C002" ? ReceivableC002 : ReceivableC003;
            var month = _companyCode == "C002" ? 6 : 7;

            count += Post(keiri, new DateTime(2026, month, 25), "グループ会社からの仕入",
                new[]
                {
                    Line(Codes.Debit,  "5120", "D100", purchase, "G001", "内部仕入 (空調設備)"),
                    Line(Codes.Credit, "2110", "D100", purchase, "G001", "買掛金 (空調設備)"),
                });

            count += Post(keiri, new DateTime(2026, 8, 31), "グループ会社への支払",
                new[]
                {
                    Line(Codes.Debit,  "2110", "D100", purchase - payable, "G001", "買掛金の支払"),
                    Line(Codes.Credit, "1120", "*", purchase - payable, null, "普通預金より支払"),
                });
        }

        return count;
    }

    private static JournalLine Line(char drcr, string account, string dept, decimal amount,
                                    string? partner, string description) => new()
    {
        DrCr = drcr,
        AccountCode = account,
        DeptCode = dept,
        Amount = amount,
        PartnerCode = partner,
        Description = description,
    };

    private int Post(User actor, DateTime date, string description, JournalLine[] lines)
    {
        var journal = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlNormal,
            Description = description,
        };
        journal.Lines.AddRange(lines);

        var id = _journal.Create(actor, journal);
        _journal.Post(actor, id);
        return 1;
    }

    /*================================================================
     * 2. 経営事項審査
     *==============================================================*/

    /// <summary>
    /// 既存の工事に、経審で必要になる項目 (工事種別・元請下請・公共民間・完成年度) を入れ、
    /// 技術職員名簿を作る。
    /// </summary>
    private int SetupKeishinData()
    {
        var count = 0;

        /*--- 2-1. 工事に経審の項目を入れる ---*/
        // 管工事 (09) と電気工事 (08) を交互に割り当て、元請・公共の別も散らす
        count += _db.Execute(@"
WITH numbered AS (
    SELECT ProjectId,
           ROW_NUMBER() OVER (ORDER BY ProjectId) AS rn
    FROM dbo.m_project
)
UPDATE p
SET ConstTypeCode = CASE WHEN n.rn % 3 = 0 THEN N'08' WHEN n.rn % 3 = 1 THEN N'09' ELSE N'21' END,
    OrderType     = CASE WHEN n.rn % 4 = 0 THEN N'SUB' ELSE N'PRIME' END,
    IsPublicWork  = CASE WHEN n.rn % 5 = 0 THEN 1 ELSE 0 END,
    IsKeishinTarget = 1,
    CompletionFiscalYear = CASE
        WHEN p.ActualEndDate IS NOT NULL
            THEN CASE WHEN MONTH(p.ActualEndDate) >= 4 THEN YEAR(p.ActualEndDate) ELSE YEAR(p.ActualEndDate) - 1 END
        ELSE NULL END
FROM dbo.m_project p
INNER JOIN numbered n ON n.ProjectId = p.ProjectId;");

        /*--- 2-2. 技術職員名簿 ---*/
        var engineers = new (string Name, string Kana, string Grade, string Qual, string T1, string? T2, int Age, int Years)[]
        {
            ("伊藤 誠",   "ｲﾄｳ ﾏｺﾄ",     Codes.GradeL1, "1級管工事施工管理技士 (監理講習受講)", "09", "21", 52, 25),
            ("田中 二郎", "ﾀﾅｶ ｼﾞﾛｳ",    Codes.GradeL2, "1級電気工事施工管理技士",              "08", null, 45, 18),
            ("小林 三郎", "ｺﾊﾞﾔｼ ｻﾌﾞﾛｳ", Codes.GradeL2, "1級管工事施工管理技士",                "09", null, 41, 14),
            ("佐藤 健",   "ｻﾄｳ ｹﾝ",       Codes.GradeL5, "2級管工事施工管理技士",                "09", null, 33, 9),
            ("渡辺 優",   "ﾜﾀﾅﾍﾞ ﾕｳ",    Codes.GradeL5, "2級電気工事施工管理技士",              "08", null, 29, 6),
            ("中村 陽",   "ﾅｶﾑﾗ ﾖｳ",     Codes.GradeL3, "監理技術者補佐",                       "21", "09", 31, 8),
            ("加藤 真",   "ｶﾄｳ ﾏｺﾄ",     Codes.GradeL6, "実務経験10年",                         "09", null, 38, 12),
            ("吉田 学",   "ﾖｼﾀﾞ ﾏﾅﾌﾞ",   Codes.GradeL4, "登録配管基幹技能者",                   "09", null, 47, 20),
        };

        var actor = U("ito");
        foreach (var e in engineers)
        {
            _keishin.SaveEngineer(actor, new Engineer
            {
                EngineerName = e.Name,
                EngineerKana = e.Kana,
                GradeCode = e.Grade,
                QualificationName = e.Qual,
                ConstTypeCode1 = e.T1,
                ConstTypeCode2 = e.T2,
                BirthDate = DateTime.Today.AddYears(-e.Age).AddDays(-30),
                HireDate = DateTime.Today.AddYears(-e.Years),
                CpdUnits = 12m,
            });
            count++;
        }

        /*--- 2-3. 許可業種の印 (管・電気・熱絶縁・とび土工・解体) ---*/
        count += _db.Execute(@"
UPDATE dbo.m_construction_type
SET IsLicensed = 1, IsSpecific = CASE WHEN ConstTypeCode IN (N'09', N'08') THEN 1 ELSE 0 END,
    LicenseNo = N'東京都知事許可 (特-8) 第123456号', LicenseDate = '2022-04-01'
WHERE ConstTypeCode IN (N'08', N'09', N'21', N'05', N'29');");

        /*--- 2-4. 経審の申請を 1 件作り、集計して試算する ---*/
        var fiscalYear = CurrentFiscalYear();
        var keishinId = _keishin.Create(actor, fiscalYear,
            new DateTime(fiscalYear + 1, 3, 31), $"{fiscalYear}年度 経営事項審査");

        // 自己資本額と利益額は決算の数字から入れる
        var keishin = _keishin.Get(keishinId)!;
        keishin.EquityAmount = EquityAmount();
        keishin.AverageProfit = AverageProfit();
        keishin.AnalysisScoreA = 0.85m;
        keishin.AnalysisAgency = "登録経営状況分析機関 (サンプル)";
        keishin.AnalysisDate = new DateTime(fiscalYear + 1, 5, 20);
        keishin.HasRetirementPlan = true;
        keishin.HasLegalWelfare = true;
        keishin.HasIso9001 = true;
        _keishin.Save(actor, keishin);

        _keishin.CollectWorks(actor, keishinId);

        // 工事マスタには完成済みの工事が少ないため、直前 3 年の完成工事高は
        // 手入力で補う。経審では過年度の実績も申告するので、
        // 「集計したうえで足りない分を手で入れる」という使い方になる。
        var works = new (string Type, int Offset, decimal Public, decimal Private, decimal Sub)[]
        {
            ("09", 0, 180_000_000m, 420_000_000m,  95_000_000m),   // 管工事
            ("09", 1, 165_000_000m, 395_000_000m, 110_000_000m),
            ("09", 2, 142_000_000m, 360_000_000m,  88_000_000m),
            ("08", 0,  62_000_000m, 148_000_000m,  45_000_000m),   // 電気工事
            ("08", 1,  58_000_000m, 132_000_000m,  38_000_000m),
            ("08", 2,  51_000_000m, 121_000_000m,  42_000_000m),
            ("21", 0,  18_000_000m,  56_000_000m,  24_000_000m),   // 熱絶縁工事
            ("21", 1,  16_000_000m,  49_000_000m,  21_000_000m),
            ("21", 2,  14_000_000m,  44_000_000m,  19_000_000m),
        };

        // 子会社は規模を小さくして、グループ内で差が出るようにする
        var scale = _companyCode switch { "C002" => 0.45m, "C003" => 0.30m, _ => 1.0m };

        foreach (var w in works)
        {
            _keishin.SaveWork(actor, new KeishinWork
            {
                KeishinId = keishinId,
                ConstTypeCode = w.Type,
                FiscalYear = fiscalYear - w.Offset,
                PrimePublicAmount = Math.Round(w.Public * scale, 0),
                PrimePrivateAmount = Math.Round(w.Private * scale, 0),
                SubAmount = Math.Round(w.Sub * scale, 0),
            });
            count++;
        }

        _keishin.CollectEngineers(actor, keishinId);
        _keishin.Calculate(actor, keishinId);
        count++;

        return count;
    }

    private int CurrentFiscalYear()
    {
        var v = _master.GetConfig(Codes.CfgCurrentFiscalYear, "");
        return int.TryParse(v, out var y) ? y
             : DateTime.Today.Month >= 4 ? DateTime.Today.Year : DateTime.Today.Year - 1;
    }

    /// <summary>純資産の合計 (自己資本額)。</summary>
    private decimal EquityAmount()
    {
        var v = _db.Scalar(@"
SELECT SUM(CASE WHEN a.NormalBalance = 'C' THEN b.CreditAmount - b.DebitAmount
                ELSE b.DebitAmount - b.CreditAmount END)
FROM dbo.t_opening_balance b
INNER JOIN dbo.m_account a ON a.AccountCode = b.AccountCode
WHERE a.AccountType = 3;");
        return v is null or DBNull ? 0m : Convert.ToDecimal(v);
    }

    /// <summary>利払前税引前償却前利益のかわりに、単純な営業利益を入れておく。</summary>
    private decimal AverageProfit()
    {
        var v = _db.Scalar(@"
SELECT SUM(CASE WHEN PlCategory = N'SALES' THEN CreditAmount - DebitAmount
                WHEN PlCategory IN (N'COGS', N'SGA') THEN -(DebitAmount - CreditAmount)
                ELSE 0 END)
FROM dbo.v_journal_line_ext
WHERE Status = @Posted AND JournalType NOT IN (@Carry, @Transfer);",
            ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer));

        return v is null or DBNull ? 0m : Math.Max(0m, Convert.ToDecimal(v));
    }

    /*================================================================
     * 3. 積算
     *==============================================================*/

    /// <summary>
    /// 空調設備工事の積算を 1 件作る。
    /// 複合単価 (歩掛) を使った細目と、単価マスタから引いた細目の両方を入れる。
    /// </summary>
    private int CreateEstimate()
    {
        var actor = U("ito");
        var (ct, sm, ga) = _estimate.DefaultRates();

        var project = _project.Search(new ProjectFilter()).FirstOrDefault();
        var partner = _master.ListPartners().FirstOrDefault(p => p.GroupCompanyCode is null);

        var composites = _estimate.ListComposites();
        var prices = _estimate.ListUnitPrices().ToDictionary(p => p.PriceCode, StringComparer.OrdinalIgnoreCase);

        var estimate = new Estimate
        {
            ProjectId = project?.ProjectId,
            PartnerCode = partner?.PartnerCode,
            DeptCode = "D200",
            Title = "本館 3F 空調設備更新工事",
            ConstTypeCode = "09",
            SiteAddress = "東京都千代田区 サンプルビル 3F",
            EstimateDate = DateTime.Today.AddDays(-20),
            CommonTempRate = ct,
            SiteMgmtRate = sm,
            GeneralAdminRate = ga,
            TaxCode = "T10",
            Remarks = "複合単価を使った積算のサンプル。",
        };

        var no = 0;
        void Head(int level, string name) =>
            estimate.Lines.Add(new EstimateLine { LineNo = ++no, ItemLevel = level, ItemName = name });

        void Detail(string name, string? spec, string costType, string unit, decimal qty, decimal price,
                    string? composite = null, string? priceCode = null) =>
            estimate.Lines.Add(new EstimateLine
            {
                LineNo = ++no, ItemLevel = 3, ItemName = name, Spec = spec,
                CostType = costType, UnitName = unit, Quantity = qty, UnitPrice = price,
                CompositeCode = composite, PriceCode = priceCode,
            });

        Head(1, "A 機器設備工事");
        Head(2, "A10 空調機器");

        var pac = composites.FirstOrDefault(c => c.CompositeCode == "CP-PAC-050");
        if (pac is not null)
            Detail("パッケージエアコン 据付 (5.0kW)", "天カセ4方向", Codes.CostMaterial, "台", 8m,
                   pac.TotalCost, composite: pac.CompositeCode);

        if (prices.TryGetValue("M-HEX-500", out var hex))
            Detail(hex.PriceName, hex.Spec, hex.CostType, hex.UnitName, 4m, hex.Price, priceCode: hex.PriceCode);

        Head(1, "B 配管工事");
        Head(2, "B10 冷媒配管");

        var cu = composites.FirstOrDefault(c => c.CompositeCode == "CP-CU-0635");
        if (cu is not null)
            Detail("冷媒配管 敷設 (2分3分)", "被覆銅管", Codes.CostMaterial, "m", 320m,
                   cu.TotalCost, composite: cu.CompositeCode);

        if (prices.TryGetValue("M-VP-040", out var vp))
            Detail(vp.PriceName, vp.Spec, vp.CostType, vp.UnitName, 180m, vp.Price, priceCode: vp.PriceCode);

        Head(1, "C ダクト工事");
        var dct = composites.FirstOrDefault(c => c.CompositeCode == "CP-DCT-GAL");
        if (dct is not null)
            Detail("角ダクト 製作据付", "t=0.6", Codes.CostMaterial, "m2", 150m,
                   dct.TotalCost, composite: dct.CompositeCode);

        Head(1, "D 電気配線工事");
        if (prices.TryGetValue("S-DENKI", out var den))
            Detail(den.PriceName, null, den.CostType, den.UnitName, 260m, den.Price, priceCode: den.PriceCode);

        Head(1, "F 機械経費");
        if (prices.TryGetValue("K-YUNIC", out var yunic))
            Detail(yunic.PriceName, null, yunic.CostType, yunic.UnitName, 6m, yunic.Price, priceCode: yunic.PriceCode);

        Head(1, "G 直接経費");
        if (prices.TryGetValue("E-UNPAN", out var unpan))
            Detail(unpan.PriceName, null, unpan.CostType, unpan.UnitName, 1m, unpan.Price, priceCode: unpan.PriceCode);
        if (prices.TryGetValue("E-HAIZAI", out var haizai))
            Detail(haizai.PriceName, null, haizai.CostType, haizai.UnitName, 8m, haizai.Price, priceCode: haizai.PriceCode);

        var id = _estimate.Save(actor, estimate);
        _estimate.Fix(actor, id);
        return 1;
    }

    /*================================================================
     * 4. 発注書と請書
     *==============================================================*/

    /// <summary>
    /// 発注済みの発注に対して、発注書の発行と請書の受領を作る。
    /// 1 件は受領済み、1 件は期限切れの未受領にして、督促の様子が見えるようにする。
    /// </summary>
    private int CreateAcceptances()
    {
        var actor = U("keiri");
        var orders = _acceptance.ListOrdersWithoutAcceptance().Take(3).ToList();
        var count = 0;

        for (var i = 0; i < orders.Count; i++)
        {
            var o = orders[i];

            // 発注日より前に発注書は出せない。発注データの日付は実行日に合わせて動くので、
            // 送付日も発注日の翌日以降に寄せる。
            var sent = NotBefore(DateTime.Today.AddDays(-20 + i * 5), o.OrderDate.AddDays(1));
            if (sent > DateTime.Today) sent = DateTime.Today;

            // 3 件目は督促が要る状態にしたいので、返送期限を短くする。
            var due = sent.AddDays(i == 2 ? 3 : 14);

            var acceptanceId = _acceptance.Issue(actor, o.OrderId,
                i == 0 ? Codes.SendEmail : Codes.SendPrint, sent, due);
            count++;

            if (i == 0)
            {
                // 期限内に受領。金額も一致
                _acceptance.Receive(actor, acceptanceId, NotAfterToday(sent.AddDays(5)), Codes.RecvSeal, o.Amount,
                    null, "押印済み PDF をメールで受領。");
            }
            else if (i == 1)
            {
                // 受領したが金額が違う (確認が要る例)
                _acceptance.Receive(actor, acceptanceId, NotAfterToday(sent.AddDays(9)), Codes.RecvPaper,
                    o.Amount + 22_000m, null, "請書の金額が発注額と違うため確認中。");
            }
            else
            {
                // 期限を過ぎても返ってこない → 督促
                _acceptance.Remind(actor, acceptanceId);
            }
        }

        return count;
    }

    /*================================================================
     * 5. 生産計画・所要量計算・外注加工
     *==============================================================*/

    /// <summary>
    /// 生産計画を作って確定し、所要量計算と設備負荷まで通す。
    /// 委託の作業区を使う外注加工も 1 件作る。
    /// </summary>
    private int CreateProductionPlan()
    {
        var actor = U("kobayashi");
        var count = 0;

        // 構成品を持つ品目 (製造対象) を選ぶ
        var makeProducts = _db.Query(@"
SELECT TOP 3 p.ProductCode, p.ProductName
FROM dbo.m_product p
WHERE p.IsActive = 1
  AND EXISTS (SELECT 1 FROM dbo.m_product_component c WHERE c.ParentProductCode = p.ProductCode)
ORDER BY p.ProductCode;",
            r => (Code: Database.GetString(r, "ProductCode"), Name: Database.GetString(r, "ProductName")));

        if (makeProducts.Count == 0) return 0;

        var plan = new ProductionPlan
        {
            Title = $"{DateTime.Today:yyyy年M月} 生産計画",
            DeptCode = "D300",
            PlanFrom = DateTime.Today,
            PlanTo = DateTime.Today.AddDays(45),
            Bucket = Codes.BucketWeek,
            Remarks = "所要量計算と設備負荷のサンプル。",
        };

        var no = 0;
        foreach (var p in makeProducts)
        {
            no++;
            plan.Lines.Add(new ProductionPlanLine
            {
                LineNo = no,
                ProductCode = p.Code,
                DueDate = DateTime.Today.AddDays(14 + no * 7),
                PlanQty = 20m * no,
                DemandType = no == 1 ? Codes.DemandOrder : Codes.DemandForecast,
                Remarks = no == 1 ? "受注済み" : "見込み生産",
            });
        }

        var planId = _production.SavePlan(actor, plan);
        _production.FixPlan(actor, planId);
        count++;

        // 所要量計算と設備負荷
        _production.RunMrp(actor, planId);
        _production.CalculateLoad(actor, planId);
        count++;

        /*--- 外注加工 (委託先へめっきを出す) ---*/
        var workcenter = _production.ListWorkcenters()
            .FirstOrDefault(w => w.IsSubcontract && w.PartnerCode is not null);

        if (workcenter is not null)
        {
            // 支給する材料は、構成品のうち最初のもの
            var material = _db.QueryFirst(@"
SELECT TOP 1 c.ChildProductCode
FROM dbo.m_product_component c
WHERE c.ParentProductCode = @Parent
ORDER BY c.[LineNo];",
                r => Database.GetString(r, "ChildProductCode"),
                ("@Parent", makeProducts[0].Code));

            var subcontract = new SubcontractOrder
            {
                PartnerCode = workcenter.PartnerCode!,
                WorkcenterCode = workcenter.WorkcenterCode,
                DeptCode = "D300",
                ProductCode = makeProducts[0].Code,
                OrderQty = 20m,
                OrderDate = DateTime.Today.AddDays(-5),
                DueDate = DateTime.Today.AddDays(10),
                SupplyType = Codes.SupplyFree,
                ProcessingFee = 176_000m,
                Remarks = "表面処理を委託。材料は無償支給。",
            };

            if (material is not null)
            {
                subcontract.Lines.Add(new SubcontractLine
                {
                    LineNo = 1,
                    ProductCode = material,
                    SupplyQty = 20m,
                    Remarks = "無償支給",
                });
            }

            var subId = _production.SaveSubcontract(actor, subcontract);
            _production.PlaceSubcontract(actor, subId);
            count++;
        }

        return count;
    }

    /*================================================================
     * 日付の調整
     *
     * デモデータの日付は固定で書いてあるが、インストーラーがいつ実行されるかは
     * 分からない。前後関係が逆転した日付が画面に出ないよう、ここで寄せる。
     *==============================================================*/

    /// <summary>日付を下限より前にしない。</summary>
    private static DateTime NotBefore(DateTime date, DateTime lowerBound) =>
        date.Date < lowerBound.Date ? lowerBound.Date : date.Date;

    /// <summary>今日より後の日付にしない。</summary>
    private static DateTime NotAfterToday(DateTime date) =>
        date.Date > DateTime.Today ? DateTime.Today : date.Date;
}
