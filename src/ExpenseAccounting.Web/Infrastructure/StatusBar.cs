namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>画面下端の状態表示。WinForms 版 MainForm.UpdateStatus と同じ内容。</summary>
public static class StatusBar
{
    public static string Text(KikanSession s)
    {
        string periodText;
        try
        {
            var period = s.Master.FindPeriodByDate(DateTime.Today);
            periodText = period is null
                ? "会計期間が未登録です"
                : $"{period.DisplayName} : {(period.IsClosed ? "締め済み" : "オープン")}";
        }
        catch (Exception ex)
        {
            periodText = "会計期間を読めません : " + ex.Message;
        }

        var company = s.CurrentCompany is { } c
            ? $"{c.CompanyName}{(c.IsParent ? " (親会社)" : "")}   |   "
            : "";

        var text = $"{company}会計年度 {s.CurrentFiscalYear}年度   |   {periodText}   |   接続先 {DescribeServer(s)}";

        if (s.CurrentUser.IsAccountingStaff && EdiSchedulerService.LastMessage is { } edi)
            text += "   |   " + edi;

        return text;
    }

    private static string DescribeServer(KikanSession s)
    {
        try
        {
            var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(s.Db.ConnectionString);
            return $"{b.DataSource} / {b.InitialCatalog}";
        }
        catch
        {
            return "-";
        }
    }
}
