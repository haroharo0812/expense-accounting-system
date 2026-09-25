using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 工数入力 (WinForms 版 ProjectLaborView)。日々の作業時間を工事ごとに登録し、月末にまとめて労務費へ振り替える。
/// 一覧の下の入力欄で直接追加できるようにして、毎日の入力を軽くしている。
///
/// 入力欄の値は URL (In〜) にも載せ、登録のあとも工事・作業者・時間などを引き継ぐ
/// (WinForms 版と同じく、作業日だけ翌日に進め、作業内容は空にする)。
/// 「編集」は WinForms 版と同じく、選んだ工数を入力欄に写し、元の行を削除して入力し直す形。
/// </summary>
[Feature(Codes.Features.ConstLabor)]
public sealed class LaborModel : KikanPageModel
{
    /* 検索条件 */
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public int? ProjectId { get; set; }
    [BindProperty(SupportsGet = true)] public int? UserId { get; set; }

    /* 入力欄 */
    [BindProperty(SupportsGet = true)] public int? InProjectId { get; set; }
    [BindProperty(SupportsGet = true)] public int? InUserId { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? InDate { get; set; }
    [BindProperty(SupportsGet = true)] public string? InHours { get; set; }
    [BindProperty(SupportsGet = true)] public string? InRate { get; set; }
    [BindProperty(SupportsGet = true)] public string? InType { get; set; }
    [BindProperty(SupportsGet = true)] public string? InDescription { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    /// <summary>入力欄に写した工数 (編集)。</summary>
    [BindProperty(SupportsGet = true)] public int? CopyId { get; set; }

    public GridModel Grid { get; } = new();
    public List<ProjectLabor> Rows { get; private set; } = new();
    public List<Project> Projects { get; private set; } = new();
    public List<User> Users { get; private set; } = new();

    public ProjectLabor? Copied { get; private set; }
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string SummaryText { get; private set; } = "";
    public string PendingText { get; private set; } = "";

    /// <summary>労務費の振替の確認文 (未振替が無ければ null)。</summary>
    public string? TransferConfirm { get; private set; }

    public IActionResult OnGet()
    {
        Load();

        if (CopyId is { } id)
        {
            var row = TryGet(() => S.ProjectLabor.Get(id));
            if (row is null)
            {
                FlashWarn ??= "対象の工数を選択してください。";
                return ReturnToSelf(new { CopyId = "" });
            }
            if (row.IsTransferred)
            {
                FlashWarn = "労務費として振替済みの工数は編集できません。";
                return ReturnToSelf(new { CopyId = "" });
            }

            // 入力欄に写して、削除 → 再登録の形で直す
            Copied = row;
            InProjectId = row.ProjectId;
            InUserId = row.UserId;
            InDate = row.WorkDate;
            InHours = row.Hours.ToString("0.##");
            InRate = ((long)row.HourlyRate).ToString("N0");
            InType = row.WorkType ?? "";
            InDescription = row.Description ?? "";
            Grid.SelectedKey = row.LaborId.ToString();
        }

        return Page();
    }

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        To ??= DateTime.Today.AddMonths(1);

        Projects = S.Projects.ListOpenProjects();
        Users = S.Master.ListUsers();

        /* 入力欄の既定値 (WinForms 版の初回読み込みと同じ) */
        InProjectId ??= Projects.FirstOrDefault()?.ProjectId;
        InUserId ??= Me.UserId;
        InDate ??= DateTime.Today;
        if (string.IsNullOrEmpty(InRate)) InRate = ((long)S.ProjectLabor.DefaultHourlyRate()).ToString("N0");
        if (string.IsNullOrEmpty(InHours)) InHours = "8";

        Rows = S.ProjectLabor.Search(From.Value.Date, To.Value.Date, ProjectId, UserId);

        Grid.Col("Date", "作業日", 96).Col("User", "作業者", 120).Col("Project", "工事", 300)
            .Col("Hours", "時間", 70, rightAlign: true).Money("Rate", "時間単価", 100).Money("Amount", "労務費", 110)
            .Col("Type", "作業区分", 100).Col("Description", "作業内容", 260).Col("Transferred", "振替", 70);

        foreach (var l in Rows)
        {
            var row = Grid.Add(l.LaborId,
                l.WorkDate.ToString("yyyy/MM/dd"), l.UserName ?? "",
                $"{l.ProjectCode} {l.ProjectName}", l.Hours, l.HourlyRate, l.Amount,
                l.WorkType ?? "", l.Description ?? "", l.IsTransferred ? "振替済" : "");
            row.Label = $"{l.WorkDate:yyyy/MM/dd} {l.UserName} {l.Hours:0.##}時間";
            row.Href = $"{FilterUrl}&CopyId={l.LaborId}";
            if (l.IsTransferred) row.Css("Transferred", "text-accent");
        }

        var hours = Rows.Sum(r => r.Hours);
        var amount = Rows.Sum(r => r.Amount);
        SummaryText = $"{Rows.Count} 件   {hours:0.##} 時間 / {amount:N0} 円";

        var period = To.Value.ToString("yyyyMM");
        var pending = S.ProjectLabor.PendingTransfers(period);
        PendingText = pending.Count == 0
            ? $"{period[..4]}年{period[4..]}月 : 未振替の工数はありません。"
            : $"{period[..4]}年{period[4..]}月 : 未振替 {pending.Count} 工事 / "
              + $"{pending.Sum(p => p.Hours):0.##} 時間 / {pending.Sum(p => p.Amount):N0} 円";

        if (pending.Count > 0)
        {
            var detail = string.Join("\n",
                pending.Select(p => $"　{p.ProjectCode} {p.ProjectName} : {p.Hours:0.##}時間 / {p.Amount:N0}円"));

            TransferConfirm = $"{period[..4]}年{period[4..]}月 の工数を労務費として振り替えます。\n\n"
                + detail + "\n\n"
                + $"合計 {pending.Sum(p => p.Amount):N0} 円\n"
                + "借) 未成工事支出金 / 貸) 給料手当 の仕訳を起票して転記します。よろしいですか?";
        }
    }

    /// <summary>いまの検索条件 (入力欄の値は含めない)。</summary>
    public string FilterUrl =>
        $"/Construction/Labor?From={From:yyyy-MM-dd}&To={To:yyyy-MM-dd}&ProjectId={ProjectId}&UserId={UserId}";

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>登録 (F5)。</summary>
    public IActionResult OnPostAdd()
    {
        Load();

        var project = Projects.FirstOrDefault(p => p.ProjectId == InProjectId);
        if (project is null)
        {
            ViewData["Error"] = "工事を選択してください。原価を計上できる工事 (受注・施工中) だけが表示されます。";
            return Page();
        }

        var user = Users.FirstOrDefault(u => u.UserId == InUserId);
        if (user is null)
        {
            ViewData["Error"] = "作業者を選択してください。";
            return Page();
        }

        var date = (InDate ?? DateTime.Today).Date;
        try
        {
            var labor = new ProjectLabor
            {
                ProjectId = project.ProjectId,
                UserId = user.UserId,
                WorkDate = date,
                Hours = ParseDecimal(InHours),
                HourlyRate = ParseDecimal(InRate),
                WorkType = Blank(InType),
                Description = Blank(InDescription),
            };

            var issues = S.ProjectLabor.Validate(labor);
            if (issues.Any(i => i.IsError))
            {
                ViewData["Error"] = string.Join("\n",
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
                return Page();
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.ProjectLabor.Save(Me, labor);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        // 続けて入力しやすいよう、日付だけ翌日に進める
        var next = date.AddDays(1) > DateTime.Today.AddMonths(1) ? date : date.AddDays(1);

        return ReturnToSelf(new
        {
            InProjectId = project.ProjectId,
            InUserId = user.UserId,
            InDate = next.ToString("yyyy-MM-dd"),
            InHours,
            InRate,
            InType,
            InDescription = "",
            CopyId = "",
        });
    }

    /// <summary>入力欄に写した元の行を削除する (入力欄の値は残す)。</summary>
    public IActionResult OnPostDeleteCopied(int id)
    {
        TryRun(() => S.ProjectLabor.Delete(Me, id));
        return ReturnToSelf(new
        {
            InProjectId, InUserId, InDate = InDate?.ToString("yyyy-MM-dd"),
            InHours, InRate, InType, InDescription, CopyId = "",
        });
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.ProjectLabor.Delete(Me, id));
        return ReturnToSelf(new { CopyId = "" });
    }

    /// <summary>労務費を振替 (検索条件の終了日の年月)。</summary>
    public IActionResult OnPostTransfer()
    {
        To ??= DateTime.Today.AddMonths(1);
        var period = To.Value.ToString("yyyyMM");
        var pending = TryGet(() => S.ProjectLabor.PendingTransfers(period));
        if (pending is null) return ReturnToSelf(new { CopyId = "" });

        if (pending.Count == 0)
        {
            FlashWarn = $"{period[..4]}年{period[4..]}月 に振り替える工数がありません。";
            return ReturnToSelf(new { CopyId = "" });
        }

        if (TryRun(() => S.ProjectLabor.TransferLabor(Me, period,
                new DateTime(int.Parse(period[..4]), int.Parse(period[4..]), 1).AddMonths(1).AddDays(-1),
                postJournal: true)))
        {
            FlashInfo = "労務費を振り替えました。";
        }
        return ReturnToSelf(new { CopyId = "" });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "工数");
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
