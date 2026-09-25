using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.General;

/// <summary>
/// 申請種別 (稟議・購買・出張・押印・休暇など) を選ぶ画面 (WinForms 版 RequestTypePickerForm)。
/// 種別を選んで [この種別で作成] を押すと、/General/Edit?type=… の入力画面へ進む。
/// </summary>
[Feature(Codes.Features.GeneralNew, Codes.Features.GeneralList)]
public sealed class NewModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>最初に選んでおく種別。</summary>
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }

    /// <summary>選べる種別と、右側に出す説明 (入力項目・承認ルート)。</summary>
    public List<(RequestType Type, string RouteText)> Items { get; } = new();

    public string? LoadError { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/General" : ReturnUrl;

    public void OnGet()
    {
        List<RequestType> types;
        try
        {
            types = S.General.ListTypes(activeOnly: true, withFields: true);
        }
        catch (Exception ex)
        {
            LoadError = Describe(ex);
            return;
        }

        foreach (var t in types) Items.Add((t, RouteText(t)));
        if (string.IsNullOrEmpty(Type) || Items.All(i => i.Type.RequestTypeCode != Type))
            Type = Items.FirstOrDefault().Type?.RequestTypeCode;
    }

    /// <summary>入力項目と承認ルートの説明 (WinForms 版 ShowDetail と同じ文面)。</summary>
    private string RouteText(RequestType t)
    {
        try
        {
            var rules = S.Master.ListApprovalRules(activeOnly: true, ruleGroup: t.RuleGroup);

            var lines = rules
                .GroupBy(r => new { r.RuleName, r.MinAmount, r.MaxAmount })
                .OrderBy(g => g.Key.MinAmount)
                .Select(g =>
                {
                    var steps = string.Join(" → ", g.OrderBy(r => r.StepNo).Select(r => r.StepName));
                    return $"・{g.Key.RuleName}\n　　{steps}";
                });

            var fields = t.Fields.Count == 0
                ? "(追加入力項目なし)"
                : string.Join("、", t.Fields.OrderBy(f => f.DisplayOrder).Select(f => f.FieldName + (f.IsRequired ? "*" : "")));

            return $"入力項目 : {fields}\n\n承認ルート\n{string.Join("\n", lines)}";
        }
        catch (Exception ex)
        {
            return "承認ルートを取得できませんでした : " + ex.Message;
        }
    }
}
