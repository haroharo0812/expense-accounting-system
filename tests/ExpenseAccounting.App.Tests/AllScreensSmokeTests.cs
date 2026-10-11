using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Navigation;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// 全画面の通し確認。メイン画面と同じ MainForm.CreateView で、利用者に見える機能の画面をすべて開き
/// (ReloadData まで)、例外・エラーが出ないことと撮影できることを確かめる。
/// 通常の大きさ (1440×860) と、メイン画面が最小 (1180×720) のときの大きさ (890×610) の両方。
/// </summary>
public class AllScreensSmokeTests
{
    private static readonly HashSet<string> DialogKeys = new()
    {
        Codes.Features.ExpenseNew, Codes.Features.GeneralNew, Codes.Features.AccVoucher,
    };

    private static List<string> OpenAll(string loginId, bool minimum)
    {
        var s = UiHarness.Session(loginId);
        var keys = new List<string> { MenuLayout.HomeKey };
        keys.AddRange(s.VisibleFeatures);
        var failures = new List<string>();
        var opened = 0;
        foreach (var key in keys.Distinct())
        {
            if (DialogKeys.Contains(key)) continue;
            var exists = UiHarness.OnSta(() => { using var v = MainForm.CreateView(s, key); return v is not null; });
            if (!exists) { failures.Add($"{key} : 画面がありません"); continue; }
            var name = minimum ? $"最小_{loginId}_{key}" : $"全画面_{loginId}_{key}";
            var errors = minimum
                ? UiHarness.OpenView(s, () => MainForm.CreateView(s, key)!, name, UiHarness.MinViewWidth, UiHarness.MinViewHeight)
                : UiHarness.OpenView(s, () => MainForm.CreateView(s, key)!, name);
            opened++;
            failures.AddRange(errors.Select(e => $"{key} : {e}"));
        }
        Assert.True(opened > 0);
        return failures;
    }

    [Fact] public void 管理者で全画面を開ける() => Assert.Empty(OpenAll("admin", false));
    [Fact] public void 管理者で全画面を最小の大きさで開ける() => Assert.Empty(OpenAll("admin", true));
    [Fact] public void 経理担当で見える画面を開ける() => Assert.Empty(OpenAll("keiri", false));
    [Fact] public void 一般社員で見える画面を開ける() => Assert.Empty(OpenAll("yamada", false));
    [Fact] public void 部門長で見える画面を開ける() => Assert.Empty(OpenAll("suzuki", false));
}
