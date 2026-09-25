using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 手形・債権管理 (WinForms 版 NoteView)。
///
/// 受取手形・支払手形・でんさい・ファクタリングを 1 枚ずつ管理する。
/// 上に一覧、下に選んだ 1 枚の動き (履歴) と、行える操作を出す。
///
/// 操作は状態によって変わる。保有中のものだけが動かせて、
/// 決済・裏書・割引が済んだものは記録を見るだけになる。
/// 受取・振出の登録は /Accounting/NoteEdit、決済などの操作は /Accounting/NoteAction (WinForms 版のダイアログ)。
/// </summary>
[Feature(Codes.Features.FinNote)]
public sealed class NotesModel : KikanPageModel
{
    /// <summary>0=すべて / 1=受取 / 2=支払</summary>
    [BindProperty(SupportsGet = true)] public int Kind { get; set; }

    /// <summary>0=すべて / 1=手形 / 2=でんさい / 3=ファクタリング / 4=小切手</summary>
    [BindProperty(SupportsGet = true)] public int Instrument { get; set; }

    /// <summary>0=すべて / 1=保有 / 2=裏書譲渡 / 3=割引 / 4=譲渡 / 5=決済済 / 6=不渡 / 7=取消</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }

    [BindProperty(SupportsGet = true)] public string? Partner { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    /// <summary>保有中だけ (既定はオン)。</summary>
    [BindProperty(SupportsGet = true)] public bool? OpenOnly { get; set; }

    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>最初から選んでおく証書。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    public static readonly string[] Kinds = { "すべて", "受取", "支払" };
    public static readonly string[] Instruments = { "すべて", "手形", "でんさい", "ファクタリング", "小切手" };
    public static readonly string[] Statuses = { "すべて", "保有", "裏書譲渡", "割引", "譲渡", "決済済", "不渡", "取消" };

    public GridModel Grid { get; } = new() { MaxHeight = 420 };
    public List<Note> Rows { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddYears(1);
        OpenOnly ??= true;

        Partners = S.Master.ListPartners();

        Rows = TryGet(() => S.Notes.Search(new NoteFilter
        {
            NoteKind = Kind switch
            {
                1 => Codes.NoteReceivable,
                2 => Codes.NotePayable,
                _ => null,
            },
            InstrumentType = Instrument switch
            {
                1 => Codes.InstBill,
                2 => Codes.InstDensai,
                3 => Codes.InstFactoring,
                4 => Codes.InstCheck,
                _ => null,
            },
            Status = Status switch
            {
                1 => Codes.NoteHeld,
                2 => Codes.NoteEndorsed,
                3 => Codes.NoteDiscounted,
                4 => Codes.NoteFactored,
                5 => Codes.NoteSettled,
                6 => Codes.NoteDishonored,
                7 => Codes.NoteCanceled,
                _ => null,
            },
            PartnerCode = string.IsNullOrEmpty(Partner) ? null : Partner,
            DueFrom = From.Value.Date,
            DueTo = To.Value.Date,
            Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
            OpenOnly = OpenOnly.Value,
        })) ?? new();

        Grid.Col("NoteNo", "番号", 130).Col("Kind", "区分", 50).Col("Instrument", "種類", 100).Col("Partner", "取引先", 170)
            .Col("DraftNo", "手形番号", 110).Date("IssueDate", "振出日").Date("DueDate", "期日").Money("Amount", "金額")
            .Col("Status", "状態", 80).Col("JournalNo", "発生仕訳", 130);

        foreach (var n in Rows)
        {
            var row = Grid.Add(n.NoteId, n.NoteNo, n.KindName, n.InstrumentName, n.PartnerName, n.DraftNo,
                n.IssueDate, n.DueDate, n.Amount, n.StatusName, n.JournalNo);
            row.Label = n.NoteNo;

            /* 期日が過ぎているものは目に付くようにする */
            if (n.IsOverdue)
                foreach (var c in Grid.Columns) row.Css(c.Name, "text-danger");
        }

        if (Sel is int s && Rows.Any(r => r.NoteId == s)) Grid.SelectedKey = s.ToString();
    }

    public string Summary
    {
        get
        {
            var held = Rows.Where(r => r.IsOpen).ToList();
            var inAmount = held.Where(r => r.IsReceivable).Sum(r => r.Amount);
            var outAmount = held.Where(r => !r.IsReceivable).Sum(r => r.Amount);
            return $"{Rows.Count} 枚 (保有 {held.Count} 枚)   " +
                   $"受取 {inAmount:N0} 円 / 支払 {outAmount:N0} 円 / 差引 {inAmount - outAmount:N0} 円";
        }
    }

    public string Subtitle =>
        $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{Kinds[Math.Clamp(Kind, 0, 2)]}　{Instruments[Math.Clamp(Instrument, 0, 4)]}　{Statuses[Math.Clamp(Status, 0, 7)]}";

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.NoteList, "手形・債権一覧", Subtitle);
    }

    /// <summary>この証書の動き (下の表)。</summary>
    public IActionResult OnGetEvents(int id)
    {
        var grid = new GridModel("events") { Selectable = false, EmptyText = "証書を選ぶと動きが出ます。" };
        grid.Date("EventDate", "日付").Col("EventType", "できごと", 100).Money("Amount", "金額").Money("Fee", "手数料", 90)
            .Col("Counter", "相手先", 150).Col("Bank", "口座", 110).Col("JournalNo", "仕訳", 130).Col("Remarks", "備考", 220);

        try
        {
            var note = S.Notes.Get(id);
            if (note is not null)
            {
                foreach (var e in note.Events)
                {
                    grid.Add(null, e.EventDate, e.EventTypeName, e.Amount, e.FeeAmount,
                        e.CounterPartnerName, e.BankAccountName, e.JournalNo, e.Remarks);
                }
            }
        }
        catch (Exception ex)
        {
            grid.EmptyText = Describe(ex);
        }
        return Partial("_Grid", grid);
    }

    /// <summary>取り消し。発生の仕訳は赤伝で戻り、消し込みも元に戻る。</summary>
    public IActionResult OnPostCancel(int id)
    {
        TryRun(() => S.Notes.Cancel(Me, id, null));
        return ReturnToSelf();
    }
}
