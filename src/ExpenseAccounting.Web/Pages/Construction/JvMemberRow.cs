namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>JV 構成員の 1 行 (_JvMember に渡す)。</summary>
public sealed record JvMemberRow(ProjectEditModel Page, string Key, ProjectEditModel.JvInput Member);
