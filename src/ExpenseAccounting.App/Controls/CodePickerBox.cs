using System.ComponentModel;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Controls;

/// <summary>コード付きマスタの1件を表す、候補表示用の項目。</summary>
public sealed class CodeItem
{
    public CodeItem(string code, string name, string? kana = null)
    {
        Code = code;
        Name = name;
        Kana = kana;
    }

    public string Code { get; }
    public string Name { get; }
    public string? Kana { get; }

    public string Display => $"{Code}  {Name}";

    public override string ToString() => Display;

    public static CodeItem From(Account a) => new(a.AccountCode, a.AccountName, a.AccountKana);
    public static CodeItem From(Department d) => new(d.DeptCode, d.DeptName);
    public static CodeItem From(Partner p) => new(p.PartnerCode, p.PartnerName, p.PartnerKana);
    public static CodeItem From(TaxClass t) => new(t.TaxCode, t.TaxName);
    public static CodeItem From(ExpenseCategory c) => new(c.CategoryCode, c.CategoryName);
}

/// <summary>
/// コードの直接入力と候補表示を組み合わせた選択コントロール。
///
/// ・コードを入力すると前方一致で確定する (例: 6210 → 旅費交通費)
/// ・名称・カナの一部を入力すると候補リストを表示する
/// ・▼ ボタンまたは Alt+↓ で全件のプルダウンを表示する
/// ・Enter / Tab で確定、Esc で取消
/// </summary>
public sealed class CodePickerBox : UserControl
{
    private readonly TextBox _input = new()
    {
        BorderStyle = BorderStyle.None,
        Font = Ui.FontBase,
    };
    private readonly Label _name = new()
    {
        Font = Ui.FontSub,
        ForeColor = Ui.TextSub,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true,
    };
    private readonly Button _drop = new()
    {
        Text = "▼",
        FlatStyle = FlatStyle.Flat,
        Font = new Font("Yu Gothic UI", 7f),
        TabStop = false,
        BackColor = Color.White,
        ForeColor = Ui.TextSub,
    };

    private readonly ListBox _list = new()
    {
        BorderStyle = BorderStyle.None,
        Font = Ui.FontBase,
        IntegralHeight = false,
    };
    private readonly ToolStripDropDown _popup;
    private readonly ToolStripControlHost _host;

    private List<CodeItem> _source = new();
    private CodeItem? _selected;
    private bool _suppress;

    private const int MaxNameWidth = 130;
    private const int MinCodeWidth = 40;
    private const int MaxCandidates = 200;

    private readonly ToolTip _tip = new() { AutoPopDelay = 8000, InitialDelay = 400 };

    public CodePickerBox()
    {
        Height = 24;
        Width = 200;
        BackColor = Color.White;
        Padding = new Padding(1);

        _host = new ToolStripControlHost(_list) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
        _popup = new ToolStripDropDown
        {
            Padding = Padding.Empty,
            AutoSize = false,
            DropShadowEnabled = true,
        };
        _popup.Items.Add(_host);

        Controls.Add(_input);
        Controls.Add(_name);
        Controls.Add(_drop);

        _input.TextChanged += (_, _) => OnInputChanged();
        _input.KeyDown += OnInputKeyDown;
        _input.Enter += (_, _) => { _input.SelectAll(); Invalidate(); };
        _input.Leave += (_, _) => { ResolveOnLeave(); Invalidate(); };

        _drop.Click += (_, _) => ShowPopup(_source);
        _list.Click += (_, _) => CommitFromList();
        _list.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { CommitFromList(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) { _popup.Close(); _input.Focus(); e.Handled = true; }
        };

        Resize += (_, _) => Layout_();
        Layout_();
    }

    /*================================================================
     * 公開プロパティ
     *==============================================================*/

    /// <summary>候補の一覧。</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<CodeItem> Source => _source;

    /// <summary>選択されている項目。未選択なら null。</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CodeItem? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            _suppress = true;
            _input.Text = value?.Code ?? "";
            _suppress = false;
            _name.Text = value?.Name ?? "";
            _tip.SetToolTip(_input, value?.Display ?? "");
            _tip.SetToolTip(_name, value?.Display ?? "");
            Invalidate();
        }
    }

    /// <summary>選択されているコード。</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedCode => _selected?.Code;

    /// <summary>空欄を許可するか。false の場合、入力が解決できないと元の値に戻す。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AllowEmpty { get; set; } = true;

    /// <summary>未入力時に表示する案内文。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string PlaceholderText
    {
        get => _input.PlaceholderText;
        set => _input.PlaceholderText = value;
    }

    public event EventHandler? SelectionChanged;

    public void SetSource(IEnumerable<CodeItem> items)
    {
        _source = items.ToList();
        if (_selected is not null && !_source.Any(x => x.Code == _selected.Code))
            Selected = null;
    }

    public void SelectByCode(string? code)
    {
        Selected = string.IsNullOrWhiteSpace(code)
            ? null
            : _source.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    public void Clear() => Selected = null;

    public new void Focus() => _input.Focus();

    /*================================================================
     * レイアウトと描画
     *==============================================================*/

    private void Layout_()
    {
        var h = Height - 2;
        _drop.SetBounds(Width - 19, 1, 18, h);

        // コード欄の幅を確保できないときは名称欄を出さず、内容はツールチップで補う
        var available = Width - 19 - MinCodeWidth - 8;
        var nameW = available >= 40 ? Math.Min(MaxNameWidth, available) : 0;

        _name.Visible = nameW > 0;
        _name.SetBounds(Width - 19 - nameW, 1, nameW, h);
        _input.SetBounds(4, (Height - _input.Height) / 2, Math.Max(24, Width - 19 - nameW - 8), _input.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var focused = _input.Focused || _list.Focused;
        using var pen = new Pen(focused ? Ui.Primary : Ui.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    /*================================================================
     * 入力の解釈
     *==============================================================*/

    private void OnInputChanged()
    {
        if (_suppress) return;

        var text = _input.Text.Trim();
        if (text.Length == 0)
        {
            _name.Text = "";
            _popup.Close();
            return;
        }

        var matches = Filter(text);

        // コードが完全一致したら確定する (候補は出さない)
        var exact = matches.FirstOrDefault(x => string.Equals(x.Code, text, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            _name.Text = exact.Name;
            if (_selected?.Code != exact.Code)
            {
                _selected = exact;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            _popup.Close();
            return;
        }

        _name.Text = matches.Count == 0 ? "該当なし" : $"候補 {matches.Count} 件";
        if (matches.Count > 0) ShowPopup(matches);
        else _popup.Close();
    }

    private List<CodeItem> Filter(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return _source.ToList();

        // 数字だけならコードの前方一致を優先する
        if (t.All(char.IsAsciiDigit))
        {
            var byCode = _source.Where(x => x.Code.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byCode.Count > 0) return byCode;
        }

        return _source.Where(x =>
            x.Code.StartsWith(t, StringComparison.OrdinalIgnoreCase)
            || x.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
            || (x.Kana is not null && x.Kana.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private void ShowPopup(IReadOnlyList<CodeItem> items)
    {
        if (items.Count == 0) { _popup.Close(); return; }

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var i in items.Take(MaxCandidates)) _list.Items.Add(i);
        _list.EndUpdate();

        var rows = Math.Min(items.Count, 10);
        var width = Math.Max(Width, 280);
        var height = rows * _list.ItemHeight + 4;

        _list.Size = new Size(width, height);
        _host.Size = new Size(width, height);
        _popup.Size = new Size(width, height);

        if (_selected is not null)
        {
            var idx = _list.Items.Cast<CodeItem>().ToList().FindIndex(x => x.Code == _selected.Code);
            if (idx >= 0) _list.SelectedIndex = idx;
        }
        else if (_list.Items.Count > 0)
        {
            _list.SelectedIndex = 0;
        }

        if (!_popup.Visible) _popup.Show(this, new Point(0, Height));
        _input.Focus();
    }

    private void CommitFromList()
    {
        if (_list.SelectedItem is not CodeItem item) return;

        Selected = item;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        _popup.Close();
        _input.Focus();
        _input.SelectionStart = _input.TextLength;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Down when e.Alt || !_popup.Visible:
                ShowPopup(Filter(_input.Text));
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;

            case Keys.Down when _popup.Visible:
                if (_list.SelectedIndex < _list.Items.Count - 1) _list.SelectedIndex++;
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;

            case Keys.Up when _popup.Visible:
                if (_list.SelectedIndex > 0) _list.SelectedIndex--;
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;

            case Keys.Enter when _popup.Visible:
                CommitFromList();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;

            case Keys.Escape when _popup.Visible:
                _popup.Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;

            case Keys.Tab when _popup.Visible:
                CommitFromList();
                break;

            case Keys.Delete when e.Control:
                Selected = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    /// <summary>フォーカスが外れたときに入力内容を確定する。</summary>
    private void ResolveOnLeave()
    {
        _popup.Close();

        var text = _input.Text.Trim();

        if (text.Length == 0)
        {
            if (AllowEmpty)
            {
                if (_selected is not null)
                {
                    Selected = null;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                Selected = _selected;   // 元の値に戻す
            }
            return;
        }

        var matches = Filter(text);
        var exact = matches.FirstOrDefault(x => string.Equals(x.Code, text, StringComparison.OrdinalIgnoreCase));
        var resolved = exact ?? (matches.Count == 1 ? matches[0] : null);

        if (resolved is not null)
        {
            var changed = _selected?.Code != resolved.Code;
            Selected = resolved;
            if (changed) SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            // 解決できないときは直前の選択に戻す
            Selected = _selected;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _popup.Dispose();
            _host.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
