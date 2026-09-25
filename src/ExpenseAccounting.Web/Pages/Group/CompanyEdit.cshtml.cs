using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// グループ会社の登録・編集 (WinForms 版 CompanyEditForm) と、
/// 会社のデータベースの作成 (WinForms 版 GroupCompanyView.CreateDatabase)。
///
/// WinForms 版は [データベースを作成] を押すと確認ダイアログを出してから作った。
/// Web 版は ?provision=true で開くと、作る前の確認 (スクリプトの有無・既にテーブルがあるか・
/// 作り直すと業務データが消えること) を画面の上に出し、[データベースを作成] で作る。
/// 確認の文言は WinForms 版と同じ。
/// </summary>
[Feature(Codes.Features.GroupCompany)]
public sealed class CompanyEditModel : KikanPageModel
{
    /// <summary>編集する会社のコード。空なら新規。</summary>
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [BindProperty(SupportsGet = true)] public bool Provision { get; set; }

    [BindProperty] public bool IsNew { get; set; }
    [BindProperty] public string? CompanyCode { get; set; }
    [BindProperty] public string? CompanyName { get; set; }
    [BindProperty] public string? ShortName { get; set; }
    [BindProperty] public string? DatabaseName { get; set; }
    [BindProperty] public string? ServerName { get; set; }
    [BindProperty] public string? ParentCompanyCode { get; set; }
    [BindProperty] public bool IsParent { get; set; }
    [BindProperty] public decimal OwnershipRatio { get; set; } = 100m;

    /// <summary>0=連結 (全部連結) / 1=持分法 / 2=連結対象外</summary>
    [BindProperty] public int Scope { get; set; }
    [BindProperty] public int FiscalMonth { get; set; } = 3;
    [BindProperty] public string? CorporateNumber { get; set; }
    [BindProperty] public string? InvoiceRegNo { get; set; }
    [BindProperty] public int DisplayOrder { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;

    /// <summary>作成の確認のときに見せた前提 (既にテーブルがあったか)。</summary>
    [BindProperty] public bool Recreate { get; set; }

    public static readonly string[] Scopes = { "連結 (全部連結)", "持分法", "連結対象外" };

    public List<Company> All { get; private set; } = new();

    /// <summary>親会社の候補 (自分以外)。</summary>
    public List<Company> Others => All.Where(c => c.CompanyCode != (IsNew ? "" : Code)).ToList();

    /// <summary>[接続を確認] の結果。</summary>
    public string? StateText { get; private set; }
    public bool StateOk { get; private set; }

    /* データベース作成の確認 */
    public List<string> MissingScripts { get; private set; } = new();
    public string ScriptsDirectory { get; private set; } = "";
    public bool Ready { get; private set; }
    public Company? Target { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Group/Companies" : ReturnUrl;

    public string DefaultDatabaseName => CompanyProvisioner.DefaultDatabaseName;

    public IActionResult OnGet()
    {
        All = S.Companies.ListCompanies(activeOnly: false);

        if (string.IsNullOrEmpty(Code))
        {
            IsNew = true;
            Provision = false;
            FromCompany(new Company { DisplayOrder = (All.Count + 1) * 10 });
            return Page();
        }

        var company = All.FirstOrDefault(c => c.CompanyCode == Code);
        if (company is null)
        {
            FlashWarn = "会社を選んでください。";
            return Redirect(Back);
        }

        IsNew = false;
        FromCompany(company);
        if (Provision && !PrepareProvision(company, out var result)) return result!;
        return Page();
    }

    /// <summary>[接続を確認] : 入力中の内容で接続できるかを確かめる (保存しない)。</summary>
    public IActionResult OnPostTest()
    {
        All = S.Companies.ListCompanies(activeOnly: false);
        try
        {
            var error = S.Companies.TestCompany(Collect());
            StateText = error ?? "接続できます。";
            StateOk = error is null;
        }
        catch (Exception ex)
        {
            StateText = ex.Message;
            StateOk = false;
        }
        if (Provision && !IsNew && All.FirstOrDefault(c => c.CompanyCode == Code) is { } company)
            PrepareProvision(company, out _);
        return Page();
    }

    /// <summary>[保存]</summary>
    public IActionResult OnPostSave()
    {
        All = S.Companies.ListCompanies(activeOnly: false);
        try
        {
            S.Companies.Save(Collect());
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            if (Provision && !IsNew && All.FirstOrDefault(c => c.CompanyCode == Code) is { } company)
                PrepareProvision(company, out _);
            return Page();
        }

        FlashInfo = "保存しました。";
        return Redirect(Back);
    }

    /// <summary>
    /// [データベースを作成] : 選んでいる会社のデータベースを作る。
    ///
    /// 会社を足しただけでは中身が無い。ここで同じスキーマと初期マスタを入れて、
    /// ログインできる状態にする。DbSetup (setup-database.cmd) と同じ手順を通る。
    /// </summary>
    public IActionResult OnPostProvision()
    {
        All = S.Companies.ListCompanies(activeOnly: false);
        var company = All.FirstOrDefault(c => c.CompanyCode == Code);
        if (company is null)
        {
            FlashWarn = "会社を選んでください。";
            return Redirect(Back);
        }

        IsNew = false;
        if (!PrepareProvision(company, out var result)) return result!;

        /* 確認を見せたあとで状態が変わっていたら (別の人が作ったなど)、確認をやり直す */
        if (Ready != Recreate)
        {
            FromCompany(company);
            ViewData["Error"] = "データベースの状態が変わりました。確認の内容を見直してから、もう一度押してください。";
            return Page();
        }

        try
        {
            S.Provisioner.Provision(company, recreate: Ready);
            FlashInfo = $"{company.CompanyCode} {company.CompanyName} のデータベースを作りました。\n" +
                        "ログイン画面で会社を選べるようになります。";
        }
        catch (BusinessException ex)
        {
            FlashWarn = ex.Message;
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
        }

        return Redirect(Back);
    }

    /// <summary>作成の前提を調べる。スクリプトが足りなければ一覧へ戻して知らせる。</summary>
    private bool PrepareProvision(Company company, out IActionResult? result)
    {
        result = null;
        Target = company;
        var provisioner = S.Provisioner;

        ScriptsDirectory = provisioner.ScriptsDirectory;
        MissingScripts = provisioner.MissingScripts();
        if (MissingScripts.Count > 0)
        {
            FlashWarn = "データベースを作るスクリプトが見つかりません。\n\n" +
                        $"探した場所 : {provisioner.ScriptsDirectory}\n" +
                        $"足りないもの : {string.Join(" / ", MissingScripts)}";
            result = Redirect(Back);
            return false;
        }

        Ready = provisioner.IsReady(company);
        Provision = true;
        return true;
    }

    /// <summary>確認の文言 (WinForms 版の Ui.Confirm と同じ)。</summary>
    public string ProvisionMessage
    {
        get
        {
            if (Target is not { } c) return "";
            return Ready
                ? $"{c.CompanyCode} {c.CompanyName} のデータベース\n" +
                  $"'{c.DatabaseName}' には、もうテーブルがあります。\n\n" +
                  "作り直すと、この会社の業務データはすべて消えます。\n" +
                  "続けますか。"
                : $"{c.CompanyCode} {c.CompanyName} のデータベースを作ります。\n\n" +
                  $"サーバー     : {c.ServerName ?? "(いまの接続と同じ)"}\n" +
                  $"データベース : {c.DatabaseName}\n\n" +
                  "初期マスタ (勘定科目・部門・利用者など) まで入ります。\n" +
                  "デモデータは入りません。";
        }
    }

    private void FromCompany(Company c)
    {
        CompanyCode = c.CompanyCode;
        CompanyName = c.CompanyName;
        ShortName = c.ShortName;
        DatabaseName = c.DatabaseName;
        ServerName = c.ServerName ?? "";
        IsParent = c.IsParent;
        OwnershipRatio = Math.Clamp(c.OwnershipRatio, 0.01m, 100m);
        FiscalMonth = Math.Clamp(c.FiscalMonth, 1, 12);
        CorporateNumber = c.CorporateNumber ?? "";
        InvoiceRegNo = c.InvoiceRegNo ?? "";
        DisplayOrder = Math.Clamp(c.DisplayOrder, 0, 9999);
        IsActive = c.IsActive;
        Scope = c.ConsolidationScope switch
        {
            Codes.ConsolEquity => 1,
            Codes.ConsolNone => 2,
            _ => 0,
        };
        ParentCompanyCode = c.ParentCompanyCode is not null && Others.Any(o => o.CompanyCode == c.ParentCompanyCode)
            ? c.ParentCompanyCode : "";
        ModelState.Clear();
    }

    private Company Collect()
    {
        var code = IsNew ? CompanyCode?.Trim() ?? "" : Code ?? "";
        var name = CompanyName?.Trim() ?? "";

        return new Company
        {
            CompanyCode = code,
            CompanyName = name,
            ShortName = string.IsNullOrWhiteSpace(ShortName) ? name : ShortName.Trim(),
            DatabaseName = DatabaseName?.Trim() ?? "",
            ServerName = string.IsNullOrWhiteSpace(ServerName) ? null : ServerName.Trim(),
            ParentCompanyCode = !string.IsNullOrEmpty(ParentCompanyCode) && All.Any(c => c.CompanyCode == ParentCompanyCode && c.CompanyCode != code)
                ? ParentCompanyCode : null,
            IsParent = IsParent,
            OwnershipRatio = Math.Clamp(OwnershipRatio, 0.01m, 100m),
            ConsolidationScope = Scope switch
            {
                1 => Codes.ConsolEquity,
                2 => Codes.ConsolNone,
                _ => Codes.ConsolFull,
            },
            CorporateNumber = string.IsNullOrWhiteSpace(CorporateNumber) ? null : CorporateNumber.Trim(),
            InvoiceRegNo = string.IsNullOrWhiteSpace(InvoiceRegNo) ? null : InvoiceRegNo.Trim(),
            FiscalMonth = Math.Clamp(FiscalMonth, 1, 12),
            DisplayOrder = Math.Clamp(DisplayOrder, 0, 9999),
            IsActive = IsActive,
        };
    }
}
