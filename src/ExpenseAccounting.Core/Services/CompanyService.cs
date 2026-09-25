using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// グループ会社の管理。統制データベース (m_company) だけを見る。
///
/// 業務データは会社ごとに別のデータベースにあり、このサービスは
/// 「どの会社が、どのデータベースを使うか」を答えるだけである。
/// 会社をまたいでデータを読むのは連結処理と統合 BI だけで、
/// そのときも会社ごとに接続を開き直す。
/// </summary>
public sealed class CompanyService
{
    private readonly Database _control;
    private readonly string _baseConnectionString;

    public CompanyService(AppSettings settings)
    {
        _baseConnectionString = settings.ConnectionString;
        _control = new Database(settings.ControlConnectionString);
    }

    public Database Control => _control;

    /*================================================================
     * 参照
     *==============================================================*/

    private const string CompanySelect = @"
SELECT CompanyCode, CompanyName, ShortName, DatabaseName, ServerName, ParentCompanyCode,
       IsParent, OwnershipRatio, ConsolidationScope, CorporateNumber, InvoiceRegNo,
       FiscalMonth, Address, Remarks, DisplayOrder, IsActive, RowVer
FROM dbo.m_company";

    private static Company Map(SqlDataReader r) => new()
    {
        CompanyCode = Database.GetString(r, "CompanyCode"),
        CompanyName = Database.GetString(r, "CompanyName"),
        ShortName = Database.GetString(r, "ShortName"),
        DatabaseName = Database.GetString(r, "DatabaseName"),
        ServerName = Database.GetStringOrNull(r, "ServerName"),
        ParentCompanyCode = Database.GetStringOrNull(r, "ParentCompanyCode"),
        IsParent = Database.GetBool(r, "IsParent"),
        OwnershipRatio = Database.GetDecimal(r, "OwnershipRatio"),
        ConsolidationScope = Database.GetString(r, "ConsolidationScope"),
        CorporateNumber = Database.GetStringOrNull(r, "CorporateNumber"),
        InvoiceRegNo = Database.GetStringOrNull(r, "InvoiceRegNo"),
        FiscalMonth = Database.GetByte(r, "FiscalMonth"),   // TINYINT
        Address = Database.GetStringOrNull(r, "Address"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Company> ListCompanies(bool activeOnly = true) =>
        _control.Query(CompanySelect + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, CompanyCode;", Map, ("@ActiveOnly", activeOnly));

    public Company? Get(string companyCode) =>
        _control.QueryFirst(CompanySelect + " WHERE CompanyCode = @Code;", Map, ("@Code", companyCode));

    /// <summary>連結の頂点になる会社。無ければ null。</summary>
    public Company? GetParent() =>
        _control.QueryFirst(CompanySelect + " WHERE IsParent = 1 AND IsActive = 1;", Map);

    /// <summary>
    /// ログイン画面に出す会社。
    /// m_company_user にその利用者の行が 1 件も無ければ、すべての会社を返す。
    /// </summary>
    public List<Company> ListSelectableCompanies(string? loginId)
    {
        if (string.IsNullOrWhiteSpace(loginId)) return ListCompanies();

        var restricted = Convert.ToInt32(_control.Scalar(
            "SELECT COUNT(*) FROM dbo.m_company_user WHERE LoginId = @Id AND IsActive = 1;",
            ("@Id", loginId))) > 0;

        if (!restricted) return ListCompanies();

        return _control.Query(CompanySelect + @"
WHERE IsActive = 1
  AND CompanyCode IN (SELECT CompanyCode FROM dbo.m_company_user WHERE LoginId = @Id AND IsActive = 1)
ORDER BY DisplayOrder, CompanyCode;", Map, ("@Id", loginId));
    }

    /*================================================================
     * 接続
     *==============================================================*/

    /// <summary>その会社の業務データベースへの接続文字列。</summary>
    public string ConnectionStringFor(Company company) =>
        ConnectionStrings.For(_baseConnectionString, company.ServerName, company.DatabaseName);

    public Database DatabaseFor(Company company) => new(ConnectionStringFor(company));

    /// <summary>接続できるか確かめる。成功なら null、失敗ならメッセージ。</summary>
    public string? TestCompany(Company company)
    {
        try
        {
            var db = DatabaseFor(company);
            var error = db.TestConnection();
            if (error is not null) return DescribeConnectionError(company, error);

            // テーブルが作られているかどうかまで見る
            var hasTables = Convert.ToInt32(db.Scalar(
                "SELECT COUNT(*) FROM sys.tables WHERE name = N'm_user';"));
            return hasTables > 0
                ? null
                : $"データベース '{company.DatabaseName}' はありますが、テーブルがありません。"
                  + " [データベースを作成] で作れます。";
        }
        catch (Exception ex)
        {
            return DescribeConnectionError(company, ex.Message);
        }
    }

    /// <summary>
    /// 接続の失敗を、読んで次の行動が分かる文言にする。
    ///
    /// SQL Server は「データベースがまだ無い」ことを
    /// 「このログインで要求されたデータベースを開けません。ログインに失敗しました」と言う。
    /// そのまま出すと権限の問題に見えるが、実際は作っていないだけのことが多い。
    /// メッセージの文字を読むのではなく、master に聞いて有無を確かめる
    /// (文言は SQL Server の言語設定で変わるため)。
    /// </summary>
    private string DescribeConnectionError(Company company, string raw)
    {
        try
        {
            var master = new Database(
                ConnectionStrings.For(_baseConnectionString, company.ServerName, "master"));

            var exists = Convert.ToInt32(master.Scalar(
                "SELECT COUNT(*) FROM sys.databases WHERE name = @Name;",
                ("@Name", company.DatabaseName))) > 0;

            if (!exists)
            {
                return $"データベース '{company.DatabaseName}' がまだありません。"
                     + " [データベースを作成] で作成してください。";
            }
        }
        catch (Exception)
        {
            // master にも繋げないなら、元のメッセージのほうが手がかりになる
        }

        return raw;
    }

    /// <summary>一覧の各社について接続を確かめ、ConnectionError に結果を入れて返す。</summary>
    public List<Company> ListWithStatus()
    {
        var list = ListCompanies(activeOnly: false);
        foreach (var c in list) c.ConnectionError = TestCompany(c);
        return list;
    }

    /*================================================================
     * 更新
     *==============================================================*/

    public void Save(Company c)
    {
        Validate(c);

        var exists = Convert.ToInt32(_control.Scalar(
            "SELECT COUNT(*) FROM dbo.m_company WHERE CompanyCode = @Code;", ("@Code", c.CompanyCode))) > 0;

        if (exists)
        {
            _control.Execute(@"
UPDATE dbo.m_company
SET CompanyName = @Name, ShortName = @Short, DatabaseName = @Db, ServerName = @Server,
    ParentCompanyCode = @Parent, IsParent = @IsParent, OwnershipRatio = @Ratio,
    ConsolidationScope = @Scope, CorporateNumber = @CorpNo, InvoiceRegNo = @InvNo,
    FiscalMonth = @FM, Address = @Addr, Remarks = @Remarks,
    DisplayOrder = @Order, IsActive = @Active, UpdatedAt = SYSDATETIME()
WHERE CompanyCode = @Code;", Parameters(c));
        }
        else
        {
            _control.Execute(@"
INSERT INTO dbo.m_company
 (CompanyCode, CompanyName, ShortName, DatabaseName, ServerName, ParentCompanyCode,
  IsParent, OwnershipRatio, ConsolidationScope, CorporateNumber, InvoiceRegNo,
  FiscalMonth, Address, Remarks, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Short, @Db, @Server, @Parent, @IsParent, @Ratio, @Scope,
        @CorpNo, @InvNo, @FM, @Addr, @Remarks, @Order, @Active);", Parameters(c));
        }

        // 連結の頂点は 1 社だけ
        if (c.IsParent)
        {
            _control.Execute("UPDATE dbo.m_company SET IsParent = 0 WHERE CompanyCode <> @Code;",
                ("@Code", c.CompanyCode));
        }
    }

    private static (string, object?)[] Parameters(Company c) => new (string, object?)[]
    {
        ("@Code", c.CompanyCode),
        ("@Name", c.CompanyName),
        ("@Short", c.ShortName),
        ("@Db", c.DatabaseName),
        ("@Server", string.IsNullOrWhiteSpace(c.ServerName) ? null : c.ServerName),
        ("@Parent", string.IsNullOrWhiteSpace(c.ParentCompanyCode) ? null : c.ParentCompanyCode),
        ("@IsParent", c.IsParent),
        ("@Ratio", c.OwnershipRatio),
        ("@Scope", c.ConsolidationScope),
        ("@CorpNo", string.IsNullOrWhiteSpace(c.CorporateNumber) ? null : c.CorporateNumber),
        ("@InvNo", string.IsNullOrWhiteSpace(c.InvoiceRegNo) ? null : c.InvoiceRegNo),
        ("@FM", c.FiscalMonth),
        ("@Addr", string.IsNullOrWhiteSpace(c.Address) ? null : c.Address),
        ("@Remarks", string.IsNullOrWhiteSpace(c.Remarks) ? null : c.Remarks),
        ("@Order", c.DisplayOrder),
        ("@Active", c.IsActive),
    };

    private void Validate(Company c)
    {
        if (string.IsNullOrWhiteSpace(c.CompanyCode))
            throw new BusinessException("会社コードを入力してください。");
        if (string.IsNullOrWhiteSpace(c.CompanyName))
            throw new BusinessException("会社名を入力してください。");
        if (string.IsNullOrWhiteSpace(c.DatabaseName))
            throw new BusinessException("データベース名を入力してください。");
        if (c.OwnershipRatio <= 0 || c.OwnershipRatio > 100)
            throw new BusinessException("持株比率は 0 より大きく 100 以下で入力してください。");
        if (c.FiscalMonth is < 1 or > 12)
            throw new BusinessException("決算月は 1 〜 12 で入力してください。");
        if (!string.IsNullOrWhiteSpace(c.ParentCompanyCode) && c.ParentCompanyCode == c.CompanyCode)
            throw new BusinessException("自分自身を親会社にはできません。");

        // 同じデータベースを 2 社が使うと、データが混ざる
        var dup = _control.QueryFirst(
            "SELECT CompanyCode FROM dbo.m_company WHERE DatabaseName = @Db AND CompanyCode <> @Code;",
            r => r.GetString(0), ("@Db", c.DatabaseName), ("@Code", c.CompanyCode));
        if (dup is not null)
            throw new BusinessException($"データベース '{c.DatabaseName}' は会社 {dup} が使っています。会社ごとに別のデータベースが必要です。");
    }

    /*================================================================
     * 会社ごとのログイン許可
     *==============================================================*/

    public List<CompanyUser> ListCompanyUsers(string companyCode) =>
        _control.Query(@"
SELECT CompanyCode, LoginId, IsActive FROM dbo.m_company_user
WHERE CompanyCode = @Code ORDER BY LoginId;",
            r => new CompanyUser
            {
                CompanyCode = Database.GetString(r, "CompanyCode"),
                LoginId = Database.GetString(r, "LoginId"),
                IsActive = Database.GetBool(r, "IsActive"),
            }, ("@Code", companyCode));

    public void SetCompanyUsers(string companyCode, IEnumerable<string> loginIds)
    {
        _control.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, "DELETE FROM dbo.m_company_user WHERE CompanyCode = @Code;",
                ("@Code", companyCode));
            foreach (var id in loginIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                Database.Execute(con, tx,
                    "INSERT INTO dbo.m_company_user (CompanyCode, LoginId) VALUES (@Code, @Id);",
                    ("@Code", companyCode), ("@Id", id.Trim()));
            }
        });
    }

    /*================================================================
     * 統制設定
     *==============================================================*/

    public Dictionary<string, string> LoadConfig()
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in _control.Query(
            "SELECT ConfigKey, ConfigValue FROM dbo.m_control_config;",
            r => (r.GetString(0), r.GetString(1))))
        {
            dict[k] = v;
        }
        return dict;
    }

    public string GroupName =>
        LoadConfig().TryGetValue("GROUP_NAME", out var v) ? v : "グループ";
}
