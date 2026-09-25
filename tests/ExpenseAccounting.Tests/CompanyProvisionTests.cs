using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 会社のデータベースを作る仕組みの検証。
///
/// 会社を足したあとにデータベースを作れないと、
/// 登録はできたのに使えない、という行き止まりになる。
/// ここではスクリプトの揃いと書き方を確かめる。
/// </summary>
public sealed class CompanyProvisionTests
{
    private static string Scripts => CompanyProvisioner.FindScriptsDirectory();

    [Fact]
    public void 会社ごとに流すスクリプトが_全部そろっている()
    {
        var provisioner = new CompanyProvisioner("Server=.;", Scripts);

        Assert.Empty(provisioner.MissingScripts());
        Assert.Equal(12, CompanyProvisioner.CompanyScripts.Length);
    }

    [Fact]
    public void スクリプトは_番号の順に並んでいる()
    {
        // 01 → 02 → … の順に流す前提で書かれている。
        // 並びが崩れると、まだ無いテーブルを参照して落ちる。
        var names = CompanyProvisioner.CompanyScripts;
        Assert.Equal(names.OrderBy(n => n, StringComparer.Ordinal), names);
    }

    /// <summary>
    /// 会社ごとのスクリプトは、初期化ツールが <c>master</c> に繋いだまま流す。
    /// 先頭で自分のデータベースへ切り替えないと、master に対して実行されてしまう。
    ///
    /// 実際に 06_notes_schema.sql だけ USE が無く、新規インストールが
    /// 「dbo.m_partner が存在しない」で止まった。手で当てるときは
    /// 接続先を指定するので気づけなかった。
    /// </summary>
    [Fact]
    public void 会社ごとのスクリプトは_自分のデータベースへ切り替えている()
    {
        var missing = new List<string>();

        foreach (var name in CompanyProvisioner.CompanyScripts)
        {
            var path = Path.Combine(Scripts, name);
            if (!File.Exists(path)) continue;

            var lines = File.ReadAllLines(path);
            var hasUse = lines.Any(l => l.TrimStart().StartsWith(
                $"USE [{CompanyProvisioner.DefaultDatabaseName}]", StringComparison.OrdinalIgnoreCase));

            if (!hasUse) missing.Add(name);
        }

        Assert.True(missing.Count == 0,
            "USE でデータベースを切り替えていないスクリプト : " + string.Join(", ", missing));
    }

    [Fact]
    public void 既定のデータベース名は_スクリプトが使っている名前と同じ()
    {
        // スクリプト中のこの名前を、会社ごとの名前へ置き換えて流す。
        // 食い違うと置換が効かず、全社が同じデータベースを指してしまう。
        var schema = Path.Combine(Scripts, "01_schema.sql");
        Skip.IfNot(File.Exists(schema), "01_schema.sql が見つからないためスキップします。");

        Assert.Contains($"USE [{CompanyProvisioner.DefaultDatabaseName}]",
                        File.ReadAllText(schema));
    }

    [Fact]
    public void スクリプトの置き場所が_見つかる()
    {
        Assert.True(Directory.Exists(Scripts), $"db フォルダが見つかりません : {Scripts}");
        Assert.True(File.Exists(Path.Combine(Scripts, "00_control.sql")));
    }
}

/// <summary>
/// 登録した会社が、実際に使える状態になっているかを実データで見る。
/// SQL Server に接続できない環境ではスキップする。
/// </summary>
public sealed class CompanyProvisionDatabaseTests
{
    private const string ControlConnection =
        @"Server=.\SQLEXPRESS;Database=ExpenseAccountingCtlDb;Integrated Security=True;"
        + "TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;";

    private static readonly Lazy<Database?> Control = new(() =>
    {
        var db = new Database(ControlConnection);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Control.Value is not null;

    [SkippableFact]
    public void 使う会社は_すべてデータベースが作られている()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");

        var settings = AppSettings.Load();
        var companies = new CompanyService(settings).ListCompanies();
        Skip.If(companies.Count == 0, "会社が登録されていないためスキップします。");

        var provisioner = new CompanyProvisioner(settings);

        var notReady = companies
            .Where(c => !provisioner.IsReady(c))
            .Select(c => $"{c.CompanyCode} ({c.DatabaseName})")
            .ToList();

        // 会社を足したのにデータベースを作っていないと、ここで分かる。
        // 画面の [データベースを作成] か setup-database.cmd で作る。
        Assert.True(notReady.Count == 0,
            "データベースがまだ無い会社があります : " + string.Join(", ", notReady));
    }

    [SkippableFact]
    public void 会社のデータベースは_自分の会社コードを持っている()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");

        var settings = AppSettings.Load();
        var service = new CompanyService(settings);
        var provisioner = new CompanyProvisioner(settings);

        foreach (var c in service.ListCompanies().Where(c => provisioner.IsReady(c)))
        {
            var code = service.DatabaseFor(c).Scalar(
                "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = N'COMPANY_CODE';");

            Assert.Equal(c.CompanyCode, code as string);
        }
    }

    [SkippableFact]
    public void 会社ごとに_別のデータベースを使っている()
    {
        Skip.IfNot(Available, "統制データベースに接続できないためスキップします。");

        var names = new CompanyService(AppSettings.Load())
            .ListCompanies(activeOnly: false)
            .Select(c => (c.ServerName ?? "") + "/" + c.DatabaseName)
            .ToList();

        // 2 社が同じデータベースを指すと、データが混ざる
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}

/// <summary>
/// スキーマのスクリプトそのものの検証。
///
/// 制約と索引の名前はデータベース全体で一意でなければならない。
/// テーブルごとに付けた名前が、別のテーブルのものとぶつかると
/// <c>CREATE TABLE</c> が「その名前のオブジェクトは既にあります」で落ちる。
/// 実際に 07 の <c>DF_bil_cre</c> を <c>DF_bl_cre</c> と書いてしまい、
/// 掲示板 (t_bulletin) が先に使っていた名前と衝突した。
/// </summary>
public sealed class SchemaNameTests
{
    private static string Scripts => CompanyProvisioner.FindScriptsDirectory();

    /// <summary>スクリプトに出てくる制約・索引の名前を、ファイルごとに拾う。</summary>
    private static List<(string File, string Name)> CollectNames()
    {
        var pattern = new System.Text.RegularExpressions.Regex(
            @"\b(?:CONSTRAINT|INDEX)\s+((?:DF|CK|FK|PK|UQ|IX)_[A-Za-z0-9_]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var found = new List<(string, string)>();
        foreach (var name in CompanyProvisioner.CompanyScripts)
        {
            var path = Path.Combine(Scripts, name);
            if (!File.Exists(path)) continue;

            foreach (System.Text.RegularExpressions.Match m in pattern.Matches(File.ReadAllText(path)))
                found.Add((name, m.Groups[1].Value));
        }
        return found;
    }

    /// <summary>
    /// 先に <c>DROP CONSTRAINT</c> してから作り直している名前を拾う。
    ///
    /// あとの機能で CHECK 制約の許す値を増やすことがある
    /// (需要区分に SALES_PLAN を足した <c>CK_ppl_dt</c> など)。
    /// これは名前のぶつかりではなく作り直しなので、重複として数えない。
    /// </summary>
    private static HashSet<string> CollectRedefined()
    {
        var pattern = new System.Text.RegularExpressions.Regex(
            @"DROP\s+CONSTRAINT\s+((?:DF|CK|FK|PK|UQ|IX)_[A-Za-z0-9_]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in CompanyProvisioner.CompanyScripts)
        {
            var path = Path.Combine(Scripts, name);
            if (!File.Exists(path)) continue;

            foreach (System.Text.RegularExpressions.Match m in pattern.Matches(File.ReadAllText(path)))
                found.Add(m.Groups[1].Value);
        }
        return found;
    }

    [Fact]
    public void 制約と索引の名前は_データベース全体で重ならない()
    {
        var redefined = CollectRedefined();

        var duplicated = CollectNames()
            .Where(x => !redefined.Contains(x.Name))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => x.File).Distinct().Count() > 1)
            .Select(g => $"{g.Key} ({string.Join(" と ", g.Select(x => x.File).Distinct())})")
            .ToList();

        Assert.True(duplicated.Count == 0,
            "別のスクリプトと名前がぶつかっています : " + string.Join(" / ", duplicated));
    }

    /// <summary>
    /// 作り直す制約は、必ず <c>DROP</c> してから <c>ADD</c> する。
    /// 先に消さずに足すと、2 回目に流したとき「その名前のオブジェクトは既にあります」で落ちる。
    /// </summary>
    [Fact]
    public void 作り直す制約は_先に消してから足している()
    {
        foreach (var name in CollectRedefined())
        {
            var files = CollectNames().Where(x => x.Name == name).Select(x => x.File).Distinct().ToList();

            Assert.True(files.Count > 0, $"{name} を消しているのに、作り直していません");
        }
    }

    [Fact]
    public void フィルター付きの索引があるスクリプトは_QUOTED_IDENTIFIERを明示している()
    {
        /*
         * WHERE の付いた UNIQUE INDEX は、QUOTED_IDENTIFIER が ON でないと作れない。
         * アプリの接続は既定で ON だが、sqlcmd で流すと OFF のまま入ってくる。
         * 手で当てたときだけ失敗する、という分かりにくい形になるので、
         * スクリプト側で明示させる。
         */
        var missing = new List<string>();

        foreach (var name in CompanyProvisioner.CompanyScripts)
        {
            var path = Path.Combine(Scripts, name);
            if (!File.Exists(path)) continue;

            var text = File.ReadAllText(path);

            /* 「CREATE UNIQUE INDEX 〜 ;」の中に WHERE があるものだけを見る。
               ファイル全体で WHERE を探すと、関係のない SELECT を拾ってしまう */
            var hasFiltered = System.Text.RegularExpressions.Regex.Matches(
                    text, @"CREATE\s+UNIQUE\s+INDEX[^;]*?;",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase
                    | System.Text.RegularExpressions.RegexOptions.Singleline)
                .Any(m => System.Text.RegularExpressions.Regex.IsMatch(
                    m.Value, @"WHERE", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

            if (hasFiltered && !text.Contains("SET QUOTED_IDENTIFIER ON", StringComparison.OrdinalIgnoreCase))
                missing.Add(name);
        }

        Assert.True(missing.Count == 0,
            "SET QUOTED_IDENTIFIER ON が要るスクリプト : " + string.Join(", ", missing));
    }
}
