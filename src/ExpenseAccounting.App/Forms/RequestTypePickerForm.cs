using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>申請種別 (稟議・購買・出張・押印・休暇など) を選ぶダイアログ。</summary>
public sealed class RequestTypePickerForm : Form
{
    private readonly ListBox _list = new()
    {
        Font = Ui.FontBase,
        BorderStyle = BorderStyle.FixedSingle,
        IntegralHeight = false,
        ItemHeight = 26,
    };
    private readonly Label _description = new()
    {
        Font = Ui.FontSub,
        ForeColor = Ui.TextMain,
        AutoSize = false,
        BackColor = Ui.PrimaryLight,
        Padding = new Padding(12, 10, 12, 10),
    };
    private readonly Label _route = new()
    {
        Font = Ui.FontSub,
        ForeColor = Ui.TextSub,
        AutoSize = false,
    };

    private readonly Session _session;

    public RequestType? SelectedType => _list.SelectedItem as RequestType;

    public RequestTypePickerForm(Session session)
    {
        _session = session;

        Text = "申請種別の選択";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(660, 420);

        var head = Ui.Heading("申請種別の選択");
        head.Location = new Point(20, 16);
        Controls.Add(head);

        var hint = new Label
        {
            Text = "作成する申請の種類を選んでください。種類ごとに入力項目と承認ルートが決まっています。",
            Font = Ui.FontSub,
            ForeColor = Ui.TextSub,
            AutoSize = false,
            Width = 620,
            Height = 20,
            Location = new Point(20, 50),
        };
        Controls.Add(hint);

        _list.SetBounds(20, 78, 260, 250);
        _list.DisplayMember = nameof(RequestType.TypeName);
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.DoubleClick += (_, _) => Commit();
        Controls.Add(_list);

        _description.SetBounds(296, 78, 344, 140);
        Controls.Add(_description);

        _route.SetBounds(296, 228, 344, 100);
        Controls.Add(_route);

        var ok = Ui.PrimaryButton("この種別で作成", 140);
        ok.Location = new Point(378, 348);
        ok.Click += (_, _) => Commit();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(528, 348);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;

        LoadTypes();
    }

    private void LoadTypes()
    {
        try
        {
            foreach (var t in _session.General.ListTypes(activeOnly: true, withFields: true))
                _list.Items.Add(t);

            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            else _description.Text = "利用できる申請種別が登録されていません。マスタ保守で登録してください。";
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void ShowDetail()
    {
        if (SelectedType is not { } t)
        {
            _description.Text = "";
            _route.Text = "";
            return;
        }

        _description.Text = t.Description ?? "";

        try
        {
            var rules = _session.Master.ListApprovalRules(activeOnly: true, ruleGroup: t.RuleGroup);
            var users = _session.Master.ListUsers(activeOnly: false).ToDictionary(u => u.UserId);

            var lines = rules
                .GroupBy(r => new { r.RuleName, r.MinAmount, r.MaxAmount })
                .OrderBy(g => g.Key.MinAmount)
                .Select(g =>
                {
                    var steps = string.Join(" → ", g.OrderBy(r => r.StepNo).Select(r => r.StepName));
                    return $"・{g.Key.RuleName}\r\n　　{steps}";
                });

            var fields = t.Fields.Count == 0
                ? "(追加入力項目なし)"
                : string.Join("、", t.Fields.OrderBy(f => f.DisplayOrder).Select(f => f.FieldName + (f.IsRequired ? "*" : "")));

            _route.Text =
                $"入力項目 : {fields}\r\n\r\n承認ルート\r\n{string.Join("\r\n", lines)}";
        }
        catch (Exception ex)
        {
            _route.Text = "承認ルートを取得できませんでした : " + ex.Message;
        }
    }

    private void Commit()
    {
        if (SelectedType is null)
        {
            Ui.Warn(this, "申請種別を選択してください。");
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
