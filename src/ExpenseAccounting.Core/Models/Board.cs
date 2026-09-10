namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 掲示。全社・部門・ロール・個人を宛先にした社内のお知らせ。
/// 宛先は複数付けられ、そのいずれかに当てはまる利用者へ届く。
/// </summary>
public sealed class Bulletin
{
    public int BulletinId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Category { get; set; } = Codes.BoardNotice;
    public string Importance { get; set; } = Codes.ImpNormal;
    public DateTime PublishFrom { get; set; } = DateTime.Today;
    public DateTime? PublishTo { get; set; }
    public bool IsPinned { get; set; }

    /// <summary>既読の確認を求める掲示か (規程の周知など)。</summary>
    public bool RequiresAck { get; set; }

    public string Status { get; set; } = Codes.BoardDraft;
    public DateTime? PublishedAt { get; set; }
    public int? PublishedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<BulletinTarget> Targets { get; set; } = new();

    /// <summary>この掲示を読んだか (一覧を引いた利用者から見て)。</summary>
    public bool IsRead { get; set; }

    /// <summary>宛先に含まれる利用者の数 (既読率の分母)。</summary>
    public int TargetUserCount { get; set; }

    /// <summary>既読の人数。</summary>
    public int ReadCount { get; set; }

    public string CategoryName => Codes.BoardCategoryName(Category);
    public string ImportanceName => Codes.ImportanceName(Importance);
    public string StatusName => Codes.BoardStatusName(Status);

    public bool IsPublished => Status == Codes.BoardPublished;
    public bool IsEditable => Status is Codes.BoardDraft or Codes.BoardPublished;

    /// <summary>掲載期間の内側か。</summary>
    public bool IsInPeriod =>
        PublishFrom.Date <= DateTime.Today && (PublishTo is null || PublishTo.Value.Date >= DateTime.Today);

    /// <summary>いま一覧に出すべき掲示か。</summary>
    public bool IsVisibleNow => IsPublished && IsInPeriod;

    /// <summary>宛先の説明 (「全社」「営業部, 工事部」など)。</summary>
    public string TargetText =>
        Targets.Count == 0 ? "(宛先なし)" : string.Join(", ", Targets.Select(t => t.DisplayName));

    /// <summary>既読率 (%)。</summary>
    public decimal ReadRate =>
        TargetUserCount == 0 ? 0m
        : Math.Round(ReadCount * 100m / TargetUserCount, 1, MidpointRounding.AwayFromZero);

    public string PeriodText =>
        PublishTo is null ? $"{PublishFrom:yyyy/MM/dd} 〜" : $"{PublishFrom:yyyy/MM/dd} 〜 {PublishTo:yyyy/MM/dd}";
}

/// <summary>掲示の宛先。</summary>
public sealed class BulletinTarget
{
    public int BulletinTargetId { get; set; }
    public int BulletinId { get; set; }
    public string TargetType { get; set; } = Codes.TargetAll;
    public string? TargetKey { get; set; }

    /// <summary>表示用の名称 (部門名・ロール名・利用者名)。</summary>
    public string? TargetName { get; set; }

    public string TypeName => Codes.TargetTypeName(TargetType);

    public string DisplayName => TargetType switch
    {
        Codes.TargetAll => "全社",
        _ => TargetName ?? $"{TypeName} {TargetKey}",
    };

    public override string ToString() => DisplayName;
}

/// <summary>掲示板の検索条件。</summary>
public sealed class BulletinFilter
{
    public string? Category { get; set; }
    public string? Importance { get; set; }
    public string? Status { get; set; }
    public string? Keyword { get; set; }

    /// <summary>自分宛てのものだけに絞る。</summary>
    public bool MineOnly { get; set; } = true;

    /// <summary>未読だけに絞る。</summary>
    public bool UnreadOnly { get; set; }

    /// <summary>掲載期間を過ぎたものも含める。</summary>
    public bool IncludeExpired { get; set; }
}

/// <summary>
/// 作業依頼。「誰に何をいつまでに」を登録し、担当者が進捗を更新していく。
/// 承認をもらう申請とは別に、日々の作業を割り当てて追いかけるために使う。
/// </summary>
public sealed class WorkTask
{
    public int TaskId { get; set; }
    public string TaskNo { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string TaskType { get; set; } = "REQUEST";
    public string Priority { get; set; } = Codes.PrioNormal;
    public string Status { get; set; } = Codes.WorkNew;
    public int ProgressRate { get; set; }

    public int RequesterUserId { get; set; }
    public string? RequesterName { get; set; }
    public int? AssigneeUserId { get; set; }
    public string? AssigneeName { get; set; }
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }
    public int? ParentTaskId { get; set; }
    public string? ParentTaskNo { get; set; }

    public DateTime? StartDate { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? DoneDate { get; set; }
    public decimal EstimatedHours { get; set; }
    public decimal ActualHours { get; set; }

    public string? RelatedType { get; set; }
    public int? RelatedId { get; set; }
    public string? RelatedName { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<TaskComment> Comments { get; set; } = new();
    public List<int> Watchers { get; set; } = new();

    public string StatusName => Codes.WorkTaskStatusName(Status);
    public string PriorityName => Codes.PriorityName(Priority);

    /// <summary>まだ終わっていない作業か。</summary>
    public bool IsOpen => Status is not (Codes.WorkDone or Codes.WorkClosed or Codes.WorkCanceled);

    /// <summary>編集できる状態か。</summary>
    public bool IsEditable => Status != Codes.WorkCanceled;

    /// <summary>期限を過ぎているか (終わっていないものだけ)。</summary>
    public bool IsOverdue => IsOpen && DueDate is { } d && d.Date < DateTime.Today;

    /// <summary>期限まであと何日か。過ぎていれば負。</summary>
    public int? DaysToDue => DueDate is { } d ? (int)(d.Date - DateTime.Today).TotalDays : null;

    /// <summary>見積時間に対する実績の割合 (%)。</summary>
    public decimal HourRate =>
        EstimatedHours == 0m ? 0m
        : Math.Round(ActualHours * 100m / EstimatedHours, 1, MidpointRounding.AwayFromZero);

    /// <summary>見積時間を超えているか。</summary>
    public bool IsOverEstimate => EstimatedHours > 0m && ActualHours > EstimatedHours;

    public string DueText => DueDate is null ? "" : DueDate.Value.ToString("yyyy/MM/dd");

    public override string ToString() => $"{TaskNo} {Title}";
}

/// <summary>作業依頼の対応履歴。コメントと、状態・進捗・担当者の変更を 1 本の時系列で残す。</summary>
public sealed class TaskComment
{
    public int TaskCommentId { get; set; }
    public int TaskId { get; set; }
    public string? Comment { get; set; }
    public string? StatusBefore { get; set; }
    public string? StatusAfter { get; set; }
    public int? ProgressBefore { get; set; }
    public int? ProgressAfter { get; set; }
    public int? AssigneeBefore { get; set; }
    public string? AssigneeBeforeName { get; set; }
    public int? AssigneeAfter { get; set; }
    public string? AssigneeAfterName { get; set; }
    public decimal SpentHours { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }

    /// <summary>この履歴が表す変更の説明。コメントだけなら空。</summary>
    public string ChangeText
    {
        get
        {
            var parts = new List<string>();

            if (StatusBefore is not null && StatusAfter is not null && StatusBefore != StatusAfter)
            {
                parts.Add($"状態 {Codes.WorkTaskStatusName(StatusBefore)} → {Codes.WorkTaskStatusName(StatusAfter)}");
            }

            if (ProgressBefore is { } pb && ProgressAfter is { } pa && pb != pa)
                parts.Add($"進捗 {pb}% → {pa}%");

            if (AssigneeBefore != AssigneeAfter)
            {
                parts.Add($"担当 {AssigneeBeforeName ?? "(未割当)"} → {AssigneeAfterName ?? "(未割当)"}");
            }

            if (SpentHours > 0m) parts.Add($"作業時間 +{SpentHours:0.##}h");

            return string.Join(" / ", parts);
        }
    }

    public bool HasChange => ChangeText.Length > 0;
}

/// <summary>作業依頼の検索条件。</summary>
public sealed class TaskFilter
{
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public int? AssigneeUserId { get; set; }
    public int? RequesterUserId { get; set; }
    public string? DeptCode { get; set; }
    public string? Keyword { get; set; }
    public string? RelatedType { get; set; }
    public int? RelatedId { get; set; }

    /// <summary>終わっていないものだけに絞る。</summary>
    public bool OpenOnly { get; set; } = true;

    /// <summary>期限を過ぎたものだけに絞る。</summary>
    public bool OverdueOnly { get; set; }
}
