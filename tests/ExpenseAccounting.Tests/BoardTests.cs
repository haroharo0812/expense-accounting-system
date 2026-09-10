using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

public class BulletinModelTests
{
    private static Bulletin Bulletin(DateTime from, DateTime? to, string status) => new()
    {
        Title = "お知らせ", Body = "本文", PublishFrom = from, PublishTo = to, Status = status,
    };

    [Fact]
    public void 掲載中で期間内のものだけ一覧に出す()
    {
        var now = Bulletin(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(7), Codes.BoardPublished);
        var future = Bulletin(DateTime.Today.AddDays(1), null, Codes.BoardPublished);
        var past = Bulletin(DateTime.Today.AddDays(-10), DateTime.Today.AddDays(-1), Codes.BoardPublished);
        var draft = Bulletin(DateTime.Today, null, Codes.BoardDraft);

        Assert.True(now.IsVisibleNow);
        Assert.False(future.IsVisibleNow);   // 開始前
        Assert.False(past.IsVisibleNow);     // 終了後
        Assert.False(draft.IsVisibleNow);    // 下書き
    }

    [Fact]
    public void 期限なしの掲示はずっと期間内になる()
    {
        var b = Bulletin(DateTime.Today.AddYears(-1), null, Codes.BoardPublished);

        Assert.True(b.IsInPeriod);
        Assert.Equal($"{DateTime.Today.AddYears(-1):yyyy/MM/dd} 〜", b.PeriodText);
    }

    [Fact]
    public void 宛先の説明を組み立てる()
    {
        var b = Bulletin(DateTime.Today, null, Codes.BoardPublished);
        b.Targets.Add(new BulletinTarget { TargetType = Codes.TargetDept, TargetKey = "D200", TargetName = "工事部" });
        b.Targets.Add(new BulletinTarget { TargetType = Codes.TargetDept, TargetKey = "D300", TargetName = "技術部" });

        Assert.Equal("工事部, 技術部", b.TargetText);
    }

    [Fact]
    public void 全社あては宛先名を全社と表示する()
    {
        var t = new BulletinTarget { TargetType = Codes.TargetAll };

        Assert.Equal("全社", t.DisplayName);
        Assert.Equal("全社", Codes.TargetTypeName(Codes.TargetAll));
    }

    [Fact]
    public void 宛先がなければその旨を表示する()
    {
        Assert.Equal("(宛先なし)", Bulletin(DateTime.Today, null, Codes.BoardDraft).TargetText);
    }

    [Fact]
    public void 既読率を求める()
    {
        var b = Bulletin(DateTime.Today, null, Codes.BoardPublished);
        b.TargetUserCount = 9;
        b.ReadCount = 3;

        Assert.Equal(33.3m, b.ReadRate);
    }

    [Fact]
    public void 宛先が0人なら既読率は0にする()
    {
        var b = Bulletin(DateTime.Today, null, Codes.BoardPublished);
        Assert.Equal(0m, b.ReadRate);
    }

    [Fact]
    public void 掲載終了した掲示は編集できない()
    {
        Assert.True(Bulletin(DateTime.Today, null, Codes.BoardDraft).IsEditable);
        Assert.True(Bulletin(DateTime.Today, null, Codes.BoardPublished).IsEditable);
        Assert.False(Bulletin(DateTime.Today, null, Codes.BoardClosed).IsEditable);
    }

    [Fact]
    public void 分類と重要度の表示名を返す()
    {
        Assert.Equal("お知らせ", Codes.BoardCategoryName(Codes.BoardNotice));
        Assert.Equal("規程・通達", Codes.BoardCategoryName(Codes.BoardRule));
        Assert.Equal("緊急", Codes.ImportanceName(Codes.ImpUrgent));
        Assert.Equal("掲載中", Codes.BoardStatusName(Codes.BoardPublished));
    }
}

public class WorkTaskModelTests
{
    private static WorkTask Task(string status, DateTime? due = null) => new()
    {
        TaskNo = "TSK-202609-0001", Title = "作業", Status = status, DueDate = due,
    };

    [Fact]
    public void 完了や取消は未完了に数えない()
    {
        Assert.True(Task(Codes.WorkNew).IsOpen);
        Assert.True(Task(Codes.WorkAssigned).IsOpen);
        Assert.True(Task(Codes.WorkInProgress).IsOpen);
        Assert.True(Task(Codes.WorkReview).IsOpen);
        Assert.False(Task(Codes.WorkDone).IsOpen);
        Assert.False(Task(Codes.WorkClosed).IsOpen);
        Assert.False(Task(Codes.WorkCanceled).IsOpen);
    }

    [Fact]
    public void 未完了で期限を過ぎたものだけ超過とする()
    {
        Assert.True(Task(Codes.WorkInProgress, DateTime.Today.AddDays(-1)).IsOverdue);
        Assert.False(Task(Codes.WorkInProgress, DateTime.Today).IsOverdue);
        Assert.False(Task(Codes.WorkDone, DateTime.Today.AddDays(-1)).IsOverdue);   // 終わっていれば超過ではない
        Assert.False(Task(Codes.WorkInProgress).IsOverdue);                         // 期限なし
    }

    [Fact]
    public void 期限までの日数を求める()
    {
        Assert.Equal(3, Task(Codes.WorkNew, DateTime.Today.AddDays(3)).DaysToDue);
        Assert.Equal(-2, Task(Codes.WorkNew, DateTime.Today.AddDays(-2)).DaysToDue);
        Assert.Null(Task(Codes.WorkNew).DaysToDue);
    }

    [Fact]
    public void 見積に対する実績の割合を求める()
    {
        var t = Task(Codes.WorkInProgress);
        t.EstimatedHours = 8m;
        t.ActualHours = 10m;

        Assert.Equal(125m, t.HourRate);
        Assert.True(t.IsOverEstimate);
    }

    [Fact]
    public void 見積が0なら割合は0で超過ともしない()
    {
        var t = Task(Codes.WorkInProgress);
        t.ActualHours = 5m;

        Assert.Equal(0m, t.HourRate);
        Assert.False(t.IsOverEstimate);
    }

    [Fact]
    public void 取消した作業依頼は編集できない()
    {
        Assert.True(Task(Codes.WorkInProgress).IsEditable);
        Assert.False(Task(Codes.WorkCanceled).IsEditable);
    }

    [Fact]
    public void 状態と優先度の表示名を返す()
    {
        Assert.Equal("新規", Codes.WorkTaskStatusName(Codes.WorkNew));
        Assert.Equal("対応中", Codes.WorkTaskStatusName(Codes.WorkInProgress));
        Assert.Equal("確認待ち", Codes.WorkTaskStatusName(Codes.WorkReview));
        Assert.Equal("緊急", Codes.PriorityName(Codes.PrioUrgent));
        Assert.Equal("低", Codes.PriorityName(Codes.PrioLow));
    }
}

public class TaskCommentTests
{
    [Fact]
    public void 状態と進捗の変更を説明にする()
    {
        var c = new TaskComment
        {
            StatusBefore = Codes.WorkAssigned,
            StatusAfter = Codes.WorkInProgress,
            ProgressBefore = 0,
            ProgressAfter = 40,
            SpentHours = 3m,
        };

        Assert.True(c.HasChange);
        Assert.Contains("状態 担当割当 → 対応中", c.ChangeText);
        Assert.Contains("進捗 0% → 40%", c.ChangeText);
        Assert.Contains("作業時間 +3h", c.ChangeText);
    }

    [Fact]
    public void 担当者の変更を説明にする()
    {
        var c = new TaskComment
        {
            AssigneeBefore = null,
            AssigneeAfter = 2,
            AssigneeAfterName = "山田 一郎",
        };

        Assert.Contains("担当 (未割当) → 山田 一郎", c.ChangeText);
    }

    [Fact]
    public void 変更がなければコメントだけとして扱う()
    {
        var c = new TaskComment { Comment = "確認しました。" };

        Assert.False(c.HasChange);
        Assert.Equal("", c.ChangeText);
    }

    [Fact]
    public void 同じ値への更新は変更として扱わない()
    {
        var c = new TaskComment
        {
            StatusBefore = Codes.WorkInProgress,
            StatusAfter = Codes.WorkInProgress,
            ProgressBefore = 40,
            ProgressAfter = 40,
            AssigneeBefore = 2,
            AssigneeAfter = 2,
        };

        Assert.False(c.HasChange);
    }
}
