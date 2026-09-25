using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 工事の登録・編集 (WinForms 版 ProjectEditForm)。基本情報と JV の構成を 1 画面で扱う。
///
/// WinForms 版は JV の構成員を表の中で直接入力した。Web 版も表の行として入力する
/// (行の追加・削除はボタン)。保存前の入力チェックは WinForms 版と同じく
/// ProjectService.Validate を通し、エラーは止め、警告は内容を見せて確かめてから保存する。
/// </summary>
[Feature(Codes.Features.ConstProject)]
public sealed class ProjectEditModel : KikanPageModel
{
    public sealed class JvInput
    {
        public string? MemberName { get; set; }
        public string? PartnerCode { get; set; }
        public string? ShareRate { get; set; }
        public bool IsSelf { get; set; }
        public bool IsSponsor { get; set; }
        public string? Remarks { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? RowVer { get; set; }
    [BindProperty] public string? ProjectCode { get; set; }
    [BindProperty] public string? ProjectName { get; set; }
    [BindProperty] public string? ProjectKana { get; set; }
    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public int? ManagerUserId { get; set; }
    [BindProperty] public string? SiteAddress { get; set; }
    [BindProperty] public string? ContractAmount { get; set; }
    [BindProperty] public DateTime ContractDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime StartDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime EndDate { get; set; } = DateTime.Today.AddMonths(3);
    [BindProperty] public string RecognitionMethod { get; set; } = Codes.RecogCompleted;
    [BindProperty] public bool IsJv { get; set; }
    [BindProperty] public string? JvShareRate { get; set; }
    [BindProperty] public bool IsSponsor { get; set; } = true;
    [BindProperty] public bool IsActive { get; set; } = true;
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<JvInput> Members { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public bool IsNew => Id == 0;
    public string StatusName { get; private set; } = Codes.ProjectStatusName(Codes.PjPlanned);
    public string HeadName { get; private set; } = "";

    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<User> Users { get; private set; } = new();

    /// <summary>保存前に確かめてもらう警告 (WinForms 版の「このまま保存しますか?」)。</summary>
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Construction/Projects" : ReturnUrl;

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Departments = S.Master.ListDepartments();
        Users = S.Master.ListUsers();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        Project? p;
        if (Id > 0)
        {
            p = TryGet(() => S.Projects.Get(Id));
            if (p is null)
            {
                FlashWarn ??= "工事が見つかりません。";
                return Redirect(Back);
            }
        }
        else
        {
            p = TryGet(() => S.Projects.CreateNew(Me));
            if (p is null) return Redirect(Back);
        }

        FromModel(p);
        return Page();
    }

    private void FromModel(Project p)
    {
        Id = p.ProjectId;
        RowVer = p.RowVer is null ? null : Convert.ToBase64String(p.RowVer);
        StatusName = p.StatusName;
        HeadName = $"{p.ProjectCode} {p.ProjectName}";
        ProjectCode = p.ProjectCode;
        ProjectName = p.ProjectName;
        ProjectKana = p.ProjectKana ?? "";
        PartnerCode = p.PartnerCode;
        DeptCode = p.DeptCode;
        ManagerUserId = p.ManagerUserId;
        SiteAddress = p.SiteAddress ?? "";
        ContractAmount = ((long)p.ContractAmount).ToString("N0");
        ContractDate = p.ContractDate ?? DateTime.Today;
        StartDate = p.StartDate ?? DateTime.Today;
        EndDate = p.EndDate ?? DateTime.Today.AddMonths(3);
        RecognitionMethod = p.RecognitionMethod is Codes.RecogPercentage ? Codes.RecogPercentage : Codes.RecogCompleted;
        IsJv = p.IsJv;
        JvShareRate = p.JvShareRate.ToString("0.##");
        IsSponsor = p.IsSponsor;
        IsActive = p.IsActive;
        Remarks = p.Remarks ?? "";
        Members = p.JvMembers.Select(m => new JvInput
        {
            MemberName = m.MemberName,
            PartnerCode = m.PartnerCode,
            ShareRate = m.ShareRate.ToString("0.##"),
            IsSelf = m.IsSelf,
            IsSponsor = m.IsSponsor,
            Remarks = m.Remarks ?? "",
        }).ToList();
    }

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        LoadMasters();

        Project project;
        if (Id > 0)
        {
            var current = TryGet(() => S.Projects.Get(Id));
            if (current is null)
            {
                FlashWarn ??= "工事が見つかりません。";
                return Redirect(Back);
            }
            project = current;
            project.RowVer = string.IsNullOrEmpty(RowVer) ? null : Convert.FromBase64String(RowVer);
        }
        else
        {
            project = S.Projects.CreateNew(Me);
        }

        StatusName = project.StatusName;
        HeadName = $"{project.ProjectCode} {project.ProjectName}";

        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);
        if (partner is null)
        {
            ViewData["Error"] = "発注者を選択してください。";
            return Page();
        }

        var isNew = Id == 0;
        if (isNew) project.ProjectCode = ProjectCode?.Trim() ?? "";   // 工事番号は後から変更できない
        project.ProjectName = ProjectName?.Trim() ?? "";
        project.ProjectKana = Blank(ProjectKana);
        project.PartnerCode = partner.PartnerCode;
        project.DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
        project.ManagerUserId = Users.FirstOrDefault(u => u.UserId == ManagerUserId)?.UserId;
        project.SiteAddress = Blank(SiteAddress);
        project.ContractAmount = ParseDecimal(ContractAmount);
        project.ContractDate = ContractDate.Date;
        project.StartDate = StartDate.Date;
        project.EndDate = EndDate.Date;
        project.RecognitionMethod = RecognitionMethod is Codes.RecogPercentage ? Codes.RecogPercentage : Codes.RecogCompleted;
        project.IsJv = IsJv;
        project.JvShareRate = IsJv ? ParseDecimal(JvShareRate) : 100m;
        project.IsSponsor = !IsJv || IsSponsor;
        project.IsActive = IsActive;
        project.Remarks = Blank(Remarks);
        project.JvMembers = CollectJvMembers(project.ProjectId);

        try
        {
            var issues = S.Projects.Validate(project, isNew);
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

            S.Projects.Save(Me, project, isNew);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = isNew ? $"工事を登録しました。\n工事番号 : {project.ProjectCode}" : "保存しました。";
        return Redirect(Back);
    }

    private List<ProjectJvMember> CollectJvMembers(int projectId)
    {
        var list = new List<ProjectJvMember>();
        if (!IsJv) return list;

        foreach (var m in Members)
        {
            var name = m.MemberName?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;

            list.Add(new ProjectJvMember
            {
                ProjectId = projectId,
                PartnerCode = string.IsNullOrWhiteSpace(m.PartnerCode) ? null : m.PartnerCode,
                MemberName = name,
                ShareRate = ParseDecimal(m.ShareRate),
                IsSelf = m.IsSelf,
                IsSponsor = m.IsSponsor,
                Remarks = Blank(m.Remarks),
            });
        }

        return list;
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    /// <summary>JV の比率合計と自社の取り分 (WinForms 版 UpdateJvInfo と同じ式)。</summary>
    public (string Text, bool Bad) JvInfo
    {
        get
        {
            if (!IsJv) return ("単独施工です。JV にする場合はチェックしてください。", false);

            var total = Members.Sum(m => ParseDecimal(m.ShareRate));
            var contract = ParseDecimal(ContractAmount);
            var rate = ParseDecimal(JvShareRate);
            var share = decimal.Round(contract * rate / 100m, 0, MidpointRounding.AwayFromZero);

            return ($"構成員の比率合計 {total:0.##}%   自社の取り分 {share:N0} 円 (請負 {contract:N0} 円 × {rate:0.##}%)",
                Math.Abs(total - 100m) > 0.01m);
        }
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
