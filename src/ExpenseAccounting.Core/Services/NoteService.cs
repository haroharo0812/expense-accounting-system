using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 期日管理 — 手形・電子記録債権 (でんさい)・ファクタリング。
///
/// 振込以外の決済手段を「証書」として 1 枚ずつ持ち、
/// 受け取ってから期日が来るまでの移り変わりを記録する。
///
///   受取 : 受取 → (裏書 / 割引 / 譲渡) → 決済 or 不渡
///   支払 : 振出 →                        決済
///
/// 動くたびに必ず仕訳を作る。仕訳を作らないのは
/// 「期日の延期 (ジャンプ)」だけで、これは金額が動かないため。
///
/// 状態は t_note.Status、履歴は t_note_event に持つ。
/// 「いま何が起きているか」は Status、「どうしてそうなったか」は履歴、という分担。
/// </summary>
public sealed class NoteService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public NoteService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 読み取り
     *==============================================================*/

    private const string NoteSelect = @"
SELECT n.NoteId, n.NoteNo, n.NoteKind, n.InstrumentType, n.PartnerCode,
       n.DraftNo, n.IssueDate, n.DueDate, n.Amount, n.Status,
       n.DrawerName, n.PayerBankName, n.PayerBranchName,
       n.CustodyAccountCode, n.SettleAccountCode, n.SettledDate,
       n.SourceType, n.SourceId, n.JournalId, n.CreatedAt, n.UpdatedAt,
       p.PartnerName, a.AccountName AS CustodyAccountName, j.JournalNo,
       n.Remarks
FROM dbo.t_note n
LEFT JOIN dbo.m_partner p ON p.PartnerCode = n.PartnerCode
LEFT JOIN dbo.m_account a ON a.AccountCode = n.CustodyAccountCode
LEFT JOIN dbo.t_journal j ON j.JournalId = n.JournalId";

    private static Note MapNote(SqlDataReader r) => new()
    {
        NoteId = Database.GetInt(r, "NoteId"),
        NoteNo = Database.GetString(r, "NoteNo"),
        NoteKind = Database.GetString(r, "NoteKind"),
        InstrumentType = Database.GetString(r, "InstrumentType"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DraftNo = Database.GetStringOrNull(r, "DraftNo"),
        IssueDate = Database.GetDate(r, "IssueDate"),
        DueDate = Database.GetDate(r, "DueDate"),
        Amount = Database.GetDecimal(r, "Amount"),
        Status = Database.GetString(r, "Status"),
        DrawerName = Database.GetStringOrNull(r, "DrawerName"),
        PayerBankName = Database.GetStringOrNull(r, "PayerBankName"),
        PayerBranchName = Database.GetStringOrNull(r, "PayerBranchName"),
        CustodyAccountCode = Database.GetString(r, "CustodyAccountCode"),
        CustodyAccountName = Database.GetStringOrNull(r, "CustodyAccountName"),
        SettleAccountCode = Database.GetStringOrNull(r, "SettleAccountCode"),
        SettledDate = Database.GetDateOrNull(r, "SettledDate"),
        SourceType = Database.GetStringOrNull(r, "SourceType"),
        SourceId = Database.GetIntOrNull(r, "SourceId"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    /// <summary>証書の検索。</summary>
    public List<Note> Search(NoteFilter f)
    {
        var sql = NoteSelect + @"
WHERE (@Kind IS NULL OR n.NoteKind = @Kind)
  AND (@Inst IS NULL OR n.InstrumentType = @Inst)
  AND (@Status IS NULL OR n.Status = @Status)
  AND (@Partner IS NULL OR n.PartnerCode = @Partner)
  AND (@From IS NULL OR n.DueDate >= @From)
  AND (@To IS NULL OR n.DueDate <= @To)
  AND (@Open = 0 OR n.Status = @Held)
  AND (@Kw IS NULL OR n.NoteNo LIKE @Kw OR n.DraftNo LIKE @Kw
       OR n.DrawerName LIKE @Kw OR n.Remarks LIKE @Kw)
ORDER BY n.DueDate, n.NoteId;";

        return _db.Query(sql, MapNote,
            ("@Kind", (object?)f.NoteKind),
            ("@Inst", f.InstrumentType),
            ("@Status", f.Status),
            ("@Partner", f.PartnerCode),
            ("@From", f.DueFrom),
            ("@To", f.DueTo),
            ("@Open", f.OpenOnly ? 1 : 0),
            ("@Held", Codes.NoteHeld),
            ("@Kw", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword}%"));
    }

    /// <summary>1 枚を、履歴と消し込みごと取得する。</summary>
    public Note? Get(int noteId)
    {
        var note = _db.QueryFirst(NoteSelect + " WHERE n.NoteId = @Id;", MapNote, ("@Id", noteId));
        if (note is null) return null;

        note.Events = ListEvents(noteId);
        note.Applications = ListApplications(noteId);
        return note;
    }

    /// <summary>その証書に起きたこと。</summary>
    public List<NoteEvent> ListEvents(int noteId) => _db.Query(@"
SELECT e.NoteEventId, e.NoteId, e.[EventNo], e.EventType, e.EventDate, e.Amount, e.FeeAmount,
       e.CounterPartnerCode, e.BankAccountCode, e.NewDueDate, e.JournalId, e.CreatedAt,
       p.PartnerName AS CounterPartnerName, a.AccountName AS BankAccountName,
       j.JournalNo, u.UserName AS CreatedByName,
       e.Remarks
FROM dbo.t_note_event e
LEFT JOIN dbo.m_partner p ON p.PartnerCode = e.CounterPartnerCode
LEFT JOIN dbo.m_account a ON a.AccountCode = e.BankAccountCode
LEFT JOIN dbo.t_journal j ON j.JournalId = e.JournalId
LEFT JOIN dbo.m_user u ON u.UserId = e.CreatedByUserId
WHERE e.NoteId = @Id
ORDER BY e.[EventNo];", r => new NoteEvent
    {
        NoteEventId = Database.GetInt(r, "NoteEventId"),
        NoteId = Database.GetInt(r, "NoteId"),
        EventNo = Database.GetInt(r, "EventNo"),
        EventType = Database.GetString(r, "EventType"),
        EventDate = Database.GetDate(r, "EventDate"),
        Amount = Database.GetDecimal(r, "Amount"),
        FeeAmount = Database.GetDecimal(r, "FeeAmount"),
        CounterPartnerCode = Database.GetStringOrNull(r, "CounterPartnerCode"),
        CounterPartnerName = Database.GetStringOrNull(r, "CounterPartnerName"),
        BankAccountCode = Database.GetStringOrNull(r, "BankAccountCode"),
        BankAccountName = Database.GetStringOrNull(r, "BankAccountName"),
        NewDueDate = Database.GetDateOrNull(r, "NewDueDate"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    }, ("@Id", noteId));

    /// <summary>その証書で消し込んだ請求書・債務。</summary>
    public List<NoteApplication> ListApplications(int noteId) => _db.Query(@"
SELECT ap.NoteAppId, ap.NoteId, ap.TargetType, ap.TargetId, ap.AppliedAmount,
       CASE ap.TargetType WHEN N'INVOICE' THEN i.InvoiceNo ELSE pa.PayableNo END AS TargetNo,
       CASE ap.TargetType WHEN N'INVOICE' THEN i.DueDate  ELSE pa.DueDate  END AS TargetDueDate,
       CASE ap.TargetType WHEN N'INVOICE' THEN i.Title    ELSE pa.Description END AS TargetTitle
FROM dbo.t_note_application ap
LEFT JOIN dbo.t_invoice i ON ap.TargetType = N'INVOICE' AND i.InvoiceId = ap.TargetId
LEFT JOIN dbo.t_payable pa ON ap.TargetType = N'PAYABLE' AND pa.PayableId = ap.TargetId
WHERE ap.NoteId = @Id
ORDER BY ap.NoteAppId;", r => new NoteApplication
    {
        NoteAppId = Database.GetInt(r, "NoteAppId"),
        NoteId = Database.GetInt(r, "NoteId"),
        TargetType = Database.GetString(r, "TargetType"),
        TargetId = Database.GetInt(r, "TargetId"),
        AppliedAmount = Database.GetDecimal(r, "AppliedAmount"),
        TargetNo = Database.GetStringOrNull(r, "TargetNo"),
        TargetDueDate = Database.GetDateOrNull(r, "TargetDueDate"),
        TargetTitle = Database.GetStringOrNull(r, "TargetTitle"),
    }, ("@Id", noteId));

    /// <summary>手形で回収できる請求書 (未回収のもの)。</summary>
    public List<NoteTarget> OpenInvoices(string? partnerCode = null) => _db.Query(@"
SELECT i.InvoiceId, i.InvoiceNo, i.PartnerCode, i.DueDate,
       i.Amount, i.ReceivedAmount, p.PartnerName, i.Title
FROM dbo.t_invoice i
LEFT JOIN dbo.m_partner p ON p.PartnerCode = i.PartnerCode
WHERE i.Status IN (N'ISSUED', N'PARTIAL')
  AND i.Amount > i.ReceivedAmount
  AND (@Partner IS NULL OR i.PartnerCode = @Partner)
ORDER BY i.DueDate, i.InvoiceId;", r => new NoteTarget
    {
        TargetType = Codes.NoteTargetInvoice,
        TargetId = Database.GetInt(r, "InvoiceId"),
        TargetNo = Database.GetString(r, "InvoiceNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DueDate = Database.GetDate(r, "DueDate"),
        Amount = Database.GetDecimal(r, "Amount"),
        SettledAmount = Database.GetDecimal(r, "ReceivedAmount"),
        Title = Database.GetStringOrNull(r, "Title"),
    }, ("@Partner", (object?)partnerCode));

    /// <summary>手形で支払える債務 (未払のもの)。</summary>
    public List<NoteTarget> OpenPayables(string? partnerCode = null) => _db.Query(@"
SELECT pa.PayableId, pa.PayableNo, pa.PayeePartnerCode, pa.DueDate,
       pa.Amount, pa.PaidAmount, p.PartnerName, pa.Description
FROM dbo.t_payable pa
LEFT JOIN dbo.m_partner p ON p.PartnerCode = pa.PayeePartnerCode
WHERE pa.Status IN (N'OPEN', N'PARTIAL')
  AND pa.Amount > pa.PaidAmount
  AND pa.PayeeType = N'PARTNER'
  AND (@Partner IS NULL OR pa.PayeePartnerCode = @Partner)
ORDER BY pa.DueDate, pa.PayableId;", r => new NoteTarget
    {
        TargetType = Codes.NoteTargetPayable,
        TargetId = Database.GetInt(r, "PayableId"),
        TargetNo = Database.GetString(r, "PayableNo"),
        PartnerCode = Database.GetStringOrNull(r, "PayeePartnerCode") ?? "",
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DueDate = Database.GetDate(r, "DueDate"),
        Amount = Database.GetDecimal(r, "Amount"),
        SettledAmount = Database.GetDecimal(r, "PaidAmount"),
        Title = Database.GetStringOrNull(r, "Description"),
    }, ("@Partner", (object?)partnerCode));

    /// <summary>まもなく期日、とみなす日数。</summary>
    public int AlertDays()
    {
        var v = _master.GetConfig(Codes.CfgNoteAlertDays, "14");
        return int.TryParse(v, out var n) && n > 0 ? n : 14;
    }

    /*================================================================
     * 書き込み
     *
     * どれも「読み直す → 状態を見る → 仕訳を作る → 状態を移す → 履歴を残す」
     * の順で書いてある。更新系はこの形で揃えている。
     *==============================================================*/

    /// <summary>
    /// 受取証書の登録。請求書の消し込みも同時に行う。
    /// 仕訳は 借 受取手形 / 貸 売掛金。
    /// </summary>
    public int Receive(User actor, Note note, IEnumerable<NoteApplication> applications)
    {
        RequireAccounting(actor);
        Validate(note, Codes.NoteReceivable);

        var apps = applications
            .Where(a => a.TargetId > 0 && a.AppliedAmount > 0m)
            .ToList();

        var applied = apps.Sum(a => a.AppliedAmount);
        if (applied > note.Amount)
            throw new BusinessException(
                $"消し込む合計 {applied:N0} 円が、券面額 {note.Amount:N0} 円を超えています。");

        return _db.InTransaction((con, tx) =>
        {
            var acc = LoadAccounts(con, tx);
            var custody = CustodyAccount(acc, Codes.NoteReceivable, note.InstrumentType);
            var partnerName = PartnerName(con, tx, note.PartnerCode);

            foreach (var a in apps) ApplyInvoice(con, tx, actor, a);

            var label = $"{partnerName} {Codes.InstrumentName(note.InstrumentType)}受取";
            var journalId = JournalService.CreateInternal(con, tx, actor, new Journal
            {
                JournalDate = note.IssueDate.Date,
                JournalType = Codes.JnlNormal,
                Description = label,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                Lines =
                {
                    Line(Codes.Debit, custody, note.Amount, note.PartnerCode, label),
                    Line(Codes.Credit, acc.Receivable, note.Amount, note.PartnerCode, label),
                },
            });
            JournalService.PostInternal(con, tx, actor, journalId);

            note.CustodyAccountCode = custody;
            note.Status = Codes.NoteHeld;
            note.JournalId = journalId;
            var noteId = InsertNote(con, tx, actor, note);

            foreach (var a in apps) InsertApplication(con, tx, noteId, Codes.NoteTargetInvoice, a);

            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvReceive,
                EventDate = note.IssueDate.Date,
                Amount = note.Amount,
                JournalId = journalId,
                Remarks = note.Remarks,
            });

            AuditNote(con, tx, actor, "NOTE_RECEIVED", noteId, $"{label} {note.Amount:N0}円");
            return noteId;
        });
    }

    /// <summary>
    /// 支払証書の振出。債務の消し込みも同時に行う。
    /// 仕訳は 借 買掛金・未払金 / 貸 支払手形。
    /// </summary>
    public int Issue(User actor, Note note, IEnumerable<NoteApplication> applications)
    {
        RequireAccounting(actor);
        Validate(note, Codes.NotePayable);

        var apps = applications
            .Where(a => a.TargetId > 0 && a.AppliedAmount > 0m)
            .ToList();

        var applied = apps.Sum(a => a.AppliedAmount);
        if (applied > note.Amount)
            throw new BusinessException(
                $"消し込む合計 {applied:N0} 円が、券面額 {note.Amount:N0} 円を超えています。");

        return _db.InTransaction((con, tx) =>
        {
            var acc = LoadAccounts(con, tx);
            var custody = CustodyAccount(acc, Codes.NotePayable, note.InstrumentType);
            var partnerName = PartnerName(con, tx, note.PartnerCode);

            /* 相手勘定は債務側に合わせる (買掛金か未払金か) */
            var payableAccount = acc.PayableOther;
            foreach (var a in apps)
            {
                var code = ApplyPayable(con, tx, a);
                if (!string.IsNullOrEmpty(code)) payableAccount = code;
            }

            var label = $"{partnerName} {Codes.InstrumentName(note.InstrumentType)}振出";
            var journalId = JournalService.CreateInternal(con, tx, actor, new Journal
            {
                JournalDate = note.IssueDate.Date,
                JournalType = Codes.JnlNormal,
                Description = label,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                Lines =
                {
                    Line(Codes.Debit, payableAccount, note.Amount, note.PartnerCode, label),
                    Line(Codes.Credit, custody, note.Amount, note.PartnerCode, label),
                },
            });
            JournalService.PostInternal(con, tx, actor, journalId);

            note.CustodyAccountCode = custody;
            note.Status = Codes.NoteHeld;
            note.JournalId = journalId;
            var noteId = InsertNote(con, tx, actor, note);

            foreach (var a in apps) InsertApplication(con, tx, noteId, Codes.NoteTargetPayable, a);

            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvIssue,
                EventDate = note.IssueDate.Date,
                Amount = note.Amount,
                JournalId = journalId,
                Remarks = note.Remarks,
            });

            AuditNote(con, tx, actor, "NOTE_ISSUED", noteId, $"{label} {note.Amount:N0}円");
            return noteId;
        });
    }

    /// <summary>
    /// 裏書譲渡。受け取った手形を、そのまま支払に回す。
    /// 仕訳は 借 買掛金 / 貸 受取手形。
    /// </summary>
    public void Endorse(User actor, int noteId, DateTime eventDate,
                        string counterPartnerCode, int? payableId, string? remarks)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(counterPartnerCode))
            throw new BusinessException("裏書の相手先を選んでください。");

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, Codes.NoteReceivable, "裏書");
            var acc = LoadAccounts(con, tx);
            var counterName = PartnerName(con, tx, counterPartnerCode);

            var payableAccount = acc.PayableOther;
            if (payableId is int pid)
            {
                var app = new NoteApplication { TargetId = pid, AppliedAmount = note.Amount };
                var code = ApplyPayable(con, tx, app);
                if (!string.IsNullOrEmpty(code)) payableAccount = code;
            }

            var label = $"{note.NoteNo} {counterName} へ裏書譲渡";
            var journalId = JournalService.CreateInternal(con, tx, actor, new Journal
            {
                JournalDate = eventDate.Date,
                JournalType = Codes.JnlNormal,
                Description = label,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                SourceId = noteId,
                Lines =
                {
                    Line(Codes.Debit, payableAccount, note.Amount, counterPartnerCode, label),
                    Line(Codes.Credit, note.CustodyAccountCode, note.Amount, note.PartnerCode, label),
                },
            });
            JournalService.PostInternal(con, tx, actor, journalId);

            SetStatus(con, tx, actor, noteId, Codes.NoteEndorsed);
            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvEndorse,
                EventDate = eventDate.Date,
                Amount = note.Amount,
                CounterPartnerCode = counterPartnerCode,
                JournalId = journalId,
                Remarks = remarks,
            });

            AuditNote(con, tx, actor, "NOTE_ENDORSED", noteId, label);
        });
    }

    /// <summary>
    /// 割引。銀行に持ち込んで、期日前に現金化する。
    /// 仕訳は 借 当座預金 (券面 - 割引料) / 借 手形売却損 / 貸 受取手形。
    /// </summary>
    public void Discount(User actor, int noteId, DateTime eventDate,
                         string? bankAccountCode, decimal feeAmount, string? remarks)
        => SellInternal(actor, noteId, eventDate, bankAccountCode, feeAmount, null, remarks,
                        Codes.NoteDiscounted, Codes.NoteEvDiscount, "割引", "割引料");

    /// <summary>
    /// ファクタリング。債権を譲渡して期日前に資金化する。
    /// 会計上の動きは割引と同じ形で、相手先と手数料の名前が変わるだけ。
    /// </summary>
    public void Factor(User actor, int noteId, DateTime eventDate,
                       string? bankAccountCode, decimal feeAmount,
                       string? counterPartnerCode, string? remarks)
        => SellInternal(actor, noteId, eventDate, bankAccountCode, feeAmount, counterPartnerCode,
                        remarks, Codes.NoteFactored, Codes.NoteEvFactor,
                        "債権譲渡 (ファクタリング)", "手数料");

    /// <summary>割引とファクタリングは仕訳の形が同じなので、1 つにまとめる。</summary>
    private void SellInternal(User actor, int noteId, DateTime eventDate,
                              string? bankAccountCode, decimal feeAmount,
                              string? counterPartnerCode, string? remarks,
                              string newStatus, string eventType, string label, string feeLabel)
    {
        RequireAccounting(actor);
        var fee = Math.Max(0m, Math.Round(feeAmount, 0, MidpointRounding.AwayFromZero));

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, Codes.NoteReceivable, label);
            var acc = LoadAccounts(con, tx);
            var bank = string.IsNullOrWhiteSpace(bankAccountCode) ? acc.Bank : bankAccountCode;

            if (fee >= note.Amount)
                throw new BusinessException($"{feeLabel}が券面額以上になっています。");

            var desc = $"{note.NoteNo} {label}";
            var journal = new Journal
            {
                JournalDate = eventDate.Date,
                JournalType = Codes.JnlNormal,
                Description = desc,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                SourceId = noteId,
            };
            journal.Lines.Add(Line(Codes.Debit, bank, note.Amount - fee, null, desc));
            if (fee > 0m)
                journal.Lines.Add(Line(Codes.Debit, acc.SaleLoss, fee, null, $"{desc} {feeLabel}"));
            journal.Lines.Add(
                Line(Codes.Credit, note.CustodyAccountCode, note.Amount, note.PartnerCode, desc));

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            JournalService.PostInternal(con, tx, actor, journalId);

            SetStatus(con, tx, actor, noteId, newStatus);
            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = eventType,
                EventDate = eventDate.Date,
                Amount = note.Amount,
                FeeAmount = fee,
                BankAccountCode = bank,
                CounterPartnerCode = counterPartnerCode,
                JournalId = journalId,
                Remarks = remarks,
            });

            AuditNote(con, tx, actor, $"NOTE_{eventType}", noteId, $"{desc} {feeLabel} {fee:N0}円");
        });
    }

    /// <summary>
    /// 期日の決済。
    ///   受取 : 借 当座預金 / 貸 受取手形
    ///   支払 : 借 支払手形 / 貸 当座預金
    /// </summary>
    public void Settle(User actor, int noteId, DateTime eventDate,
                       string? bankAccountCode, string? remarks)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, null, "決済");
            var acc = LoadAccounts(con, tx);
            var bank = string.IsNullOrWhiteSpace(bankAccountCode) ? acc.Bank : bankAccountCode;

            var label = $"{note.NoteNo} 期日決済";
            var journal = new Journal
            {
                JournalDate = eventDate.Date,
                JournalType = Codes.JnlNormal,
                Description = label,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                SourceId = noteId,
            };

            if (note.IsReceivable)
            {
                journal.Lines.Add(Line(Codes.Debit, bank, note.Amount, null, label));
                journal.Lines.Add(Line(Codes.Credit, note.CustodyAccountCode, note.Amount,
                                       note.PartnerCode, label));
            }
            else
            {
                journal.Lines.Add(Line(Codes.Debit, note.CustodyAccountCode, note.Amount,
                                       note.PartnerCode, label));
                journal.Lines.Add(Line(Codes.Credit, bank, note.Amount, null, label));
            }

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            JournalService.PostInternal(con, tx, actor, journalId);

            Database.Execute(con, tx, @"
UPDATE dbo.t_note
SET Status = @Status, SettleAccountCode = @Acc, SettledDate = @Date,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE NoteId = @Id;",
                ("@Id", noteId), ("@Status", Codes.NoteSettled), ("@Acc", bank),
                ("@Date", eventDate.Date), ("@User", actor.UserId));

            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvSettle,
                EventDate = eventDate.Date,
                Amount = note.Amount,
                BankAccountCode = bank,
                JournalId = journalId,
                Remarks = remarks,
            });

            AuditNote(con, tx, actor, "NOTE_SETTLED", noteId, $"{label} {note.Amount:N0}円");
        });
    }

    /// <summary>
    /// 不渡り。受取手形を不渡手形へ振り替える。
    /// 仕訳は 借 不渡手形 / 貸 受取手形。
    /// </summary>
    public void Dishonor(User actor, int noteId, DateTime eventDate, string? remarks)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, Codes.NoteReceivable, "不渡");
            var acc = LoadAccounts(con, tx);

            var label = $"{note.NoteNo} 不渡";
            var journalId = JournalService.CreateInternal(con, tx, actor, new Journal
            {
                JournalDate = eventDate.Date,
                JournalType = Codes.JnlNormal,
                Description = label,
                Status = Codes.JnlDraft,
                SourceType = "NOTE",
                SourceId = noteId,
                Lines =
                {
                    Line(Codes.Debit, acc.Dishonored, note.Amount, note.PartnerCode, label),
                    Line(Codes.Credit, note.CustodyAccountCode, note.Amount, note.PartnerCode, label),
                },
            });
            JournalService.PostInternal(con, tx, actor, journalId);

            SetStatus(con, tx, actor, noteId, Codes.NoteDishonored);
            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvDishonor,
                EventDate = eventDate.Date,
                Amount = note.Amount,
                JournalId = journalId,
                Remarks = remarks,
            });

            AuditNote(con, tx, actor, "NOTE_DISHONORED", noteId, label);
        });
    }

    /// <summary>
    /// 期日の延期 (ジャンプ)。
    /// 券面の金額は動かないため、仕訳は作らない。期日だけを書き換える。
    /// </summary>
    public void Jump(User actor, int noteId, DateTime eventDate, DateTime newDueDate, string? remarks)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, null, "期日の延期");
            if (newDueDate.Date <= note.DueDate.Date)
                throw new BusinessException("新しい期日は、いまの期日より後にしてください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_note
SET DueDate = @Due, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE NoteId = @Id;",
                ("@Id", noteId), ("@Due", newDueDate.Date), ("@User", actor.UserId));

            AddEvent(con, tx, actor, noteId, new NoteEvent
            {
                EventType = Codes.NoteEvJump,
                EventDate = eventDate.Date,
                Amount = note.Amount,
                NewDueDate = newDueDate.Date,
                Remarks = remarks,
            });

            AuditNote(con, tx, actor, "NOTE_JUMPED", noteId,
                $"{note.NoteNo} 期日 {note.DueDate:yyyy-MM-dd} → {newDueDate:yyyy-MM-dd}");
        });
    }

    /// <summary>
    /// 取り消し。発生の仕訳を赤伝で戻し、消し込みも元に戻す。
    /// 状態が動いた (裏書・割引・決済した) ものは取り消せない。
    /// </summary>
    public void Cancel(User actor, int noteId, string? reason)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var note = Lock(con, tx, noteId, null, "取り消し");

            var moved = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT COUNT(*) FROM dbo.t_note_event
WHERE NoteId = @Id AND EventType NOT IN (@Recv, @Issue);",
                ("@Id", noteId), ("@Recv", Codes.NoteEvReceive), ("@Issue", Codes.NoteEvIssue)));

            if (moved > 0)
                throw new BusinessException(
                    "裏書・割引・決済などを行ったあとの証書は取り消せません。\n" +
                    "取り消す場合は、その操作を戻す仕訳を手で入れてください。");

            /*--- 消し込みを戻す ---*/
            var apps = Database.Query(con, tx,
                "SELECT TargetType, TargetId, AppliedAmount FROM dbo.t_note_application WHERE NoteId = @Id;",
                r => (Type: Database.GetString(r, "TargetType"),
                      Id: Database.GetInt(r, "TargetId"),
                      Amount: Database.GetDecimal(r, "AppliedAmount")),
                ("@Id", noteId));

            foreach (var a in apps)
            {
                if (a.Type == Codes.NoteTargetInvoice)
                {
                    Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET ReceivedAmount = ReceivedAmount - @Amount,
    Status = CASE WHEN ReceivedAmount - @Amount <= 0 THEN N'ISSUED' ELSE N'PARTIAL' END,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;", ("@Id", a.Id), ("@Amount", a.Amount), ("@User", actor.UserId));
                }
                else
                {
                    Database.Execute(con, tx, @"
UPDATE dbo.t_payable
SET PaidAmount = PaidAmount - @Amount,
    Status = CASE WHEN PaidAmount - @Amount <= 0 THEN N'OPEN' ELSE N'PARTIAL' END
WHERE PayableId = @Id;", ("@Id", a.Id), ("@Amount", a.Amount));
                }
            }

            Database.Execute(con, tx,
                "DELETE FROM dbo.t_note_application WHERE NoteId = @Id;", ("@Id", noteId));

            /*--- 発生の仕訳を赤伝で戻す ---*/
            if (note.JournalId is int jid)
            {
                JournalService.ReverseInternal(con, tx, actor, jid, DateTime.Today,
                    reason ?? $"{note.NoteNo} の取り消し");
            }

            SetStatus(con, tx, actor, noteId, Codes.NoteCanceled);
            AuditNote(con, tx, actor, "NOTE_CANCELED", noteId,
                $"{note.NoteNo} {(string.IsNullOrWhiteSpace(reason) ? "" : $"理由: {reason}")}");
        });
    }

    /*================================================================
     * 内側の道具
     *==============================================================*/

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("この操作は経理または管理者だけが行えます。");
    }

    private static void Validate(Note note, string expectedKind)
    {
        note.NoteKind = expectedKind;

        if (note.Amount <= 0m) throw new BusinessException("金額を入れてください。");
        if (string.IsNullOrWhiteSpace(note.PartnerCode))
            throw new BusinessException("取引先を選んでください。");
        if (note.DueDate.Date < note.IssueDate.Date)
            throw new BusinessException("支払期日は、振出日以降にしてください。");

        if (note.InstrumentType is not (Codes.InstBill or Codes.InstDensai
            or Codes.InstFactoring or Codes.InstCheck))
            throw new BusinessException("証書の種類が正しくありません。");
    }

    /// <summary>仕訳に使う勘定科目。設定から引く。</summary>
    private readonly record struct NoteAccounts(
        string NoteReceivable, string NotePayable,
        string DensaiReceivable, string DensaiPayable,
        string Dishonored, string SaleLoss,
        string Receivable, string PayableOther, string Bank);

    private static NoteAccounts LoadAccounts(SqlConnection con, SqlTransaction tx) => new(
        MasterService.GetConfig(con, tx, Codes.CfgAccNoteReceivable, "1145"),
        MasterService.GetConfig(con, tx, Codes.CfgAccNotePayable, "2105"),
        MasterService.GetConfig(con, tx, Codes.CfgAccDensaiReceivable, "1147"),
        MasterService.GetConfig(con, tx, Codes.CfgAccDensaiPayable, "2106"),
        MasterService.GetConfig(con, tx, Codes.CfgAccNoteDishonored, "1146"),
        MasterService.GetConfig(con, tx, Codes.CfgAccNoteSaleLoss, "7120"),
        MasterService.GetConfig(con, tx, Codes.CfgAccReceivable, "1140"),
        MasterService.GetConfig(con, tx, Codes.CfgAccPayableOther, "2120"),
        MasterService.GetConfig(con, tx, Codes.CfgAccBank, "1120"));

    /// <summary>その証書を載せる勘定科目。でんさいは手形と分けている。</summary>
    private static string CustodyAccount(NoteAccounts acc, string kind, string instrument)
        => kind == Codes.NoteReceivable
            ? (instrument == Codes.InstDensai ? acc.DensaiReceivable : acc.NoteReceivable)
            : (instrument == Codes.InstDensai ? acc.DensaiPayable : acc.NotePayable);

    private static string PartnerName(SqlConnection con, SqlTransaction tx, string code)
        => Database.Scalar(con, tx,
            "SELECT PartnerName FROM dbo.m_partner WHERE PartnerCode = @Code;",
            ("@Code", code)) as string ?? code;

    /// <summary>更新のために 1 枚を読み、動かせる状態かを確かめる。</summary>
    private static Note Lock(SqlConnection con, SqlTransaction tx, int noteId,
                             string? expectedKind, string operation)
    {
        var note = Database.QueryFirst(con, tx, @"
SELECT NoteId, NoteNo, NoteKind, InstrumentType, PartnerCode, DueDate, Amount, Status,
       CustodyAccountCode, JournalId
FROM dbo.t_note WITH (UPDLOCK) WHERE NoteId = @Id;", r => new Note
        {
            NoteId = Database.GetInt(r, "NoteId"),
            NoteNo = Database.GetString(r, "NoteNo"),
            NoteKind = Database.GetString(r, "NoteKind"),
            InstrumentType = Database.GetString(r, "InstrumentType"),
            PartnerCode = Database.GetString(r, "PartnerCode"),
            DueDate = Database.GetDate(r, "DueDate"),
            Amount = Database.GetDecimal(r, "Amount"),
            Status = Database.GetString(r, "Status"),
            CustodyAccountCode = Database.GetString(r, "CustodyAccountCode"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
        }, ("@Id", noteId))
            ?? throw new BusinessException("対象の証書が見つかりません。");

        if (note.Status != Codes.NoteHeld)
            throw new BusinessException(
                $"{note.NoteNo} : 状態が「{note.StatusName}」のため、{operation}はできません。");

        if (expectedKind is not null && note.NoteKind != expectedKind)
            throw new BusinessException(
                $"{note.NoteNo} : {Codes.NoteKindName(expectedKind)}の証書でないため、{operation}はできません。");

        return note;
    }

    private static int InsertNote(SqlConnection con, SqlTransaction tx, User actor, Note n)
    {
        var prefix = n.NoteKind == Codes.NoteReceivable ? "NTR" : "NTP";
        var noteNo = NumberGenerator.NextByPrefix(con, tx, prefix, n.IssueDate, 4);

        return Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_note
 (NoteNo, NoteKind, InstrumentType, PartnerCode, DraftNo, IssueDate, DueDate, Amount, Status,
  DrawerName, PayerBankName, PayerBranchName, CustodyAccountCode,
  SourceType, SourceId, JournalId, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.NoteId
VALUES (@No, @Kind, @Inst, @Partner, @Draft, @Issue, @Due, @Amount, @Status,
        @Drawer, @Bank, @Branch, @Custody,
        @SrcType, @SrcId, @Journal, @Remarks, @User, @User);",
            ("@No", noteNo), ("@Kind", n.NoteKind), ("@Inst", n.InstrumentType),
            ("@Partner", n.PartnerCode), ("@Draft", n.DraftNo),
            ("@Issue", n.IssueDate.Date), ("@Due", n.DueDate.Date),
            ("@Amount", n.Amount), ("@Status", n.Status),
            ("@Drawer", n.DrawerName), ("@Bank", n.PayerBankName), ("@Branch", n.PayerBranchName),
            ("@Custody", n.CustodyAccountCode),
            ("@SrcType", n.SourceType), ("@SrcId", n.SourceId), ("@Journal", n.JournalId),
            ("@Remarks", n.Remarks), ("@User", actor.UserId)));
    }

    private static void InsertApplication(SqlConnection con, SqlTransaction tx,
                                          int noteId, string targetType, NoteApplication a)
        => Database.Execute(con, tx, @"
INSERT INTO dbo.t_note_application (NoteId, TargetType, TargetId, AppliedAmount)
VALUES (@Note, @Type, @Target, @Amount);",
            ("@Note", noteId), ("@Type", targetType),
            ("@Target", a.TargetId), ("@Amount", a.AppliedAmount));

    private static void SetStatus(SqlConnection con, SqlTransaction tx, User actor,
                                  int noteId, string status)
        => Database.Execute(con, tx, @"
UPDATE dbo.t_note
SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE NoteId = @Id;", ("@Id", noteId), ("@Status", status), ("@User", actor.UserId));

    private static void AddEvent(SqlConnection con, SqlTransaction tx, User actor,
                                 int noteId, NoteEvent e)
    {
        var no = Convert.ToInt32(Database.Scalar(con, tx,
            "SELECT ISNULL(MAX([EventNo]), 0) + 1 FROM dbo.t_note_event WHERE NoteId = @Id;",
            ("@Id", noteId)));

        Database.Execute(con, tx, @"
INSERT INTO dbo.t_note_event
 (NoteId, [EventNo], EventType, EventDate, Amount, FeeAmount,
  CounterPartnerCode, BankAccountCode, NewDueDate, JournalId, Remarks, CreatedByUserId)
VALUES (@Note, @No, @Type, @Date, @Amount, @Fee,
        @Counter, @Bank, @NewDue, @Journal, @Remarks, @User);",
            ("@Note", noteId), ("@No", no), ("@Type", e.EventType), ("@Date", e.EventDate.Date),
            ("@Amount", e.Amount), ("@Fee", e.FeeAmount),
            ("@Counter", e.CounterPartnerCode), ("@Bank", e.BankAccountCode),
            ("@NewDue", e.NewDueDate), ("@Journal", e.JournalId),
            ("@Remarks", e.Remarks), ("@User", actor.UserId));
    }

    /// <summary>請求書を消し込む。残額を確かめてから更新する。</summary>
    private static void ApplyInvoice(SqlConnection con, SqlTransaction tx,
                                     User actor, NoteApplication a)
    {
        var inv = Database.QueryFirst(con, tx, @"
SELECT InvoiceNo, Status, Amount, ReceivedAmount
FROM dbo.t_invoice WITH (UPDLOCK) WHERE InvoiceId = @Id;",
            r => (No: Database.GetString(r, "InvoiceNo"),
                  Status: Database.GetString(r, "Status"),
                  Amount: Database.GetDecimal(r, "Amount"),
                  Received: Database.GetDecimal(r, "ReceivedAmount")),
            ("@Id", a.TargetId));

        if (inv.No is null) throw new BusinessException("消し込む請求書が見つかりません。");
        if (inv.Status is not ("ISSUED" or "PARTIAL"))
            throw new BusinessException($"{inv.No} : この請求書は消し込めない状態です。");

        var outstanding = inv.Amount - inv.Received;
        if (a.AppliedAmount > outstanding)
            throw new BusinessException(
                $"{inv.No} : 消し込む額 {a.AppliedAmount:N0} 円が残額 {outstanding:N0} 円を超えています。");

        var received = inv.Received + a.AppliedAmount;
        Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET ReceivedAmount = @Recv, Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
            ("@Id", a.TargetId), ("@Recv", received), ("@User", actor.UserId),
            ("@Status", received >= inv.Amount ? "PAID" : "PARTIAL"));
    }

    /// <summary>債務を消し込む。相手勘定 (買掛金 / 未払金) を返す。</summary>
    private static string? ApplyPayable(SqlConnection con, SqlTransaction tx, NoteApplication a)
    {
        var pa = Database.QueryFirst(con, tx, @"
SELECT PayableNo, Status, Amount, PaidAmount, AccountCode
FROM dbo.t_payable WITH (UPDLOCK) WHERE PayableId = @Id;",
            r => (No: Database.GetString(r, "PayableNo"),
                  Status: Database.GetString(r, "Status"),
                  Amount: Database.GetDecimal(r, "Amount"),
                  Paid: Database.GetDecimal(r, "PaidAmount"),
                  Account: Database.GetString(r, "AccountCode")),
            ("@Id", a.TargetId));

        if (pa.No is null) throw new BusinessException("消し込む債務が見つかりません。");
        if (pa.Status is not ("OPEN" or "PARTIAL"))
            throw new BusinessException($"{pa.No} : この債務は消し込めない状態です。");

        var outstanding = pa.Amount - pa.Paid;
        if (a.AppliedAmount > outstanding)
            throw new BusinessException(
                $"{pa.No} : 消し込む額 {a.AppliedAmount:N0} 円が残額 {outstanding:N0} 円を超えています。");

        var paid = pa.Paid + a.AppliedAmount;
        Database.Execute(con, tx, @"
UPDATE dbo.t_payable SET PaidAmount = @Paid, Status = @Status WHERE PayableId = @Id;",
            ("@Id", a.TargetId), ("@Paid", paid),
            ("@Status", paid >= pa.Amount ? "PAID" : "PARTIAL"));

        return pa.Account;
    }

    /// <summary>仕訳の 1 行。資金の動きだけなので税区分は付けない。</summary>
    private static JournalLine Line(char drCr, string accountCode, decimal amount,
                                    string? partnerCode, string description) => new()
    {
        DrCr = drCr,
        AccountCode = accountCode,
        DeptCode = Codes.DeptCommon,
        PartnerCode = partnerCode,
        Amount = amount,
        TaxCode = null,
        TaxAmount = 0m,
        Description = description.Length > 200 ? description[..200] : description,
    };

    /// <summary>
    /// 証書の操作を監査ログに残す。
    /// AuditService は対象種別を引数で受けるが、ここでは常に NOTE。
    /// 記録できないこと自体は業務を止める理由にしないので、握って進める。
    /// </summary>
    private static void AuditNote(SqlConnection con, SqlTransaction tx, User actor,
                                  string eventType, int noteId, string detail)
    {
        try
        {
            Database.Execute(con, tx, @"
INSERT INTO dbo.t_audit_log (UserId, LoginId, EventType, TargetType, TargetId, Detail)
VALUES (@UserId, @LoginId, @EventType, N'NOTE', @TargetId, @Detail);",
                ("@UserId", actor.UserId), ("@LoginId", actor.LoginId),
                ("@EventType", eventType), ("@TargetId", noteId.ToString()),
                ("@Detail", detail.Length > 2000 ? detail[..2000] : detail));
        }
        catch
        {
            /* 監査ログが書けないことで業務を止めない */
        }
    }
}
