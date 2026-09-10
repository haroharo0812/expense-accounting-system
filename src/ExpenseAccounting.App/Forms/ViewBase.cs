namespace ExpenseAccounting.App.Forms;

/// <summary>メイン画面のコンテンツ領域に表示する画面の基底。</summary>
public abstract class ViewBase : UserControl
{
    protected ViewBase(Session session)
    {
        Session = session;
        Dock = DockStyle.Fill;
        BackColor = Ui.Surface;
        Padding = new Padding(20, 16, 20, 16);
        Font = Ui.FontBase;
    }

    protected Session Session { get; }

    /// <summary>画面を開いたとき・再表示したときに呼ばれる。</summary>
    public virtual void ReloadData() { }

    /// <summary>他の画面へ切り替える要求。MainForm が購読する。</summary>
    public event Action<string>? NavigateRequested;

    protected void RequestNavigate(string viewKey) => NavigateRequested?.Invoke(viewKey);

    /// <summary>業務例外はメッセージのみ、想定外は詳細付きで表示する。</summary>
    protected void Run(Action action)
    {
        try
        {
            Ui.Busy(this, action);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>実行して成功したら true。</summary>
    protected bool TryRun(Action action)
    {
        try
        {
            Ui.Busy(this, action);
            return true;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return false;
        }
    }
}
