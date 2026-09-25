using System.Text;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.DbSetup;

/// <summary>
/// デモデータの生成。実際の業務サービスを呼び出して作るため、
/// ワークフロー・仕訳・締めの整合性がそのまま検証される。
/// </summary>
internal sealed class DemoDataGenerator
{
    private readonly Database _db;
    private readonly MasterService _master;
    private readonly ExpenseService _expense;
    private readonly ExpenseJournalService _expJournal;
    private readonly JournalService _journal;
    private readonly PaymentService _payment;
    private readonly ClosingService _closing;
    private readonly GeneralRequestService _general;
    private readonly FeatureService _features;
    private readonly QuotationService _quotation;
    private readonly PurchaseOrderService _order;
    private readonly InvoiceService _invoice;
    private readonly ReceiptService _receipt;
    private readonly EdiService _edi;
    private readonly ProductService _product;
    private readonly SalesQuotationService _salesQuote;
    private readonly ProjectService _project;
    private readonly ProjectBudgetService _budget;
    private readonly ProjectLaborService _labor;
    private readonly AllocationService _allocation;
    private readonly InventoryService _inventory;
    private readonly ManufacturingService _manufacturing;
    private readonly BulletinService _bulletin;
    private readonly TaskService _tasks;
    private readonly EmployeeService _employees;
    private readonly PayrollService _payroll;
    private readonly AssignmentService _assignments;
    private readonly BiExportService _biExport;
    private readonly NoteService _note;

    private readonly Dictionary<string, User> _users;

    public DemoDataGenerator(Database db)
    {
        _db = db;
        var audit = new AuditService(db);
        _master = new MasterService(db, audit);
        _expense = new ExpenseService(db, audit, _master);
        _expJournal = new ExpenseJournalService(db, audit, _expense);
        _journal = new JournalService(db, audit);
        _payment = new PaymentService(db, audit);
        _closing = new ClosingService(db, audit, _master, new ReportService(db, _master));
        _general = new GeneralRequestService(db, audit);
        _features = new FeatureService(db, audit);
        _quotation = new QuotationService(db, audit, _master);
        _order = new PurchaseOrderService(db, audit, _master, _quotation);
        _invoice = new InvoiceService(db, audit, _master);
        _receipt = new ReceiptService(db, audit, _master, _invoice);
        _edi = new EdiService(db, audit, _master,
            new PurchaseOrderService(db, audit, _master, _quotation),
            new MailNotifier(AppSettings.Load()));

        _product = new ProductService(db, audit, _master);
        _salesQuote = new SalesQuotationService(db, audit, _master, _product);
        _project = new ProjectService(db, audit, _master);
        _budget = new ProjectBudgetService(db, audit, _master);
        _labor = new ProjectLaborService(db, audit, _master);
        _allocation = new AllocationService(db, audit, _master);
        _inventory = new InventoryService(db, audit);
        _manufacturing = new ManufacturingService(db, audit, _master, _product);
        _bulletin = new BulletinService(db, audit);
        _tasks = new TaskService(db, audit);
        _employees = new EmployeeService(db, audit);
        _payroll = new PayrollService(db, audit, _employees);
        _assignments = new AssignmentService(db, audit);
        _biExport = new BiExportService(db, audit, _master);
        _note = new NoteService(db, audit, _master);

        _users = _master.ListUsers().ToDictionary(u => u.LoginId, StringComparer.OrdinalIgnoreCase);
    }

    private User U(string loginId) => _users.TryGetValue(loginId, out var u)
        ? u
        : throw new InvalidOperationException($"デモ用の利用者 '{loginId}' が見つかりません。02_master_seed.sql を先に実行してください。");

    public void Run()
    {
        var existing = Convert.ToInt32(_db.Scalar("SELECT COUNT(*) FROM dbo.t_journal;"));
        if (existing > 0)
        {
            Console.WriteLine("  既に伝票データが存在するため、デモデータの投入をスキップしました。");
            return;
        }

        Console.WriteLine("  通常仕訳を作成しています ...");
        var journalCount = CreateBaseJournals();
        Console.WriteLine($"    {journalCount} 件");

        Console.WriteLine("  経費申請を作成しています ...");
        var expenseCount = CreateExpenseRequests();
        Console.WriteLine($"    {expenseCount} 件");

        Console.WriteLine("  稟議などの申請を作成しています ...");
        var generalCount = CreateGeneralRequests();
        Console.WriteLine($"    {generalCount} 件");

        Console.WriteLine("  見積・発注を作成しています ...");
        var procurementCount = CreateProcurement();
        Console.WriteLine($"    {procurementCount} 件");

        Console.WriteLine("  販売見積 (物販) を作成しています ...");
        var salesCount = CreateSalesQuotations();
        Console.WriteLine($"    {salesCount} 件");

        Console.WriteLine("  請求・入金を作成しています ...");
        var billingCount = CreateBilling();
        Console.WriteLine($"    {billingCount} 件");

        Console.WriteLine("  手形・でんさいを作成しています ...");
        var noteCount = CreateNotes();
        Console.WriteLine($"    {noteCount} 件");

        Console.WriteLine("  工事を作成しています ...");
        var projectCount = CreateProjects();
        Console.WriteLine($"    {projectCount} 件");

        Console.WriteLine("  製造ロットを作成しています ...");
        var lotCount = CreateLots();
        Console.WriteLine($"    {lotCount} 件");

        Console.WriteLine("  EDI 連携のサンプルを登録しています ...");
        var ediCount = CreateEdiSamples();
        Console.WriteLine($"    {ediCount} 件");

        Console.WriteLine("  掲示板の記事を作成しています ...");
        var bulletinCount = CreateBulletins();
        Console.WriteLine($"    {bulletinCount} 件");

        Console.WriteLine("  作業依頼を作成しています ...");
        var taskCount = CreateTasks();
        Console.WriteLine($"    {taskCount} 件");

        Console.WriteLine("  人員手配を作成しています ...");
        var assignmentCount = CreateAssignments();
        Console.WriteLine($"    {assignmentCount} 件");

        Console.WriteLine("  給与計算を作成しています ...");
        var payrollCount = CreatePayrolls();
        Console.WriteLine($"    {payrollCount} 件");

        // グループ会社・工事の経審と積算・生産管理のデモ。
        // 仕訳を足すため、分析用データのコピーと月次締めより前に実行する。
        new GroupDemoData(_db).Run();

        Console.WriteLine("  分析用データをコピーしています ...");
        CreateBiSnapshot();

        Console.WriteLine("  機能表示設定のサンプルを登録しています ...");
        var featureCount = CreateFeatureOverrides();
        Console.WriteLine($"    {featureCount} 件");

        Console.WriteLine("  月次締めを実行しています ...");
        var closed = CloseEarlyPeriods();
        Console.WriteLine($"    {closed} 期間");
    }

    /// <summary>
    /// 手形・でんさいのデモだけを作る。
    ///
    /// 機能を足すたびにデータベースを作り直すわけにはいかないため、
    /// 既に動いているデータベースへ後から入れられるようにしてある。
    /// 呼ぶ側 (--demo-notes) が「まだ 1 件も無いこと」を確かめてから呼ぶ。
    /// </summary>
    public int RunNotesOnly() => CreateNotes();

    /*================================================================
     * 手形・でんさい・ファクタリング
     *
     * 受取と支払、紙の手形と電子記録債権、保有中と割引後 —
     * 画面を開いたときに一覧が一通り埋まるように、状態を散らして作る。
     *
     * 日付は 8〜9 月に置く。第 1〜3 期間 (4〜6 月) は最後に締めるため、
     * そこへ仕訳を起こすと投入が止まる。
     *==============================================================*/

    private int CreateNotes()
    {
        var count = 0;
        var keiri = U("keiri");

        /*--- 1. 受取手形 : 未回収の請求を手形で回収する ---------------*/
        /* 期日は取引先の手形サイト (120 日) に合わせる */
        var openInvoices = _note.OpenInvoices();
        var target = openInvoices.FirstOrDefault(i => i.Outstanding > 0m);

        if (target is not null)
        {
            var issued = NotBefore(new DateTime(2026, 9, 10), DateTime.Today.AddMonths(-1));
            var received = new Note
            {
                NoteKind = Codes.NoteReceivable,
                InstrumentType = Codes.InstBill,
                PartnerCode = target.PartnerCode,
                DraftNo = "AB123456",
                IssueDate = issued,
                DueDate = issued.AddDays(120),
                Amount = target.Outstanding,
                DrawerName = target.PartnerName,
                PayerBankName = "みずほ銀行",
                PayerBranchName = "新宿支店",
                Remarks = "8月分の請求を約束手形で回収。",
            };

            _note.Receive(keiri, received, new[]
            {
                new NoteApplication { TargetId = target.TargetId, AppliedAmount = target.Outstanding },
            });
            count++;
        }

        /*--- 2. 受取のでんさい (電子記録債権) -------------------------*/
        var densaiIssued = NotBefore(new DateTime(2026, 9, 5), DateTime.Today.AddMonths(-1));
        _note.Receive(keiri, new Note
        {
            NoteKind = Codes.NoteReceivable,
            InstrumentType = Codes.InstDensai,
            PartnerCode = "P0010",
            DraftNo = "00012026090500001",
            IssueDate = densaiIssued,
            DueDate = densaiIssued.AddDays(90),
            Amount = 550_000m,
            Remarks = "でんさいネット経由。紙の手形からの切り替え分。",
        }, Array.Empty<NoteApplication>());
        count++;

        /*--- 3. 受け取った手形を銀行で割り引く ------------------------*/
        /* 割引料は 年 2.4% の日割り。1 円未満は切り捨てる */
        var discountIssued = NotBefore(new DateTime(2026, 8, 20), DateTime.Today.AddMonths(-2));
        var discountDue = discountIssued.AddDays(120);
        var discounted = _note.Receive(keiri, new Note
        {
            NoteKind = Codes.NoteReceivable,
            InstrumentType = Codes.InstBill,
            PartnerCode = "P0020",
            DraftNo = "CD654321",
            IssueDate = discountIssued,
            DueDate = discountDue,
            Amount = 1_000_000m,
            DrawerName = "東西電機株式会社",
            PayerBankName = "三菱UFJ銀行",
            PayerBranchName = "本店営業部",
            Remarks = "工事代金の一部を手形で受領。",
        }, Array.Empty<NoteApplication>());
        count++;

        var discountDate = NotBefore(new DateTime(2026, 9, 1), discountIssued);
        var days = (discountDue.Date - discountDate.Date).Days;
        var fee = Math.Floor(1_000_000m * 0.024m * days / 365m);

        _note.Discount(keiri, discounted, discountDate,
                       bankAccountCode: null, feeAmount: fee,
                       remarks: $"年 2.4% ・ 残り {days} 日ぶんの割引料。");
        count++;

        /*--- 4. 支払手形の振出 : 未払の債務を手形で支払う --------------*/
        var openPayables = _note.OpenPayables();
        var payable = openPayables.FirstOrDefault(p => p.Outstanding > 0m);

        if (payable is not null)
        {
            var payIssued = NotBefore(new DateTime(2026, 9, 12), DateTime.Today.AddMonths(-1));
            _note.Issue(keiri, new Note
            {
                NoteKind = Codes.NotePayable,
                InstrumentType = Codes.InstBill,
                PartnerCode = payable.PartnerCode,
                DraftNo = "EF001122",
                IssueDate = payIssued,
                DueDate = payIssued.AddDays(120),
                Amount = payable.Outstanding,
                Remarks = "仕入代金を約束手形で支払。",
            }, new[]
            {
                new NoteApplication { TargetId = payable.TargetId, AppliedAmount = payable.Outstanding },
            });
            count++;
        }

        /*--- 5. でんさい債務の振出 ------------------------------------*/
        var densaiPayIssued = NotBefore(new DateTime(2026, 9, 14), DateTime.Today.AddMonths(-1));
        _note.Issue(keiri, new Note
        {
            NoteKind = Codes.NotePayable,
            InstrumentType = Codes.InstDensai,
            PartnerCode = "P0030",
            DraftNo = "00022026091400007",
            IssueDate = densaiPayIssued,
            DueDate = densaiPayIssued.AddDays(60),
            Amount = 330_000m,
            Remarks = "でんさいで支払。相手先の希望による。",
        }, Array.Empty<NoteApplication>());
        count++;

        return count;
    }

    /*================================================================
     * 汎用申請 (稟議・購買・出張・押印・休暇)
     *==============================================================*/

    /// <summary>見積・発注のデモで使う申請 ID。</summary>
    private int _ringiRequestId;
    private int _purchaseRequestId;

    private int CreateGeneralRequests()
    {
        var count = 0;

        /*--- 1. 稟議申請 (役員承認待ち) ---*/
        _ringiRequestId = NewGeneral("RINGI", U("yamada"), new DateTime(2026, 9, 1),
            "顧客管理システムの刷新", 480_000m,
            "営業部で使用している顧客管理の仕組みを刷新し、案件の進捗と見積履歴を一元管理したい。",
            new Dictionary<string, string>
            {
                ["目的・背景"] = "現在は表計算ファイルで管理しており、担当者ごとに様式が異なるため、案件の抜け漏れが発生している。導入しない場合、失注リスクが続く。",
                ["実施予定日"] = "2026/11/01",
                ["発注先・相手先"] = "株式会社ミライ商事 (他2社から相見積取得済み)",
                ["支払条件"] = "一括払い",
                ["代替案の検討"] = "既存の表計算を改良する案も検討したが、同時編集と履歴管理の要件を満たせないため見送った。",
            },
            approvals: new[] { "suzuki" });   // 部門長承認済み → 役員承認待ち
        count++;

        /*--- 2. 購買申請 (承認済) ---*/
        _purchaseRequestId = NewGeneral("PURCHASE", U("tanaka"), new DateTime(2026, 8, 24),
            "現場用測定機器の購入", 88_000m,
            "老朽化した風量計の更新。",
            new Dictionary<string, string>
            {
                ["品名・仕様"] = "デジタル風量計 (熱線式) TSI-9545 相当品",
                ["数量"] = "2",
                ["仕入先"] = "東西電機株式会社",
                ["希望納期"] = "2026/09/15",
                ["用途"] = "空調設備の試運転調整および定期点検時の風量測定に使用する。",
            },
            approvals: new[] { "ito" });      // 10万円未満のため部門長承認のみで完了
        count++;

        /*--- 3. 出張申請 (役員承認待ち) ---*/
        NewGeneral("TRIP", U("tanaka"), new DateTime(2026, 9, 2),
            "大阪支店 定期点検立会", 128_000m,
            "大阪支店の空調設備 定期点検への立会と、現地担当者への引継ぎ。",
            new Dictionary<string, string>
            {
                ["出張先"] = "大阪支店 (大阪市北区)",
                ["出発日"] = "2026/09/16",
                ["帰着日"] = "2026/09/18",
                ["目的"] = "定期点検の立会、現地保守担当者への作業手順の引継ぎ、及び次年度更新計画の打合せ。",
                ["同行者"] = "技術部 小林 花子",
            },
            approvals: new[] { "ito" });
        count++;

        /*--- 4. 契約書押印申請 (差戻し) ---*/
        NewGeneral("CONTRACT", U("yamada"), new DateTime(2026, 8, 28),
            "保守業務委託契約の締結", 3_600_000m,
            "南北空調サービスへの保守業務委託契約 (年間)。",
            new Dictionary<string, string>
            {
                ["契約相手先"] = "南北空調サービス株式会社",
                ["契約種類"] = "業務委託契約",
                ["契約期間"] = "2026/10/01 〜 2027/09/30",
                ["押印希望日"] = "2026/09/20",
                ["法務確認"] = "確認中",
            },
            approvals: Array.Empty<string>(),
            returnBy: "suzuki",
            returnComment: "法務確認が「確認中」のままです。確認完了後に再申請してください。");
        count++;

        /*--- 5. 休暇届 (承認済) ---*/
        NewGeneral("LEAVE", U("kobayashi"), new DateTime(2026, 9, 3),
            "年次有給休暇の取得 (9/24-9/25)", 0m,
            "私用のため。",
            new Dictionary<string, string>
            {
                ["休暇区分"] = "年次有給休暇",
                ["開始日"] = "2026/09/24",
                ["終了日"] = "2026/09/25",
                ["日数"] = "2",
                ["連絡先"] = "携帯電話 (社内名簿のとおり)",
            },
            approvals: new[] { "ito" });      // 技術部は工事部長が兼務
        count++;

        return count;
    }

    private int NewGeneral(string typeCode, User applicant, DateTime requestDate, string title,
        decimal amount, string body, Dictionary<string, string> values,
        string[] approvals, string? returnBy = null, string? returnComment = null)
    {
        var type = _general.GetType(typeCode)
            ?? throw new InvalidOperationException($"申請種別 '{typeCode}' が見つかりません。");

        var req = new GeneralRequest
        {
            RequestTypeCode = type.RequestTypeCode,
            ApplicantUserId = applicant.UserId,
            DeptCode = applicant.DeptCode,
            RequestDate = requestDate,
            Title = title,
            Amount = amount,
            Body = body,
        };

        foreach (var f in type.Fields)
        {
            if (values.TryGetValue(f.FieldName, out var v)) req.Values[f.FieldNo] = v;
        }

        var id = _general.Save(applicant, req);
        _general.Submit(applicant, id, "申請します。");

        foreach (var login in approvals)
            _general.Approve(U(login), id, "確認しました。");

        if (returnBy is not null)
            _general.Return(U(returnBy), id, returnComment ?? "内容を確認してください。");

        return id;
    }

    /*================================================================
     * 見積・発注
     *
     * 購買申請 : 3社の相見積 → 採用 → 発注 → 検収 (仕訳・債務を自動生成)
     * 稟議申請 : 2社の相見積 → 採用 (申請が承認待ちのため発注はまだ行わない)
     *==============================================================*/

    private int CreateProcurement()
    {
        var count = 0;
        var tanaka = U("tanaka");
        var yamada = U("yamada");
        var keiri = U("keiri");

        /*--- 購買申請の相見積 (3社) ---*/
        var q1 = NewQuotation(tanaka, _purchaseRequestId, "P0020", new DateTime(2026, 8, 25),
            "デジタル風量計 (熱線式) 2台", "TZ-2608-114", validDays: 30, deliveryDays: 14,
            paymentTerms: "月末締め 翌々月25日払い",
            lines: new[]
            {
                ("デジタル風量計 (熱線式)", "TSI-9545 相当品", 2m, "台", 44_000m),
            });
        count++;

        var q2 = NewQuotation(tanaka, _purchaseRequestId, "P0030", new DateTime(2026, 8, 26),
            "デジタル風量計 2台 (校正証明書付)", "NB-2608-77", validDays: 45, deliveryDays: 21,
            paymentTerms: "20日締め 翌月20日払い",
            lines: new[]
            {
                ("デジタル風量計 (熱線式)", "校正証明書付", 2m, "台", 46_200m),
                ("初期設定・操作説明", "現地1回", 1m, "式", 4_400m),
            });
        count++;

        var q3 = NewQuotation(tanaka, _purchaseRequestId, "P0010", new DateTime(2026, 8, 27),
            "風量計 2台 (代替機種)", "MR-8899", validDays: 20, deliveryDays: 10,
            paymentTerms: "月末締め 翌月末払い",
            lines: new[]
            {
                ("デジタル風量計 (ベーン式)", "代替機種", 2m, "台", 46_200m),
            });
        count++;

        // 最安ではないが納期と校正証明書を評価して東西電機を採用する
        _quotation.Adopt(tanaka, q1, "3社中で最安。納期14日も希望に合うため採用。");
        _ = q2;
        _ = q3;

        /*--- 採用見積から発注し、検収まで進める ---*/
        var order = _order.CreateFromQuotation(tanaka, q1, "6250");
        order.OrderDate = new DateTime(2026, 9, 1);
        order.DeliveryDate = new DateTime(2026, 9, 12);
        order.DeliveryPlace = "本社 工事部 資材置場";
        order.Title = "デジタル風量計 2台";
        order.Remarks = "購買申請 PUR-202608-0001 に基づく発注。";
        var orderId = _order.Save(tanaka, order);
        count++;

        _order.PlaceOrder(keiri, orderId);
        _order.Receive(keiri, orderId, NotBefore(new DateTime(2026, 9, 12), DateTime.Today), "2台とも動作確認済み。校正証明書を受領。", postJournal: true);

        /*--- 稟議申請の相見積 (2社) : 承認待ちのため発注はまだ ---*/
        var q4 = NewQuotation(yamada, _ringiRequestId, "P0010", new DateTime(2026, 8, 28),
            "顧客管理システム導入一式", "MR-9001", validDays: 60, deliveryDays: 60,
            paymentTerms: "月末締め 翌月末払い",
            lines: new[]
            {
                ("顧客管理システム ライセンス", "20ユーザー / 年間", 1m, "式", 330_000m),
                ("初期設定・データ移行", "既存表計算からの移行を含む", 1m, "式", 150_000m),
            });
        count++;

        var q5 = NewQuotation(yamada, _ringiRequestId, "P0020", new DateTime(2026, 8, 29),
            "顧客管理システム導入一式 (他社案)", "TZ-2608-201", validDays: 30, deliveryDays: 90,
            paymentTerms: "月末締め 翌々月25日払い",
            lines: new[]
            {
                ("顧客管理システム ライセンス", "20ユーザー / 年間", 1m, "式", 396_000m),
                ("初期設定・データ移行", "移行は別途見積", 1m, "式", 132_000m),
            });
        count++;

        _quotation.Adopt(yamada, q4, "機能・納期・金額のいずれもミライ商事が優位。稟議承認後に発注する。");
        _ = q5;

        return count;
    }

    private int NewQuotation(User actor, int requestId, string partnerCode, DateTime date,
        string title, string partnerQuoteNo, int validDays, int deliveryDays, string paymentTerms,
        (string Item, string Spec, decimal Qty, string Unit, decimal UnitPrice)[] lines)
    {
        var q = new Quotation
        {
            RequestId = requestId,
            PartnerCode = partnerCode,
            PartnerQuoteNo = partnerQuoteNo,
            Title = title,
            QuotationDate = date,
            ValidUntil = date.AddDays(validDays),
            DeliveryDays = deliveryDays,
            PaymentTerms = paymentTerms,
            Status = Codes.QuoReceived,
        };

        foreach (var (item, spec, qty, unit, price) in lines)
        {
            q.Lines.Add(new QuotationLine
            {
                ItemName = item,
                Spec = spec,
                Quantity = qty,
                UnitName = unit,
                UnitPrice = price,
                TaxCode = "T10",
            });
        }

        return _quotation.Save(actor, q);
    }

    /*================================================================
     * 請求・入金
     *
     * 3件の請求書を発行し、
     *   1件目 : 全額入金 (振込手数料の差引あり)
     *   2件目 : 一部入金
     *   3件目 : 未入金 (入金期日前)
     * の3通りの状態を作る。
     *==============================================================*/

    /*================================================================
     * 販売見積 (物販)
     *
     * 商品マスタから見積を組み、粗利が出ることを確かめる。
     *   1. 受注 → 仕入先ごとの発注 (検収まで) と請求書を作成し、実績粗利が出る状態
     *   2. 提出済 (まだ結果が出ていない)
     *   3. 失注 (値引きしても取れなかった想定)
     *==============================================================*/

    private int CreateSalesQuotations()
    {
        var count = 0;
        var yamada = U("yamada");
        var keiri = U("keiri");

        /*--- 1. 受注 : 複数の仕入先から引く見積 ---*/
        var q1 = NewSalesQuote(yamada, "P0040", new DateTime(2026, 8, 20),
            "本館 3F 執務室 エアコン更新一式",
            new (string Product, decimal Qty, decimal? Price)[]
            {
                ("A1020", 4m, null),      // 業務用パッケージ (東西電機)
                ("A2010", 4m, null),      // リモコン         (東西電機)
                ("B1010", 2m, null),      // セット品         (構成品から原価を積み上げ)
                ("A3010", 20m, 4_950m),   // フィルター (値引きして 4,950 円)
            });
        count++;

        _salesQuote.Accept(yamada, q1, "内示あり。9月中旬納品で受注");

        // 仕入先ごとに発注を作り、検収まで進める (実績原価が確定する)
        foreach (var order in _salesQuote.BuildOrders(q1))
        {
            var orderId = _order.Save(keiri, order);
            _order.PlaceOrder(keiri, orderId);
            _order.Receive(keiri, orderId, NotBefore(new DateTime(2026, 9, 10), DateTime.Today), "検収完了", postJournal: true);
        }

        // 請求書を作って発行する (実績売上が確定する)
        var invoice = _salesQuote.BuildInvoice(q1);
        invoice.InvoiceDate = new DateTime(2026, 9, 15);
        invoice.DueDate = new DateTime(2026, 10, 31);
        var invoiceId = _invoice.Save(yamada, invoice);
        _invoice.Issue(keiri, invoiceId, postJournal: true);

        /*--- 2. 提出済 : 結果待ち ---*/
        NewSalesQuote(yamada, "P0050", new DateTime(2026, 9, 3),
            "厨房 スポットエアコン増設",
            new (string Product, decimal Qty, decimal? Price)[]
            {
                ("A1010", 2m, null),
                ("A2020", 2m, null),
                ("A2030", 2m, null),
            },
            submit: true);
        count++;

        /*--- 3. 失注 : 値引きしたが取れなかった ---*/
        var q3 = NewSalesQuote(yamada, "P0060", new DateTime(2026, 8, 5),
            "会議室 エアコン入替 (相見積)",
            new (string Product, decimal Qty, decimal? Price)[]
            {
                ("A1010", 6m, 79_200m),   // 10% 値引き
                ("C1010", 1m, null),      // 加工品
            },
            submit: true);
        count++;

        _salesQuote.Lose(yamada, q3, "他社が 5% 安く、価格で失注");

        return count;
    }

    private int NewSalesQuote(User actor, string partnerCode, DateTime date, string title,
        (string Product, decimal Qty, decimal? Price)[] items, bool submit = false)
    {
        var quote = new SalesQuotation
        {
            PartnerCode = partnerCode,
            DeptCode = actor.DeptCode,
            Title = title,
            QuoteDate = date,
            ExpiryDate = date.AddDays(30),
            DeliveryDate = date.AddDays(21),
            DeliveryPlace = "貴社指定場所",
            PaymentTerms = "月末締め翌月末払い",
            Status = Codes.SqDraft,
        };

        foreach (var (product, qty, price) in items)
        {
            var line = _salesQuote.BuildLine(product, qty, actor.DeptCode);
            if (price is { } p) line.UnitPrice = p;
            quote.Lines.Add(line);
        }

        var id = _salesQuote.Save(actor, quote);
        if (submit) _salesQuote.Submit(actor, id);
        return id;
    }

    /*================================================================
     * 工事 (工事業)
     *
     *   1. 施工中の工事 : 実行予算・工数・出来高査定まで進める (工事完成基準)
     *   2. 工事進行基準の工事 : 出来高に応じて収益を計上する
     *   3. 完成した工事 : 完成工事振替まで済ませる
     *   4. JV の工事 : 構成員と出資比率を持つ
     *==============================================================*/

    private int CreateProjects()
    {
        var count = 0;
        var ito = U("ito");
        var tanaka = U("tanaka");
        var keiri = U("keiri");

        /*--- 1. 施工中 (工事完成基準) ---*/
        var p1 = NewProject(ito, "K2026-001", "サンプルビル 空調設備更新工事", "P0040",
            contract: 24_200_000m, start: new DateTime(2026, 7, 1), end: new DateTime(2026, 12, 20),
            method: Codes.RecogCompleted);
        count++;

        _project.ChangeStatus(ito, p1, Codes.PjOrdered, null);
        _project.ChangeStatus(ito, p1, Codes.PjActive, null);

        NewBudget(ito, p1, new (string Category, string Item, decimal Qty, string Unit, decimal Price)[]
        {
            (Codes.CostMaterial, "空調機器一式",       1m,  "式", 9_900_000m),
            (Codes.CostMaterial, "配管・ダクト材",     1m,  "式", 2_200_000m),
            (Codes.CostSubcon,   "設備工事 (外注)",    1m,  "式", 5_500_000m),
            (Codes.CostLabor,    "自社工事 (延べ)",  320m,  "人時",   3_500m),
            (Codes.CostExpense,  "現場経費",           1m,  "式",   880_000m),
        });

        // 工数 (2026年9月分)
        foreach (var (user, day, hours) in new (User User, int Day, decimal Hours)[]
        {
            (tanaka, 1, 8m), (tanaka, 2, 8m), (tanaka, 3, 7.5m), (tanaka, 4, 8m),
            (ito, 2, 4m), (ito, 4, 6m),
        })
        {
            _labor.Save(user, new ProjectLabor
            {
                ProjectId = p1,
                UserId = user.UserId,
                WorkDate = new DateTime(2026, 9, day),
                Hours = hours,
                HourlyRate = 3_500m,
                WorkType = "現場",
                Description = "空調機の据付",
            });
        }

        // 出来高査定 (8月・9月)
        FixProgress(ito, p1, "202608", 30m, 6_600_000m);
        FixProgress(ito, p1, "202609", 55m, 12_100_000m);

        /*--- 2. 工事進行基準 ---*/
        var p2 = NewProject(ito, "K2026-002", "第2倉庫 換気設備工事 (進行基準)", "P0030",
            contract: 8_800_000m, start: new DateTime(2026, 8, 1), end: new DateTime(2027, 2, 28),
            method: Codes.RecogPercentage);
        count++;

        _project.ChangeStatus(ito, p2, Codes.PjOrdered, null);
        _project.ChangeStatus(ito, p2, Codes.PjActive, null);

        NewBudget(ito, p2, new (string Category, string Item, decimal Qty, string Unit, decimal Price)[]
        {
            (Codes.CostMaterial, "換気設備一式",     1m, "式", 3_300_000m),
            (Codes.CostSubcon,   "ダクト工事 (外注)", 1m, "式", 2_200_000m),
            (Codes.CostLabor,    "自社工事 (延べ)", 120m, "人時", 3_500m),
        });

        FixProgress(ito, p2, "202609", 40m, 3_200_000m);

        /*--- 3. 完成した工事 ---*/
        var p3 = NewProject(ito, "K2026-003", "本社 1F 空調機入替工事", "P0050",
            contract: 3_300_000m, start: new DateTime(2026, 6, 1), end: new DateTime(2026, 7, 31),
            method: Codes.RecogCompleted);
        count++;

        _project.ChangeStatus(ito, p3, Codes.PjOrdered, null);
        _project.ChangeStatus(ito, p3, Codes.PjActive, null);

        NewBudget(ito, p3, new (string Category, string Item, decimal Qty, string Unit, decimal Price)[]
        {
            (Codes.CostMaterial, "空調機器", 2m, "台", 880_000m),
            (Codes.CostSubcon,   "据付工事", 1m, "式", 550_000m),
        });

        /*--- 4. JV の工事 ---*/
        var p4 = new Project
        {
            ProjectCode = "K2026-004",
            ProjectName = "市民会館 空調改修工事 (JV)",
            PartnerCode = "P0060",
            DeptCode = "D200",
            ManagerUserId = ito.UserId,
            ContractAmount = 66_000_000m,
            ContractDate = new DateTime(2026, 9, 1),
            StartDate = new DateTime(2026, 10, 1),
            EndDate = new DateTime(2027, 3, 20),
            RecognitionMethod = Codes.RecogPercentage,
            IsJv = true,
            JvShareRate = 60m,
            IsSponsor = true,
            Status = Codes.PjPlanned,
            SiteAddress = "東京都〇〇区",
        };

        p4.JvMembers.Add(new ProjectJvMember
        {
            MemberName = "サンプル空調設備株式会社", ShareRate = 60m, IsSelf = true, IsSponsor = true,
            Remarks = "幹事会社",
        });
        p4.JvMembers.Add(new ProjectJvMember
        {
            PartnerCode = "P0030", MemberName = "南北空調サービス株式会社", ShareRate = 40m,
        });

        _project.Save(ito, p4, isNew: true);
        _project.ChangeStatus(ito, p4.ProjectId, Codes.PjOrdered, null);
        count++;

        /*--- 工事に紐づく原価を仕訳で計上する (未成工事支出金) ---*/
        PostProjectCost(keiri, p1, new DateTime(2026, 8, 25), 8_250_000m, "空調機器の仕入 (K2026-001)");
        PostProjectCost(keiri, p1, new DateTime(2026, 9, 20), 3_300_000m, "設備工事の外注費 (K2026-001)");
        PostProjectCost(keiri, p2, new DateTime(2026, 9, 15), 2_640_000m, "換気設備の仕入 (K2026-002)");
        PostProjectCost(keiri, p3, new DateTime(2026, 6, 20), 1_760_000m, "空調機器の仕入 (K2026-003)");
        PostProjectCost(keiri, p3, new DateTime(2026, 7, 10),   495_000m, "据付工事の外注費 (K2026-003)");

        /*--- 労務費の振替 (2026年9月分) ---*/
        _labor.TransferLabor(keiri, "202609", new DateTime(2026, 9, 30), postJournal: true);

        /*--- 工事進行基準の収益計上 (K2026-002 / 第6期) ---*/
        var revenue = _budget.CalculateRevenue(p2, 2026, 6, 40m);
        _budget.PostRevenue(keiri, revenue, new DateTime(2026, 9, 30), postJournal: true);

        /*--- 完成工事振替 (K2026-003) ---*/
        _project.CompleteProject(keiri, p3, new DateTime(2026, 7, 31), postJournal: true);

        return count;
    }

    private int NewProject(User actor, string code, string name, string partner,
        decimal contract, DateTime start, DateTime end, string method)
    {
        var project = new Project
        {
            ProjectCode = code,
            ProjectName = name,
            PartnerCode = partner,
            DeptCode = "D200",
            ManagerUserId = actor.UserId,
            ContractAmount = contract,
            ContractDate = start.AddDays(-14),
            StartDate = start,
            EndDate = end,
            RecognitionMethod = method,
            Status = Codes.PjPlanned,
        };

        return _project.Save(actor, project, isNew: true);
    }

    private void NewBudget(User actor, int projectId,
        (string Category, string Item, decimal Qty, string Unit, decimal Price)[] lines)
    {
        var budget = _budget.CreateNextVersion(projectId);
        budget.Lines.Clear();

        foreach (var (category, item, qty, unit, price) in lines)
        {
            budget.Lines.Add(new ProjectBudgetLine
            {
                CostCategory = category,
                ItemName = item,
                Quantity = qty,
                UnitName = unit,
                UnitPrice = price,
            });
        }

        var id = _budget.SaveBudget(actor, budget);
        _budget.FixBudget(actor, id);
    }

    private void FixProgress(User actor, int projectId, string periodYm, decimal rate, decimal amount)
    {
        var progress = _budget.CreateProgress(projectId, periodYm);
        progress.AssessmentDate = new DateTime(
            int.Parse(periodYm[..4]), int.Parse(periodYm[4..]), 1).AddMonths(1).AddDays(-1);
        progress.ProgressRate = rate;
        progress.AssessedAmount = amount;

        var id = _budget.SaveProgress(actor, progress);
        _budget.FixProgress(actor, id);
    }

    /// <summary>工事に原価を計上する (借 未成工事支出金 / 貸 買掛金)。</summary>
    private void PostProjectCost(User actor, int projectId, DateTime date, decimal amount, string description)
    {
        var journal = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlNormal,
            Description = description,
            Status = Codes.JnlDraft,
        };

        journal.Lines.Add(new JournalLine
        {
            LineNo = 1, DrCr = Codes.Debit, AccountCode = "1310", DeptCode = "D200",
            ProjectId = projectId, Amount = amount, Description = description,
        });
        journal.Lines.Add(new JournalLine
        {
            LineNo = 2, DrCr = Codes.Credit, AccountCode = "2110", DeptCode = "D200",
            PartnerCode = "P0020", Amount = amount, Description = description,
        });
        journal.Recalculate();

        var id = _journal.Create(actor, journal);
        _journal.Post(actor, id);
    }

    /*================================================================
     * 製造 (製造業)
     *
     *   1. 完成まで進めたロット : 材料払出 → 工程完了 → 完成入庫
     *   2. 仕掛のロット         : 途中の工程まで
     *   3. 計画中のロット
     *==============================================================*/

    private int CreateLots()
    {
        var count = 0;
        var kobayashi = U("kobayashi");
        var keiri = U("keiri");

        /*--- 材料を在庫に入れる (仕入の代わり) ---*/
        foreach (var (product, qty, cost) in new (string Product, decimal Qty, decimal Cost)[]
        {
            ("A2020", 40m, 7_000m),   // 冷媒配管セット
            ("A2030", 20m, 4_500m),   // 室外機据付架台
            ("A1010", 10m, 56_364m),  // ルームエアコン
        })
        {
            _inventory.Receive(keiri, product, Codes.StockMaterial, qty, cost,
                new DateTime(2026, 8, 20), "MANUAL", null, "期首の材料受入");
        }

        /*--- 1. 完成まで進めるロット ---*/
        var lot1 = _manufacturing.BuildLot("C1010", 5m, "D300", new DateTime(2026, 9, 1));
        lot1.Remarks = "特注ダクト加工品 5 個";
        var lot1Id = _manufacturing.SaveLot(kobayashi, lot1);
        count++;

        _manufacturing.ReleaseLot(kobayashi, lot1Id);
        _manufacturing.IssueMaterials(kobayashi, lot1Id, new DateTime(2026, 9, 2));

        foreach (var p in _manufacturing.ListLotProcesses(lot1Id))
        {
            // 標準時間どおりに終わったことにする (最後の工程だけ少し超過)
            var actual = p.LineNo == 4 ? p.PlanHours + 0.5m : p.PlanHours;
            _manufacturing.CompleteProcess(kobayashi, p.LotProcessId, actual, kobayashi.UserId, null);
        }

        _manufacturing.CompleteLot(keiri, lot1Id, completedQty: 5m, defectQty: 0m,
            new DateTime(2026, 9, 12), postJournal: true);

        /*--- 2. 仕掛のロット (途中まで) ---*/
        var lot2 = _manufacturing.BuildLot("C1010", 8m, "D300", new DateTime(2026, 9, 20));
        var lot2Id = _manufacturing.SaveLot(kobayashi, lot2);
        count++;

        _manufacturing.ReleaseLot(kobayashi, lot2Id);
        _manufacturing.IssueMaterials(kobayashi, lot2Id, new DateTime(2026, 9, 21));

        var processes = _manufacturing.ListLotProcesses(lot2Id);
        foreach (var p in processes.Take(2))
            _manufacturing.CompleteProcess(kobayashi, p.LotProcessId, p.PlanHours, kobayashi.UserId, null);

        /*--- 3. 計画中のロット ---*/
        var lot3 = _manufacturing.BuildLot("C1010", 12m, "D300", new DateTime(2026, 10, 5));
        lot3.Remarks = "10月分の計画";
        _manufacturing.SaveLot(kobayashi, lot3);
        count++;

        return count;
    }

    /*================================================================
     * 掲示板
     *
     *   1. 全社あての重要なお知らせ (固定表示)
     *   2. 部門あて (工事部・技術部)
     *   3. ロールあて (経理)
     *   4. 個人あて
     *   5. 下書き (未公開)
     *==============================================================*/

    private int CreateBulletins()
    {
        var count = 0;
        var admin = U("admin");
        var kbucho = U("kbucho");
        var ito = U("ito");

        /*--- 1. 全社 : 重要・固定 ---*/
        NewBulletin(admin, "年末年始の休業について",
            "本年の営業は 12 月 28 日をもって終了し、翌年 1 月 5 日から通常営業といたします。" + Environment.NewLine +
            "休業期間中の緊急連絡は、各部門の連絡網に従ってください。",
            Codes.BoardNotice, Codes.ImpHigh, pinned: true, ack: false,
            targets: new[] { (Codes.TargetAll, (string?)null) });
        count++;

        /*--- 2. 全社 : 規程 (既読確認あり) ---*/
        NewBulletin(kbucho, "経費精算規程の改定 (2026年10月1日 施行)",
            "交際費の上限および領収書の添付基準を見直しました。" + Environment.NewLine +
            "10 月 1 日以降に発生した経費から新しい基準が適用されます。" + Environment.NewLine +
            "内容を確認し、既読としてください。",
            Codes.BoardRule, Codes.ImpHigh, pinned: false, ack: true,
            targets: new[] { (Codes.TargetAll, (string?)null) });
        count++;

        /*--- 3. 部門あて ---*/
        NewBulletin(ito, "現場写真の提出方法の変更 (工事部・技術部)",
            "現場写真は、工事番号ごとのフォルダへ当日中に格納してください。" + Environment.NewLine +
            "月次の出来高査定でそのまま参照します。",
            Codes.BoardNotice, Codes.ImpNormal, pinned: false, ack: false,
            targets: new[] { (Codes.TargetDept, (string?)"D200"), (Codes.TargetDept, (string?)"D300") });
        count++;

        /*--- 4. ロールあて (経理) ---*/
        NewBulletin(kbucho, "月次決算の締め日について (経理)",
            "翌月 5 営業日目までに月次締めを完了してください。" + Environment.NewLine +
            "未転記の仕訳がある場合は締められません。",
            Codes.BoardSystem, Codes.ImpNormal, pinned: false, ack: false,
            targets: new[] { (Codes.TargetRole, (string?)Codes.RoleAccounting) });
        count++;

        /*--- 5. 下書き (未公開) ---*/
        var draft = new Bulletin
        {
            Title = "社内システム 定期メンテナンスのお知らせ (下書き)",
            Body = "日程が決まり次第、あらためて掲示します。",
            Category = Codes.BoardSystem,
            Importance = Codes.ImpNormal,
            PublishFrom = DateTime.Today,
            Status = Codes.BoardDraft,
        };
        draft.Targets.Add(new BulletinTarget { TargetType = Codes.TargetAll });
        _bulletin.Save(admin, draft);
        count++;

        /*--- 何人かが既読にする ---*/
        var published = _bulletin.Search(admin, new BulletinFilter { MineOnly = false });
        foreach (var b in published.Where(b => b.IsPublished).Take(2))
        {
            foreach (var login in new[] { "yamada", "suzuki", "keiri" })
                _bulletin.MarkRead(U(login), b.BulletinId);
        }

        return count;
    }

    private void NewBulletin(User actor, string title, string body, string category, string importance,
        bool pinned, bool ack, (string Type, string? Key)[] targets)
    {
        var bulletin = new Bulletin
        {
            Title = title,
            Body = body,
            Category = category,
            Importance = importance,
            PublishFrom = DateTime.Today.AddDays(-3),
            PublishTo = null,
            IsPinned = pinned,
            RequiresAck = ack,
            Status = Codes.BoardDraft,
        };

        foreach (var (type, key) in targets)
            bulletin.Targets.Add(new BulletinTarget { TargetType = type, TargetKey = key });

        var id = _bulletin.Save(actor, bulletin);
        _bulletin.Publish(actor, id);
    }

    /*================================================================
     * 作業依頼
     *
     *   1. 対応中 (進捗あり・履歴あり)
     *   2. 期限超過の未着手
     *   3. 完了済み
     *   4. 工事に紐づく作業
     *   5. 未割当
     *==============================================================*/

    private int CreateTasks()
    {
        var count = 0;
        var admin = U("admin");
        var keiri = U("keiri");
        var yamada = U("yamada");
        var suzuki = U("suzuki");
        var kobayashi = U("kobayashi");
        var ito = U("ito");
        var tanaka = U("tanaka");

        /*--- 1. 対応中 : 進捗を更新して履歴を残す ---*/
        var t1 = NewTask(keiri, "請求書テンプレートの様式変更", yamada,
            "得意先から様式変更の依頼あり。次回請求分から適用する。",
            Codes.PrioHigh, due: DateTime.Today.AddDays(5), estimated: 8m);
        count++;

        _tasks.UpdateProgress(yamada, t1, Codes.WorkInProgress, 40, 3m, "現行様式の項目を洗い出した。");
        _tasks.AddComment(yamada, t1, "得意先に確認事項を送付。回答待ち。", 1m);

        /*--- 2. 期限超過の未着手 ---*/
        NewTask(suzuki, "商品マスタの単価見直し (10月改定分)", yamada,
            "仕入先からの価格改定通知にあわせて、商品マスタの仕入単価を更新する。",
            Codes.PrioNormal, due: DateTime.Today.AddDays(-3), estimated: 4m);
        count++;

        /*--- 3. 完了済み ---*/
        var t3 = NewTask(admin, "新入社員のアカウント発行", keiri,
            "利用者マスタへの登録と、機能表示設定の初期化。",
            Codes.PrioNormal, due: DateTime.Today.AddDays(-10), estimated: 2m);
        count++;

        _tasks.UpdateProgress(keiri, t3, Codes.WorkInProgress, 50, 1m, "利用者マスタに登録した。");
        _tasks.UpdateProgress(keiri, t3, Codes.WorkDone, 100, 1m, "機能表示設定まで完了。");

        /*--- 4. 工事に紐づく作業 ---*/
        var project = _project.Search(new ProjectFilter()).FirstOrDefault(p => p.ProjectCode == "K2026-001");
        if (project is not null)
        {
            var t4 = new WorkTask
            {
                Title = "K2026-001 竣工図書の作成",
                Description = "施工写真と検査記録をまとめ、発注者へ提出する。",
                RequesterUserId = ito.UserId,
                AssigneeUserId = tanaka.UserId,
                DeptCode = "D200",
                Priority = Codes.PrioNormal,
                Status = Codes.WorkAssigned,
                StartDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
                EstimatedHours = 12m,
                RelatedType = "PROJECT",
                RelatedId = project.ProjectId,
            };
            _tasks.Save(ito, t4);
            count++;

            _tasks.UpdateProgress(tanaka, t4.TaskId, Codes.WorkInProgress, 20, 2m, "写真の整理に着手。");
        }

        /*--- 5. 未割当 (緊急) ---*/
        var t5 = new WorkTask
        {
            Title = "月次バックアップの失敗調査",
            Description = "9月分の自動バックアップが失敗している。原因を調べて再実行する。",
            RequesterUserId = admin.UserId,
            DeptCode = "D900",
            Priority = Codes.PrioUrgent,
            Status = Codes.WorkNew,
            StartDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(2),
            EstimatedHours = 3m,
        };
        _tasks.Save(admin, t5);
        count++;

        /*--- 6. 製造の作業 ---*/
        NewTask(kobayashi, "加工治具の点検", kobayashi,
            "溶接工程の治具に摩耗が見られるため点検する。",
            Codes.PrioLow, due: DateTime.Today.AddDays(20), estimated: 2m);
        count++;

        return count;
    }

    private int NewTask(User requester, string title, User assignee, string description,
        string priority, DateTime due, decimal estimated)
    {
        var task = new WorkTask
        {
            Title = title,
            Description = description,
            RequesterUserId = requester.UserId,
            AssigneeUserId = assignee.UserId,
            DeptCode = assignee.DeptCode,
            Priority = priority,
            Status = Codes.WorkAssigned,
            // 期限より後にならないよう、開始日は期限と 2 日前の早い方にする
            StartDate = due < DateTime.Today.AddDays(-2) ? due.AddDays(-5) : DateTime.Today.AddDays(-2),
            DueDate = due,
            EstimatedHours = estimated,
        };

        return _tasks.Save(requester, task);
    }

    private int CreateBilling()
    {
        var count = 0;
        var keiri = U("keiri");
        var yamada = U("yamada");

        /*--- 1. 全額入金される請求 ---*/
        var inv1 = NewInvoice(yamada, "P0010", new DateTime(2026, 8, 31),
            "8月分 空調設備保守業務", deptCode: "D100",
            periodFrom: new DateTime(2026, 8, 1), periodTo: new DateTime(2026, 8, 31),
            lines: new[]
            {
                ("空調設備 定期保守 (8月分)", "月次点検 2回", 1m, "式", 385_000m),
                ("フィルター交換", "中性能フィルター", 12m, "枚", 5_500m),
            });
        count++;

        /*--- 2. 一部入金される請求 ---*/
        var inv2 = NewInvoice(yamada, "P0020", new DateTime(2026, 9, 1),
            "空調機更新工事 (第1回中間金)", deptCode: "D100",
            periodFrom: null, periodTo: null,
            lines: new[]
            {
                ("空調機更新工事 中間金", "契約金額の40%", 1m, "式", 1_320_000m),
            });
        count++;

        /*--- 3. 未入金のまま残す請求 ---*/
        NewInvoice(yamada, "P0030", new DateTime(2026, 9, 5),
            "9月分 定期点検業務", deptCode: "D100",
            periodFrom: new DateTime(2026, 9, 1), periodTo: new DateTime(2026, 9, 30),
            lines: new[]
            {
                ("定期点検業務 (9月分)", "月次点検 1回", 1m, "式", 231_000m),
            });
        count++;

        /*--- 入金 1 : 全額入金 (先方が振込手数料 660円 を差し引いて入金) ---*/
        var full = _invoice.Get(inv1)!;
        var receipt1 = new Receipt
        {
            PartnerCode = full.PartnerCode,
            ReceiptDate = full.DueDate,
            DepositAccountCode = _master.GetConfig(Codes.CfgAccBank, "1120"),
            Amount = full.Amount - 660m,
            FeeAmount = 660m,
            Remarks = "振込手数料を差し引いての入金。",
        };
        receipt1.Details.Add(new ReceiptDetail { InvoiceId = inv1, AppliedAmount = full.Amount });

        var receiptId1 = _receipt.Save(keiri, receipt1);
        _receipt.Confirm(keiri, receiptId1, postJournal: true);
        count++;

        /*--- 入金 2 : 一部入金 ---*/
        var partial = _invoice.Get(inv2)!;
        var receipt2 = new Receipt
        {
            PartnerCode = partial.PartnerCode,
            ReceiptDate = partial.DueDate,
            DepositAccountCode = _master.GetConfig(Codes.CfgAccBank, "1120"),
            Amount = 800_000m,
            FeeAmount = 0m,
            Remarks = "先方の資金繰りにより一部入金。残額は翌月入金予定。",
        };
        receipt2.Details.Add(new ReceiptDetail { InvoiceId = inv2, AppliedAmount = 800_000m });

        var receiptId2 = _receipt.Save(keiri, receipt2);
        _receipt.Confirm(keiri, receiptId2, postJournal: true);
        count++;

        return count;
    }

    /// <summary>請求書を作成し、そのまま発行する。</summary>
    private int NewInvoice(User actor, string partnerCode, DateTime invoiceDate, string title,
        string deptCode, DateTime? periodFrom, DateTime? periodTo,
        (string Item, string Spec, decimal Qty, string Unit, decimal UnitPrice)[] lines)
    {
        var accSales = _master.GetConfig(Codes.CfgAccSales, "4120");

        var inv = new Invoice
        {
            PartnerCode = partnerCode,
            DeptCode = deptCode,
            Title = title,
            InvoiceDate = invoiceDate,
            DueDate = _invoice.CalculateDueDate(partnerCode, invoiceDate),
            PeriodFrom = periodFrom,
            PeriodTo = periodTo,
        };

        foreach (var (item, spec, qty, unit, price) in lines)
        {
            inv.Lines.Add(new InvoiceLine
            {
                ItemName = item,
                Spec = spec,
                Quantity = qty,
                UnitName = unit,
                UnitPrice = price,
                AccountCode = accSales,
                DeptCode = deptCode,
                TaxCode = "T10S",
            });
        }

        var id = _invoice.Save(actor, inv);
        _invoice.Issue(U("keiri"), id, postJournal: true);
        return id;
    }

    /*================================================================
     * EDI 連携のサンプル
     *
     * 発注データ (CSV / UTF-8) と 検収データ (固定長 / Shift_JIS) の 2 本を登録し、
     * 取得元フォルダにサンプルファイルを 1 つ置いておく。
     * 実行すると発注が 1 件取り込まれる。
     *==============================================================*/

    private int CreateEdiSamples()
    {
        var admin = U("admin");
        var keiri = U("keiri");

        var root = Path.Combine(AppContext.BaseDirectory, "edi");
        var inbox = Path.Combine(root, "inbox");
        var archive = Path.Combine(root, "archive");
        Directory.CreateDirectory(inbox);
        Directory.CreateDirectory(archive);

        /*--- 1. 発注データ (CSV / UTF-8 / 1時間ごと) ---*/
        var order = new EdiInterface
        {
            InterfaceCode = "EDI-PO-01",
            InterfaceName = "購買システムからの発注データ",
            Description = "社内の購買システムが出力した発注データを取り込み、発注として登録する。",
            Direction = EdiCodes.Inbound,
            DataType = EdiCodes.DataPurchaseOrder,
            FileFormat = EdiCodes.FormatCsv,
            FileEncoding = EdiCodes.EncodingUtf8,
            HasHeaderLine = true,
            SourceType = EdiCodes.SourceLocalFolder,
            SourcePath = inbox,
            FilePattern = "PO_*.csv",
            AfterAction = EdiCodes.AfterMove,
            ArchivePath = archive,
            ScheduleType = EdiCodes.ScheduleInterval,
            IntervalMinutes = 60,
            RunAsUserId = keiri.UserId,
            AutoPlaceOrder = false,
            NotifyEmail = "edi-alert@example.co.jp",
            IsActive = true,
            DisplayOrder = 10,
        };

        AddField(order, "伝票番号", EdiCodes.Target.ExternalNo, 0, EdiCodes.TypeString, required: true);
        AddField(order, "取引先コード", EdiCodes.Target.PartnerCode, 1, EdiCodes.TypeString, required: true);
        AddField(order, "発注日", EdiCodes.Target.OrderDate, 2, EdiCodes.TypeDate, required: true, format: "yyyyMMdd");
        AddField(order, "納期", EdiCodes.Target.DeliveryDate, 3, EdiCodes.TypeDate, format: "yyyyMMdd");
        AddField(order, "件名", EdiCodes.Target.Title, 4, EdiCodes.TypeString);
        AddField(order, "部門コード", EdiCodes.Target.DeptCode, 5, EdiCodes.TypeString);
        AddField(order, "品名", EdiCodes.Target.ItemName, 6, EdiCodes.TypeString, required: true);
        AddField(order, "仕様", EdiCodes.Target.Spec, 7, EdiCodes.TypeString);
        AddField(order, "数量", EdiCodes.Target.Quantity, 8, EdiCodes.TypeNumber, required: true);
        AddField(order, "単位", EdiCodes.Target.UnitName, 9, EdiCodes.TypeString);
        AddField(order, "単価", EdiCodes.Target.UnitPrice, 10, EdiCodes.TypeAmount, required: true);
        AddField(order, "計上科目", EdiCodes.Target.AccountCode, 11, EdiCodes.TypeString, defaultValue: "6250");
        AddField(order, "税区分", EdiCodes.Target.TaxCode, 12, EdiCodes.TypeString, defaultValue: "T10");

        _edi.SaveInterface(admin, order, isNew: true);

        /*--- 2. 検収データ (固定長 / Shift_JIS / 毎日 7:00) ---*/
        var receipt = new EdiInterface
        {
            InterfaceCode = "EDI-RC-01",
            InterfaceName = "取引先からの検収データ",
            Description = "取引先が送信する納品・検収データを取り込み、発注を検収して費用を計上する。",
            Direction = EdiCodes.Inbound,
            DataType = EdiCodes.DataOrderReceipt,
            FileFormat = EdiCodes.FormatFixed,
            FileEncoding = EdiCodes.EncodingShiftJis,
            HasHeaderLine = false,
            SourceType = EdiCodes.SourceLocalFolder,
            SourcePath = inbox,
            FilePattern = "RC_*.txt",
            AfterAction = EdiCodes.AfterMove,
            ArchivePath = archive,
            ScheduleType = EdiCodes.ScheduleDaily,
            DailyTime = new TimeSpan(7, 0, 0),
            RunAsUserId = keiri.UserId,
            AutoPost = true,
            NotifyEmail = "edi-alert@example.co.jp",
            IsActive = true,
            DisplayOrder = 20,
        };

        AddFixedField(receipt, "発注番号", EdiCodes.Target.OrderNo, 1, 20, EdiCodes.TypeString, required: true);
        AddFixedField(receipt, "検収日", EdiCodes.Target.ReceivedDate, 21, 8, EdiCodes.TypeDate, required: true, format: "yyyyMMdd");
        AddFixedField(receipt, "検収メモ", EdiCodes.Target.ReceiptNote, 29, 40, EdiCodes.TypeString);

        _edi.SaveInterface(admin, receipt, isNew: true);

        /*--- サンプルファイル (発注データ) ---*/
        var sample = Path.Combine(inbox, "PO_sample.csv");
        var lines = new[]
        {
            "伝票番号,取引先コード,発注日,納期,件名,部門コード,品名,仕様,数量,単位,単価,計上科目,税区分",
            "EDI-2609-001,P0020,20260910,20260925,現場用工具の補充,D200,トルクレンチ,10-60N・m,2,本,19800,6250,T10",
            "EDI-2609-001,P0020,20260910,20260925,現場用工具の補充,D200,デジタル温湿度計,データロガー付,3,台,13200,6250,T10",
            "EDI-2609-002,P0030,20260911,20260930,消耗品の定期補充,D300,養生シート,1800×2700,20,枚,1650,6250,T10",
        };
        File.WriteAllLines(sample, lines, new UTF8Encoding(false));

        return 2;
    }

    private static void AddField(EdiInterface def, string name, string target, int columnIndex,
        string dataType, bool required = false, string? format = null, string? defaultValue = null)
    {
        def.Fields.Add(new EdiField
        {
            InterfaceCode = def.InterfaceCode,
            FieldNo = def.Fields.Count + 1,
            FieldName = name,
            TargetField = target,
            ColumnIndex = columnIndex,
            DataType = dataType,
            FieldFormat = format,
            IsRequired = required,
            DefaultValue = defaultValue,
            DisplayOrder = def.Fields.Count + 1,
        });
    }

    private static void AddFixedField(EdiInterface def, string name, string target, int startPos, int length,
        string dataType, bool required = false, string? format = null)
    {
        def.Fields.Add(new EdiField
        {
            InterfaceCode = def.InterfaceCode,
            FieldNo = def.Fields.Count + 1,
            FieldName = name,
            TargetField = target,
            StartPos = startPos,
            FieldLength = length,
            DataType = dataType,
            FieldFormat = format,
            IsRequired = required,
            DisplayOrder = def.Fields.Count + 1,
        });
    }

    /*================================================================
     * 機能表示設定のサンプル
     *==============================================================*/

    private int CreateFeatureOverrides()
    {
        var admin = U("admin");

        // 営業部の一般利用者には経費集計を出さない、という運用例
        _features.SaveOverrides(admin, U("yamada").UserId, new[]
        {
            ("rep.expense", (bool?)false),
        });

        // 役員には帳票 (試算表・財務諸表) も見えるようにする例
        _features.SaveOverrides(admin, U("yakuin").UserId, new[]
        {
            ("rep.trial", (bool?)true),
            ("rep.statement", (bool?)true),
        });

        return 3;
    }

    /*================================================================
     * 通常仕訳 (売上・仕入・給与など)
     *==============================================================*/

    private int CreateBaseJournals()
    {
        var keiri = U("keiri");
        var count = 0;

        // 2026年4月〜8月の月次取引
        var months = new[]
        {
            new DateTime(2026, 4, 30),
            new DateTime(2026, 5, 31),
            new DateTime(2026, 6, 30),
            new DateTime(2026, 7, 31),
            new DateTime(2026, 8, 31),
        };

        var salesByMonth = new decimal[] { 28_600_000, 31_900_000, 26_400_000, 35_200_000, 29_700_000 };
        var costByMonth  = new decimal[] { 17_600_000, 19_800_000, 16_500_000, 22_000_000, 18_700_000 };

        for (var i = 0; i < months.Length; i++)
        {
            var d = months[i];
            var sales = salesByMonth[i];
            var salesNet = Math.Floor(sales / 1.1m);
            var salesTax = sales - salesNet;

            count += PostJournal(keiri, new Journal
            {
                JournalDate = d,
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 完成工事高計上",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "1150", DeptCode = "*",    Amount = sales,    PartnerCode = "P0010", Description = "完成工事未収入金" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "4110", DeptCode = "D200", Amount = salesNet, TaxCode = "T10S", TaxAmount = salesTax, Description = "完成工事高" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "2210", DeptCode = "*",    Amount = salesTax, Description = "仮受消費税等" },
                },
            });

            var cost = costByMonth[i];
            var costNet = Math.Floor(cost / 1.1m);
            var costTax = cost - costNet;

            count += PostJournal(keiri, new Journal
            {
                JournalDate = d,
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 完成工事原価計上",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "5110", DeptCode = "D200", Amount = costNet, TaxCode = "T10", TaxAmount = costTax, Description = "外注費・材料費" },
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "1210", DeptCode = "*",    Amount = costTax, Description = "仮払消費税等" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "2110", DeptCode = "*",    Amount = cost,    PartnerCode = "P0030", Description = "買掛金" },
                },
            });

            count += PostJournal(keiri, new Journal
            {
                JournalDate = new DateTime(d.Year, d.Month, 25),
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 給与支給",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "6120", DeptCode = "D000", Amount = 6_200_000, Description = "給料手当" },
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "6130", DeptCode = "D000", Amount =   930_000, Description = "法定福利費 (会社負担)" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "2140", DeptCode = "*",    Amount = 1_680_000, Description = "源泉所得税・社会保険料 預り" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = "*",    Amount = 5_450_000, Description = "普通預金より支給" },
                },
            });

            count += PostJournal(keiri, new Journal
            {
                JournalDate = new DateTime(d.Year, d.Month, 1),
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 本社家賃",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "6310", DeptCode = "D000", Amount = 800_000, TaxCode = "T10", TaxAmount = 80_000, Description = "地代家賃" },
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "1210", DeptCode = "*",    Amount =  80_000, Description = "仮払消費税等" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = "*",    Amount = 880_000, Description = "普通預金より支払" },
                },
            });
        }

        // 入金 (完成工事未収入金の回収)
        foreach (var d in new[] { new DateTime(2026, 5, 29), new DateTime(2026, 6, 30), new DateTime(2026, 7, 31), new DateTime(2026, 8, 31) })
        {
            count += PostJournal(keiri, new Journal
            {
                JournalDate = d,
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 工事代金入金",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "1120", DeptCode = "*", Amount = 26_400_000, Description = "普通預金入金" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1150", DeptCode = "*", Amount = 26_400_000, PartnerCode = "P0010", Description = "完成工事未収入金回収" },
                },
            });
        }

        // 買掛金の支払
        foreach (var d in new[] { new DateTime(2026, 5, 29), new DateTime(2026, 6, 30), new DateTime(2026, 7, 31), new DateTime(2026, 8, 31) })
        {
            count += PostJournal(keiri, new Journal
            {
                JournalDate = d,
                JournalType = Codes.JnlNormal,
                Description = $"{d:yyyy年M月} 外注費支払",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit,  AccountCode = "2110", DeptCode = "*", Amount = 17_600_000, PartnerCode = "P0030", Description = "買掛金支払" },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = "*", Amount = 17_600_000, Description = "普通預金より支払" },
                },
            });
        }

        // 仮払金の支給 (仮払精算のデモ用)
        count += PostJournal(keiri, new Journal
        {
            JournalDate = new DateTime(2026, 8, 3),
            JournalType = Codes.JnlNormal,
            Description = "出張仮払金 支給 (山田 一郎)",
            Lines =
            {
                new JournalLine { DrCr = Codes.Debit,  AccountCode = "1160", DeptCode = "D100", Amount = 120_000, Description = "仮払金" },
                new JournalLine { DrCr = Codes.Credit, AccountCode = "1110", DeptCode = "*",    Amount = 120_000, Description = "現金支給" },
            },
        });

        return count;
    }

    private int PostJournal(User actor, Journal j)
    {
        var id = _journal.Create(actor, j);
        _journal.Post(actor, id);
        return 1;
    }

    /*================================================================
     * 経費申請
     *==============================================================*/

    private int CreateExpenseRequests()
    {
        var count = 0;

        /*--- 1. 支払まで完了する立替精算 (営業部 山田) -------------*/
        var r1 = NewRequest(U("yamada"), new DateTime(2026, 8, 20), "8月 営業活動交通費", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 8, 5),  "E010", "D100", "顧客訪問 東京→横浜 往復", 1_580, true, true, "P0010"),
            Line(new DateTime(2026, 8, 7),  "E010", "D100", "現場立会 品川→川崎 往復", 940,  true, true, null),
            Line(new DateTime(2026, 8, 12), "E020", "D100", "機材搬送のためタクシー利用", 4_200, true, true, null),
            Line(new DateTime(2026, 8, 19), "E130", "D100", "定例会議 飲料代 (社内5名)", 2_600, true, true, null, "営業部 5名"),
        });
        r1.Lines[3].Attendees = "営業部 山田・鈴木ほか計5名";
        var id1 = _expense.Save(U("yamada"), r1);
        _expense.Submit(U("yamada"), id1, "8月分をまとめて申請します。");
        _expense.Approve(U("suzuki"), id1, "確認しました。");
        _expense.Approve(U("keiri"), id1, "領収書と照合済み。");
        var j1 = _expJournal.Journalize(U("keiri"), id1, new DateTime(2026, 8, 31));
        _journal.Post(U("keiri"), j1);
        count++;

        /*--- 2. 承認待ち (工事部 田中 / 部門長 伊藤 待ち) ----------*/
        var r2 = NewRequest(U("tanaka"), new DateTime(2026, 9, 1), "大阪出張 (9/1-9/2)", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 9, 1), "E050", "D200", "新幹線 東京→新大阪", 14_720, true, true, null),
            Line(new DateTime(2026, 9, 1), "E030", "D200", "宿泊費 (大阪)", 12_800, true, true, "P0040"),
            Line(new DateTime(2026, 9, 2), "E050", "D200", "新幹線 新大阪→東京", 14_720, true, true, null),
            Line(new DateTime(2026, 9, 2), "E040", "D200", "出張日当 2日分", 4_000, false, false, null),
        });
        var id2 = _expense.Save(U("tanaka"), r2);
        _expense.Submit(U("tanaka"), id2, "大阪支店打合せの出張精算です。");
        count++;

        /*--- 3. 役員承認まで進む高額申請 (技術部 小林) -------------*/
        var r3 = NewRequest(U("kobayashi"), new DateTime(2026, 9, 2), "技術研修 受講料および教材費", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 8, 25), "E410", "D300", "空調制御システム技術研修 受講料", 88_000, true, true, "P0080"),
            Line(new DateTime(2026, 8, 25), "E230", "D300", "研修用テキスト", 6_600, true, true, null),
            Line(new DateTime(2026, 8, 26), "E010", "D300", "研修会場往復交通費", 1_360, true, true, null),
        });
        var id3 = _expense.Save(U("kobayashi"), r3);
        _expense.Submit(U("kobayashi"), id3, "年度計画の技術研修です。");
        _expense.Approve(U("ito"), id3, "受講を承認済みです。");
        _expense.Approve(U("keiri"), id3, "研修費として処理します。");
        count++;   // 役員承認待ちで残す

        /*--- 4. 差戻し (営業部 山田) -------------------------------*/
        var r4 = NewRequest(U("yamada"), new DateTime(2026, 8, 28), "接待飲食費 (A社様)", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 8, 27), "E110", "D100", "A社様 打合せ後会食", 38_500, true, true, "P0050", "先方3名 当社2名"),
        });
        r4.Lines[0].Attendees = "株式会社ミライ商事 3名 / 当社 山田・鈴木 計5名";
        var id4 = _expense.Save(U("yamada"), r4);
        _expense.Submit(U("yamada"), id4, "接待の精算です。");
        _expense.Return(U("suzuki"), id4, "参加者の役職名も記載してください。領収書の但書も確認をお願いします。");
        count++;

        /*--- 5. 下書き (工事部 田中) -------------------------------*/
        var r5 = NewRequest(U("tanaka"), DateTime.Today, "9月 現場移動費 (作成中)", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 9, 3), "E620", "D200", "社用車ガソリン代", 6_800, true, true, null),
            Line(new DateTime(2026, 9, 4), "E610", "D200", "現場周辺コインパーキング", 1_200, true, false, null),
        });
        _expense.Save(U("tanaka"), r5);
        count++;

        /*--- 6. 仮払精算 (営業部 山田 / 仕訳起票済) ----------------*/
        var r6 = NewRequest(U("yamada"), new DateTime(2026, 8, 31), "九州出張 仮払精算", Codes.PayAdvance, new[]
        {
            Line(new DateTime(2026, 8, 18), "E050", "D100", "航空券 羽田→福岡 往復", 62_400, true, true, null),
            Line(new DateTime(2026, 8, 18), "E030", "D100", "宿泊費 (8/18)", 12_300, true, true, "P0040"),
            Line(new DateTime(2026, 8, 19), "E030", "D100", "宿泊費 (8/19)", 12_300, true, true, "P0040"),
            Line(new DateTime(2026, 8, 19), "E010", "D100", "福岡市内 移動", 2_180, true, true, null),
            Line(new DateTime(2026, 8, 20), "E040", "D100", "出張日当 (8/18-8/19)", 4_000, false, false, null),
            Line(new DateTime(2026, 8, 20), "E040", "D100", "出張日当 (8/20)", 2_000, false, false, null),
        });
        r6.AdvanceAmount = 120_000m;
        var id6 = _expense.Save(U("yamada"), r6);
        _expense.Submit(U("yamada"), id6, "8/3に仮払いを受けた分の精算です。");
        _expense.Approve(U("suzuki"), id6, "出張報告書と一致しています。");
        _expense.Approve(U("keiri"), id6, "仮払残は返金してください。");
        _expense.Approve(U("yakuin"), id6, "承認します。");   // 5万円以上のため役員承認まで必要
        var j6 = _expJournal.Journalize(U("keiri"), id6, new DateTime(2026, 8, 31));
        _journal.Post(U("keiri"), j6);
        count++;

        /*--- 7. 法人カード (技術部 小林 / 承認済・未起票) ----------*/
        var r7 = NewRequest(U("kobayashi"), new DateTime(2026, 9, 3), "8月 法人カード利用分", Codes.PayCard, new[]
        {
            Line(new DateTime(2026, 8, 6),  "E310", "D300", "業務用携帯 通信料", 18_700, true, true, null),
            Line(new DateTime(2026, 8, 14), "E210", "D300", "図面出力用トナー", 23_100, true, true, "P0020"),
            Line(new DateTime(2026, 8, 22), "E220", "D300", "現場用計測工具", 42_900, true, true, "P0020"),
        });
        r7.PartnerCode = "P0070";
        var id7 = _expense.Save(U("kobayashi"), r7);
        _expense.Submit(U("kobayashi"), id7, "法人カード明細と照合済みです。");
        _expense.Approve(U("ito"), id7, "内容を確認しました。");
        _expense.Approve(U("keiri"), id7, "カード会社への未払金として計上します。");
        _expense.Approve(U("yakuin"), id7, "承認します。");
        count++;

        /*--- 8. インボイスなしの取引 (経過措置の確認用) ------------*/
        var r8 = NewRequest(U("tanaka"), new DateTime(2026, 9, 4), "現場近隣 小口購入", Codes.PayReimburse, new[]
        {
            Line(new DateTime(2026, 9, 1), "E220", "D200", "現場用消耗品 (免税事業者から購入)", 8_800, true, false, null),
            Line(new DateTime(2026, 9, 2), "E610", "D200", "現場駐車場 (免税事業者)", 3_300, true, false, null),
        });
        var id8 = _expense.Save(U("tanaka"), r8);
        _expense.Submit(U("tanaka"), id8, "インボイス登録のない事業者からの購入分です。");
        _expense.Approve(U("ito"), id8, "やむを得ないため承認します。");
        count++;

        /*--- 9. 法人カード (営業部 / 仕訳起票済・未払のまま残す) ---*/
        var r9 = NewRequest(U("yamada"), new DateTime(2026, 8, 31), "7月 法人カード利用分", Codes.PayCard, new[]
        {
            Line(new DateTime(2026, 7, 10), "E050", "D100", "出張航空券 (カード決済)", 48_600, true, true, null),
            Line(new DateTime(2026, 7, 18), "E310", "D100", "営業用携帯 通信料", 16_500, true, true, null),
            Line(new DateTime(2026, 7, 24), "E210", "D100", "事務用品 (通販)", 12_800, true, true, "P0020"),
        });
        r9.PartnerCode = "P0070";
        var id9 = _expense.Save(U("yamada"), r9);
        _expense.Submit(U("yamada"), id9, "7月のカード明細と照合済みです。");
        _expense.Approve(U("suzuki"), id9, "確認しました。");
        _expense.Approve(U("keiri"), id9, "カード会社への未払金として計上します。");
        _expense.Approve(U("yakuin"), id9, "承認します。");
        var j9 = _expJournal.Journalize(U("keiri"), id9, new DateTime(2026, 8, 31));
        _journal.Post(U("keiri"), j9);
        count++;

        /*--- 支払データの作成と確定 (従業員への立替精算分) ---------*/
        var payables = _payment.ListOpenPayables()
            .Where(p => p.PayeeType == Codes.PayeeEmployee)
            .Select(p => p.PayableId)
            .ToList();

        if (payables.Count > 0)
        {
            var paymentId = _payment.CreatePayment(U("keiri"), new DateTime(2026, 9, 4), "1120", payables, "8月分 経費精算 振込");
            _payment.ConfirmPayment(U("keiri"), paymentId);
        }

        return count;
    }

    private ExpenseRequest NewRequest(User applicant, DateTime requestDate, string title,
        string paymentMethod, IEnumerable<ExpenseLine> lines)
    {
        var req = new ExpenseRequest
        {
            ApplicantUserId = applicant.UserId,
            DeptCode = applicant.DeptCode,
            RequestDate = requestDate,
            Title = title,
            PaymentMethod = paymentMethod,
            Status = Codes.ReqDraft,
            CreatedByUserId = applicant.UserId,
            UpdatedByUserId = applicant.UserId,
            Lines = lines.ToList(),
        };
        return req;
    }

    /// <summary>
    /// 日付を下限より前にしない。発注日より前の検収日などを避けるために使う。
    /// デモデータの日付は固定だが、インストーラーの実行日は分からないため。
    /// </summary>
    private static DateTime NotBefore(DateTime date, DateTime lowerBound) =>
        date.Date < lowerBound.Date ? lowerBound.Date : date.Date;

    /// <summary>
    /// 経費の発生日を、申請期限の内側に収める。
    ///
    /// デモデータの日付は 2026 年度に固定してあるが、インストーラーは
    /// いつ実行されるか分からない。そのままだと「発生日から 60 日超過」で
    /// 申請が通らず、投入が途中で止まってしまう。
    /// 期限より古い日付だけを、期限の少し内側へ寄せる。
    /// </summary>
    private DateTime WithinDeadline(DateTime date)
    {
        var deadline = int.TryParse(_master.GetConfig(Codes.CfgExpenseDeadline, "60"), out var d) ? d : 60;
        var oldest = DateTime.Today.AddDays(-(deadline - 5));

        if (date.Date < oldest.Date) return oldest.Date;
        if (date.Date > DateTime.Today) return DateTime.Today;
        return date.Date;
    }

    private ExpenseLine Line(DateTime date, string categoryCode, string deptCode, string description,
        decimal amount, bool hasReceipt, bool hasInvoice, string? partnerCode, string? attendees = null)
    {
        var cat = _master.GetCategory(categoryCode)
            ?? throw new InvalidOperationException($"費目 '{categoryCode}' が見つかりません。");

        string? regNo = null;
        if (hasInvoice)
        {
            regNo = partnerCode is null
                ? "T1234567890123"
                : _master.GetPartner(partnerCode)?.InvoiceRegNo ?? "T1234567890123";
        }

        return new ExpenseLine
        {
            ExpenseDate = WithinDeadline(date),
            CategoryCode = cat.CategoryCode,
            AccountCode = cat.AccountCode,
            DeptCode = deptCode,
            PartnerCode = partnerCode,
            Description = description,
            Attendees = attendees,
            Amount = amount,
            TaxCode = cat.DefaultTaxCode,
            HasReceipt = hasReceipt,
            HasInvoiceReg = hasInvoice,
            InvoiceRegNo = regNo,
        };
    }

    /*================================================================
     * 月次締め
     *==============================================================*/

    /*================================================================
     * 人員手配
     *
     * 工事と製造ロットへ社員を割り当てる。
     * 工事部長は 2 つの工事を掛け持ちするため、稼働率を 50% ずつにしている。
     *==============================================================*/

    private int CreateAssignments()
    {
        var ito = U("ito");
        var count = 0;

        int? EmployeeOf(string employeeNo) => _db.QueryFirst(
            "SELECT EmployeeId FROM dbo.m_employee WHERE EmployeeNo = @No;",
            r => (int?)r.GetInt32(0), ("@No", employeeNo));

        int? ProjectOf(string projectCode) => _db.QueryFirst(
            "SELECT ProjectId FROM dbo.m_project WHERE ProjectCode = @Code;",
            r => (int?)r.GetInt32(0), ("@Code", projectCode));

        void Assign(string targetType, int targetId, string employeeNo, string role,
            DateTime start, DateTime end, int rate, decimal hours, string status, string? remarks = null)
        {
            if (EmployeeOf(employeeNo) is not { } employeeId) return;

            _assignments.Save(ito, new Assignment
            {
                TargetType = targetType, TargetId = targetId, EmployeeId = employeeId,
                RoleName = role, StartDate = start, EndDate = end,
                AllocationRate = rate, PlannedHours = hours, Status = status, Remarks = remarks,
            });
            count++;
        }

        /*--- 工事への手配 ---*/
        if (ProjectOf("K2026-001") is { } p1)
        {
            Assign(Codes.AsgProject, p1, "E0005", "現場代理人",
                new DateTime(2026, 6, 1), new DateTime(2026, 9, 30), 50, 320m, Codes.AsgConfirmed, "K2026-002 と兼務");
            Assign(Codes.AsgProject, p1, "E0004", "職長",
                new DateTime(2026, 6, 1), new DateTime(2026, 9, 30), 100, 640m, Codes.AsgConfirmed);
            Assign(Codes.AsgProject, p1, "E0010", "作業員",
                new DateTime(2026, 6, 15), new DateTime(2026, 9, 15), 100, 500m, Codes.AsgConfirmed);
            Assign(Codes.AsgProject, p1, "E0011", "作業員",
                new DateTime(2026, 7, 1), new DateTime(2026, 9, 15), 100, 400m, Codes.AsgConfirmed);
        }

        if (ProjectOf("K2026-002") is { } p2)
        {
            Assign(Codes.AsgProject, p2, "E0005", "現場代理人",
                new DateTime(2026, 8, 1), new DateTime(2026, 11, 30), 50, 320m, Codes.AsgConfirmed, "K2026-001 と兼務");
            Assign(Codes.AsgProject, p2, "E0013", "職長",
                new DateTime(2026, 8, 1), new DateTime(2026, 11, 30), 100, 640m, Codes.AsgConfirmed);
            Assign(Codes.AsgProject, p2, "E0012", "技術担当",
                new DateTime(2026, 8, 1), new DateTime(2026, 10, 31), 50, 200m, Codes.AsgPlanned, "設計変更の対応");

            // 手配が重なる例。E0010 は 9/15 まで K2026-001 に 100% 入っているので、
            // 9/1〜9/15 は合計 150% になり、画面では注意の色が付く
            Assign(Codes.AsgProject, p2, "E0010", "応援",
                new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), 50, 60m, Codes.AsgPlanned, "立ち上げ時の応援");
        }

        if (ProjectOf("K2026-003") is { } p3)
        {
            Assign(Codes.AsgProject, p3, "E0004", "職長",
                new DateTime(2026, 4, 1), new DateTime(2026, 5, 31), 100, 320m, Codes.AsgDone, "完成");
        }

        /*--- 製造ロットへの手配 ---*/
        var lots = _db.Query(
            "SELECT TOP 2 LotId, PlanDate FROM dbo.t_lot ORDER BY LotId;",
            r => new { LotId = r.GetInt32(0), PlanDate = r.GetDateTime(1) });

        foreach (var lot in lots)
        {
            Assign(Codes.AsgLot, lot.LotId, "E0006", "作業者",
                lot.PlanDate, lot.PlanDate.AddDays(10), 50, 40m, Codes.AsgConfirmed);
            Assign(Codes.AsgLot, lot.LotId, "E0012", "作業者",
                lot.PlanDate, lot.PlanDate.AddDays(10), 50, 40m, Codes.AsgConfirmed);
        }

        return count;
    }

    /*================================================================
     * 給与計算
     *
     *   2026年4月分〜8月分 : 計算して確定 (給与仕訳を起票)
     *   2026年9月分       : 計算だけして計算中のまま残す
     *
     * さらに 2026年分の源泉徴収票を作り、年間の集計まで確かめられるようにする。
     *==============================================================*/

    private int CreatePayrolls()
    {
        var keiri = U("keiri");
        var count = 0;

        // 支給日は翌月 25 日。時間外は月ごとに少しずつ変える
        foreach (var month in new[] { 4, 5, 6, 7, 8, 9 })
        {
            var ym = $"2026{month:00}";
            var payDate = new DateTime(2026, month, 1).AddMonths(1).AddDays(24);

            var payrollId = _payroll.Create(keiri, ym, payDate);
            _payroll.Calculate(keiri, payrollId);

            // 現場の社員に時間外を入れて、再計算で反映されることを見せる
            foreach (var (employeeNo, hours) in new (string No, decimal Hours)[]
            {
                ("E0002", 8m + month), ("E0004", 12m + month), ("E0006", 4m),
                ("E0010", 16m), ("E0011", 20m), ("E0012", 6m), ("E0013", 10m),
            })
            {
                var employeeId = _db.QueryFirst(
                    "SELECT EmployeeId FROM dbo.m_employee WHERE EmployeeNo = @No;",
                    r => (int?)r.GetInt32(0), ("@No", employeeNo));

                if (employeeId is not { } id) continue;

                _payroll.SaveInput(keiri, payrollId, id, workDays: 20m, overtimeHours: hours,
                    otherDeduction: 0m, remarks: null);
            }

            _payroll.Calculate(keiri, payrollId);
            count++;

            // 9月分は計算中のまま残す
            if (month < 9) _payroll.Fix(keiri, payrollId, postJournal: true);
        }

        // 確定した 4月分〜8月分をもとに源泉徴収票を作る
        _payroll.CreateWithholdingSlips(keiri, 2026);

        return count;
    }

    /*================================================================
     * BI (分析用データのコピー)
     *
     * 予算そのものはマスタ投入 (02_master_seed.sql) で入れてあるので、
     * ここでは「別のデータベースへ写す」実行を 1 回だけ行い、
     * 履歴の画面に中身が出るようにする。
     *
     * コピー先へつなげない環境 (SQL Server が 1 つも無いなど) では
     * 例外になるが、デモデータの投入全体を止めるほどのことではないので
     * 理由を出して先へ進む。
     *==============================================================*/

    private int CreateBiSnapshot()
    {
        var keiri = U("keiri");

        try
        {
            var target = _biExport.LoadTarget();
            var (ok, message) = _biExport.TestConnection(target);

            if (!ok)
            {
                Console.WriteLine($"    コピー先へ接続できないためスキップ: {message.Split('\n')[0]}");
                return 0;
            }

            var snapshot = _biExport.Export(keiri, target, fiscalYear: null);
            Console.WriteLine($"    {snapshot.TargetText} へ {snapshot.TableCount} 件 / {snapshot.RowCountTotal:N0} 行");
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"    分析用データのコピーをスキップ: {ex.Message.Split('\n')[0]}");
            return 0;
        }
    }

    private int CloseEarlyPeriods()
    {
        var keiri = U("keiri");
        var closed = 0;

        // 4月〜6月 (第1〜3期間) を締める
        foreach (var periodNo in new[] { 1, 2, 3 })
        {
            try
            {
                _closing.CloseMonthly(keiri, 2026, periodNo);
                closed++;
            }
            catch (BusinessException ex)
            {
                Console.WriteLine($"    第{periodNo}期間の締めをスキップ: {ex.Message.Split('\n')[0]}");
            }
        }

        return closed;
    }
}
