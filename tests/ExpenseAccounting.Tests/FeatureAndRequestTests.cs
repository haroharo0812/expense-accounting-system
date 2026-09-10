using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class FeatureVisibilityTests
{
    private static Feature Accounting => new()
    {
        FeatureKey = "acc.journal",
        FeatureName = "仕訳一覧・入力",
        CategoryName = "会計",
        DefaultRoles = "ACCOUNTING,ADMIN",
    };

    private static Feature Everyone => new()
    {
        FeatureKey = "expense.list",
        FeatureName = "経費申請一覧",
        CategoryName = "経費精算",
        DefaultRoles = "EMPLOYEE,MANAGER,ACCOUNTING,EXECUTIVE,ADMIN",
    };

    [Theory]
    [InlineData(Codes.RoleAccounting, true)]
    [InlineData(Codes.RoleAdmin, true)]
    [InlineData(Codes.RoleEmployee, false)]
    [InlineData(Codes.RoleManager, false)]
    [InlineData(Codes.RoleExecutive, false)]
    public void ロール既定の表示可否を判定する(string role, bool expected)
    {
        Assert.Equal(expected, Accounting.IsDefaultVisibleFor(role));
    }

    [Fact]
    public void 全ロールに公開された機能はどのロールでも表示される()
    {
        foreach (var role in new[] { Codes.RoleEmployee, Codes.RoleManager, Codes.RoleAccounting, Codes.RoleExecutive, Codes.RoleAdmin })
            Assert.True(Everyone.IsDefaultVisibleFor(role));
    }

    [Fact]
    public void ロール一覧は空白を除いて解釈される()
    {
        var f = new Feature { DefaultRoles = " EMPLOYEE , ADMIN ,, " };
        Assert.Equal(new[] { "EMPLOYEE", "ADMIN" }, f.Roles);
    }

    [Fact]
    public void 個別設定がなければロール既定に従う()
    {
        var v = new FeatureVisibility { Feature = Accounting, DefaultVisible = true, Override = null };
        Assert.True(v.Effective);
        Assert.Equal("(既定)", v.OverrideName);
        Assert.False(v.IsBeyondRole);
    }

    [Fact]
    public void 個別設定はロール既定より優先される()
    {
        var hidden = new FeatureVisibility { Feature = Everyone, DefaultVisible = true, Override = false };
        Assert.False(hidden.Effective);
        Assert.Equal("非表示", hidden.OverrideName);

        var shown = new FeatureVisibility { Feature = Accounting, DefaultVisible = false, Override = true };
        Assert.True(shown.Effective);
        Assert.Equal("表示", shown.OverrideName);
    }

    [Fact]
    public void ロールが許可していない機能の表示指定を検出できる()
    {
        var beyond = new FeatureVisibility { Feature = Accounting, DefaultVisible = false, Override = true };
        Assert.True(beyond.IsBeyondRole);

        var normal = new FeatureVisibility { Feature = Accounting, DefaultVisible = true, Override = true };
        Assert.False(normal.IsBeyondRole);
    }
}

public class ApprovalRouteTests
{
    private static User Employee => new() { UserId = 2, RoleCode = Codes.RoleEmployee };
    private static User Manager => new() { UserId = 3, RoleCode = Codes.RoleManager };
    private static User Accounting => new() { UserId = 7, RoleCode = Codes.RoleAccounting };
    private static User Admin => new() { UserId = 1, RoleCode = Codes.RoleAdmin };

    [Fact]
    public void 指名された利用者は承認できる()
    {
        Assert.True(ApprovalRouteBuilder.CanAct(Manager, Codes.ApproverDeptManager, null, 3));
        Assert.False(ApprovalRouteBuilder.CanAct(Employee, Codes.ApproverDeptManager, null, 3));
    }

    [Fact]
    public void ロール指定のステップは同じロールの利用者が承認できる()
    {
        Assert.True(ApprovalRouteBuilder.CanAct(Accounting, Codes.ApproverRole, Codes.RoleAccounting, null));
        Assert.False(ApprovalRouteBuilder.CanAct(Manager, Codes.ApproverRole, Codes.RoleAccounting, null));
    }

    [Fact]
    public void 管理者は代行して承認できる()
    {
        Assert.True(ApprovalRouteBuilder.CanAct(Admin, Codes.ApproverDeptManager, null, 3));
        Assert.True(ApprovalRouteBuilder.CanAct(Admin, Codes.ApproverRole, Codes.RoleExecutive, null));
    }
}

public class RequestTypeTests
{
    [Fact]
    public void 選択肢は縦棒で区切って解釈される()
    {
        var f = new RequestField { Choices = "年次有給休暇|特別休暇|欠勤" };
        Assert.Equal(new[] { "年次有給休暇", "特別休暇", "欠勤" }, f.ChoiceList);
    }

    [Fact]
    public void 選択肢が未設定なら空になる()
    {
        Assert.Empty(new RequestField().ChoiceList);
        Assert.Empty(new RequestField { Choices = "   " }.ChoiceList);
    }

    [Fact]
    public void 見出しは未設定時に既定の文言になる()
    {
        var t = new RequestType();
        Assert.Equal("金額", t.AmountCaption);
        Assert.Equal("内容", t.BodyCaption);

        var ringi = new RequestType { AmountLabel = "稟議金額", BodyLabel = "稟議事項" };
        Assert.Equal("稟議金額", ringi.AmountCaption);
        Assert.Equal("稟議事項", ringi.BodyCaption);
    }

    [Fact]
    public void 汎用申請も下書きと差戻しのみ編集できる()
    {
        Assert.True(new GeneralRequest { Status = Codes.ReqDraft }.IsEditable);
        Assert.True(new GeneralRequest { Status = Codes.ReqReturned }.IsEditable);
        Assert.False(new GeneralRequest { Status = Codes.ReqPending }.IsEditable);
        Assert.False(new GeneralRequest { Status = Codes.ReqApproved }.IsEditable);
    }

    [Fact]
    public void 承認済みと却下と取下げはワークフロー終了とみなす()
    {
        Assert.True(new GeneralRequest { Status = Codes.ReqApproved }.IsClosed);
        Assert.True(new GeneralRequest { Status = Codes.ReqRejected }.IsClosed);
        Assert.True(new GeneralRequest { Status = Codes.ReqCanceled }.IsClosed);
        Assert.False(new GeneralRequest { Status = Codes.ReqPending }.IsClosed);
    }
}

public class EvidenceTests
{
    [Fact]
    public void 保管フォルダはシステムフォルダでなければロックできる()
    {
        var dir = Path.Combine(Path.GetTempPath(), "evidence_lock_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(EvidenceService.ValidateLockTarget(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void 存在しないフォルダはロックできない()
    {
        var dir = Path.Combine(Path.GetTempPath(), "no_such_" + Guid.NewGuid().ToString("N"));
        Assert.NotNull(EvidenceService.ValidateLockTarget(dir));
    }

    [Fact]
    public void 空のパスはロックできない()
    {
        Assert.NotNull(EvidenceService.ValidateLockTarget(""));
        Assert.NotNull(EvidenceService.ValidateLockTarget("   "));
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.UserProfile)]
    [InlineData(Environment.SpecialFolder.Desktop)]
    [InlineData(Environment.SpecialFolder.MyDocuments)]
    [InlineData(Environment.SpecialFolder.Windows)]
    public void 個人やシステムの標準フォルダはロックできない(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);
        Skip.If(string.IsNullOrEmpty(path) || !Directory.Exists(path), "対象フォルダが存在しません。");

        var error = EvidenceService.ValidateLockTarget(path);
        Assert.NotNull(error);
    }

    [Fact]
    public void ドライブ直下はロックできない()
    {
        var root = Path.GetPathRoot(Environment.CurrentDirectory);
        Skip.If(string.IsNullOrEmpty(root), "ドライブを特定できません。");
        Assert.NotNull(EvidenceService.ValidateLockTarget(root!));
    }

    [Fact]
    public void 同じ内容のファイルは同じハッシュになる()
    {
        var a = Path.GetTempFileName();
        var b = Path.GetTempFileName();
        try
        {
            File.WriteAllText(a, "領収書 1,580円");
            File.WriteAllText(b, "領収書 1,580円");
            Assert.Equal(EvidenceService.ComputeSha256(a), EvidenceService.ComputeSha256(b));

            File.WriteAllText(b, "領収書 1,590円");
            Assert.NotEqual(EvidenceService.ComputeSha256(a), EvidenceService.ComputeSha256(b));
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void ファイルサイズの表示を単位付きで整形する()
    {
        Assert.Equal("512 B", new Evidence { FileSize = 512 }.SizeText);
        Assert.Equal("1.5 KB", new Evidence { FileSize = 1536 }.SizeText);
        Assert.Equal("2.5 MB", new Evidence { FileSize = 1024 * 1024 * 5 / 2 }.SizeText);
    }

    [Fact]
    public void 登録方法の表示名を返す()
    {
        Assert.Equal("保管フォルダへ取込", new Evidence { StorageMode = EvidenceStorage.Copy }.StorageModeName);
        Assert.Equal("元の場所を参照", new Evidence { StorageMode = EvidenceStorage.Link }.StorageModeName);
    }
}
