using System.Drawing.Drawing2D;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App;

/// <summary>画面共通の色・フォント・部品生成。</summary>
public static class Ui
{
    public static readonly Color Primary      = Color.FromArgb(23, 78, 128);
    public static readonly Color PrimaryDark  = Color.FromArgb(15, 55, 92);
    public static readonly Color PrimaryLight = Color.FromArgb(232, 240, 248);
    public static readonly Color Accent       = Color.FromArgb(0, 130, 114);
    public static readonly Color Danger       = Color.FromArgb(178, 40, 40);
    public static readonly Color Warning      = Color.FromArgb(184, 118, 0);
    public static readonly Color Surface      = Color.FromArgb(248, 249, 251);
    public static readonly Color Border       = Color.FromArgb(214, 219, 226);
    public static readonly Color TextMain     = Color.FromArgb(32, 38, 46);
    public static readonly Color TextSub      = Color.FromArgb(104, 112, 122);
    public static readonly Color GridAlt      = Color.FromArgb(245, 247, 250);

    public static readonly Font FontBase    = new("Yu Gothic UI", 9.5f);
    public static readonly Font FontBold    = new("Yu Gothic UI", 9.5f, FontStyle.Bold);
    public static readonly Font FontHeading = new("Yu Gothic UI", 15f, FontStyle.Bold);
    public static readonly Font FontSub     = new("Yu Gothic UI", 9f);
    public static readonly Font FontNumber  = new("Consolas", 10f);
    public static readonly Font FontBigNum  = new("Yu Gothic UI", 20f, FontStyle.Bold);

    /*================================================================
     * アイコン (Segoe Fluent Icons)
     *==============================================================*/

    private static string? _iconFamily;

    /// <summary>
    /// アイコン用のフォント名。Windows 11 の Segoe Fluent Icons を優先し、
    /// 無い環境 (Windows 10) では同じ文字コードを持つ Segoe MDL2 Assets を使う。
    /// </summary>
    public static string IconFamily
    {
        get
        {
            if (_iconFamily is not null) return _iconFamily;
            var installed = FontFamily.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _iconFamily = installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            return _iconFamily;
        }
    }

    private static readonly Dictionary<float, Font> _iconFonts = new();

    /// <summary>アイコン用フォント (サイズごとに使い回す)。</summary>
    public static Font IconFont(float size)
    {
        if (!_iconFonts.TryGetValue(size, out var f))
        {
            f = new Font(IconFamily, size, GraphicsUnit.Point);
            _iconFonts[size] = f;
        }
        return f;
    }

    /// <summary>アイコン 1 文字を矩形の中央に描く。</summary>
    public static void DrawGlyph(Graphics g, string glyph, float size, Color color, RectangleF rect)
    {
        using var brush = new SolidBrush(color);
        using var fmt = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        var old = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(glyph, IconFont(size), brush, rect, fmt);
        g.TextRenderingHint = old;
    }

    /// <summary>2 色を混ぜる (amount = 0 で a、1 で b)。</summary>
    public static Color Blend(Color a, Color b, float amount) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * amount),
        (int)(a.G + (b.G - a.G) * amount),
        (int)(a.B + (b.B - a.B) * amount));

    /*================================================================
     * ボタン
     *==============================================================*/

    private static Icon? _appIcon;

    /// <summary>
    /// アプリケーションのアイコン (実行ファイルに埋め込んだもの)。
    /// 取得できない環境では null を返し、既定のアイコンのままにする。
    /// </summary>
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon is not null) return _appIcon;
            try
            {
                _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception)
            {
                _appIcon = null;
            }
            return _appIcon;
        }
    }

    /// <summary>フォームにアプリケーションのアイコンを設定する。</summary>
    public static void ApplyIcon(Form form)
    {
        if (AppIcon is { } icon) form.Icon = icon;
    }

    public static Button PrimaryButton(string text, int width = 110)
        => StyledButton(text, Primary, Color.White, width);

    public static Button DangerButton(string text, int width = 110)
        => StyledButton(text, Danger, Color.White, width);

    public static Button NormalButton(string text, int width = 110)
        => StyledButton(text, Color.White, TextMain, width, Border);

    private static Button StyledButton(string text, Color back, Color fore, int width, Color? border = null)
    {
        var b = new Button
        {
            Text = text,
            Width = width,
            Height = 32,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Font = FontBase,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = border ?? back;
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    /*================================================================
     * ラベル・入力
     *==============================================================*/

    public static Label Heading(string text) => new()
    {
        Text = text,
        Font = FontHeading,
        ForeColor = Primary,
        AutoSize = true,
    };

    public static Label Caption(string text) => new()
    {
        Text = text,
        Font = FontBase,
        ForeColor = TextSub,
        AutoSize = true,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    public static Label Value(string text) => new()
    {
        Text = text,
        Font = FontBase,
        ForeColor = TextMain,
        AutoSize = true,
    };

    public static TextBox Text(int width = 200) => new()
    {
        Width = width,
        Font = FontBase,
        BorderStyle = BorderStyle.FixedSingle,
    };

    public static ComboBox Combo(int width = 200) => new()
    {
        Width = width,
        Font = FontBase,
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
    };

    public static DateTimePicker DatePicker(int width = 130) => new()
    {
        Width = width,
        Font = FontBase,
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "yyyy/MM/dd",
    };

    public static NumericUpDown Money(int width = 130) => new()
    {
        Width = width,
        Font = FontBase,
        Maximum = 999_999_999m,
        Minimum = 0m,
        DecimalPlaces = 0,
        ThousandsSeparator = true,
        TextAlign = HorizontalAlignment.Right,
    };

    /*================================================================
     * DataGridView
     *==============================================================*/

    public static DataGridView Grid()
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            Font = FontBase,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 32,
            EnableHeadersVisualStyles = false,
            StandardTab = true,
        };

        g.ColumnHeadersDefaultCellStyle.BackColor = PrimaryLight;
        g.ColumnHeadersDefaultCellStyle.ForeColor = PrimaryDark;
        g.ColumnHeadersDefaultCellStyle.Font = FontBold;
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = PrimaryLight;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor = PrimaryDark;

        g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(207, 226, 243);
        g.DefaultCellStyle.SelectionForeColor = TextMain;
        g.DefaultCellStyle.Padding = new Padding(6, 2, 6, 2);
        g.AlternatingRowsDefaultCellStyle.BackColor = GridAlt;
        g.GridColor = Border;
        g.RowTemplate.Height = 26;

        return g;
    }

    public static DataGridViewTextBoxColumn Col(string name, string header, int width,
        bool rightAlign = false, string? format = null)
    {
        var c = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            Width = width,
            SortMode = DataGridViewColumnSortMode.Automatic,
        };
        if (rightAlign)
        {
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            c.DefaultCellStyle.Font = FontNumber;
        }
        if (format is not null) c.DefaultCellStyle.Format = format;
        return c;
    }

    /// <summary>金額列。会計慣行に合わせ、負数は △ で表示する。</summary>
    public static DataGridViewTextBoxColumn MoneyCol(string name, string header, int width = 110)
        => Col(name, header, width, rightAlign: true, format: "#,##0;△#,##0");

    /*================================================================
     * パネル
     *==============================================================*/

    /// <summary>枠付きのカードパネル。</summary>
    public static Panel Card(string? title = null)
    {
        var p = new Panel
        {
            BackColor = Color.White,
            Padding = new Padding(14, title is null ? 12 : 38, 14, 12),
            BorderStyle = BorderStyle.None,
        };
        p.Paint += (s, e) =>
        {
            var panel = (Panel)s!;
            using var pen = new Pen(Border);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
            if (title is not null)
            {
                using var brush = new SolidBrush(PrimaryDark);
                e.Graphics.DrawString(title, FontBold, brush, 14, 12);
                using var line = new Pen(Border);
                e.Graphics.DrawLine(line, 14, 32, panel.Width - 14, 32);
            }
        };
        return p;
    }

    public static Panel Separator() => new()
    {
        Height = 1,
        Dock = DockStyle.Top,
        BackColor = Border,
    };

    /// <summary>画面上部の見出し行。</summary>
    public static Panel PageHeader(string title, string? description = null)
    {
        var p = new Panel { Dock = DockStyle.Top, Height = description is null ? 46 : 62, BackColor = Surface };
        var lbl = Heading(title);
        lbl.Location = new Point(0, 4);
        p.Controls.Add(lbl);

        if (description is not null)
        {
            var d = new Label
            {
                Text = description,
                Font = FontSub,
                ForeColor = TextSub,
                AutoSize = true,
                Location = new Point(2, 34),
            };
            p.Controls.Add(d);

            // 狭い窓では説明文を折り返し、そのぶん見出しを高くする (広ければ 1 行のまま)。
            // 高さは、画面側で変えた値 (header.Height = 56 など) を 1 行のときの高さとして保つ。
            int? designed = null;
            var lineHeight = TextRenderer.MeasureText("あ", FontSub).Height;
            void Fit()
            {
                if (p.Width <= 0) return;
                designed ??= p.Height;
                var avail = Math.Max(50, p.ClientSize.Width - d.Left - 4);
                var one = TextRenderer.MeasureText(description, FontSub);
                if (one.Width <= avail)
                {
                    d.AutoSize = true;
                    if (p.Height != designed) p.Height = designed.Value;
                    return;
                }
                var wrapped = TextRenderer.MeasureText(description, FontSub, new Size(avail, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                d.AutoSize = false;
                d.Size = new Size(avail, wrapped.Height);
                var need = designed.Value + Math.Max(0, wrapped.Height - lineHeight);
                if (p.Height != need) p.Height = need;
            }
            p.Resize += (_, _) => Fit();
        }
        return p;
    }

    /*================================================================
     * メッセージ
     *==============================================================*/

    /*--- 自動テスト用 : メッセージを画面に出さずに記録する ---*/

    /// <summary>true ならメッセージ画面を出さずに <see cref="TestMessages"/> に記録する (画面の自動テスト用)。</summary>
    public static bool TestMode { get; set; }

    /// <summary>テスト中に出たメッセージ ("種類|タイトル|本文")。</summary>
    public static List<string> TestMessages { get; } = new();

    /// <summary>テスト中の確認 (はい/いいえ) の答え。</summary>
    public static bool TestConfirmAnswer { get; set; } = true;

    private static bool Record(string kind, string title, string message)
    {
        if (!TestMode) return false;
        lock (TestMessages) TestMessages.Add($"{kind}|{title}|{message}");
        return true;
    }

    public static void Info(IWin32Window? owner, string message, string title = "情報")
    {
        if (Record("INFO", title, message)) return;
        MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public static void Warn(IWin32Window? owner, string message, string title = "確認")
    {
        if (Record("WARN", title, message)) return;
        MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public static void Error(IWin32Window? owner, string message, string title = "エラー")
    {
        if (Record("ERROR", title, message)) return;
        MessageBox.Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    public static bool Confirm(IWin32Window? owner, string message, string title = "確認")
    {
        if (Record("CONFIRM", title, message)) return TestConfirmAnswer;
        return MessageBox.Show(owner, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    /// <summary>
    /// 業務例外は内容をそのまま、想定外の例外は種別を添えて表示する。
    /// </summary>
    public static void ShowException(IWin32Window? owner, Exception ex)
    {
        if (Record(ex is BusinessException ? "BUSINESS" : "EXCEPTION", ex.GetType().Name,
                ex is BusinessException ? ex.Message : ex.ToString())) return;

        if (ex is BusinessException)
        {
            MessageBox.Show(owner, ex.Message, "処理できません", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var detail = ex.Message;
        if (ex.InnerException is not null) detail += "\n\n" + ex.InnerException.Message;

        MessageBox.Show(owner,
            "処理中にエラーが発生しました。\n\n" + detail,
            "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    /// <summary>処理中カーソルで実行し、結果を返す。</summary>
    public static T BusyResult<T>(Control owner, Func<T> func)
    {
        var prev = owner.Cursor;
        owner.Cursor = Cursors.WaitCursor;
        try { return func(); }
        finally { owner.Cursor = prev; }
    }

    /// <summary>処理中カーソルで実行する。</summary>
    public static void Busy(Control owner, Action action)
    {
        var prev = owner.Cursor;
        owner.Cursor = Cursors.WaitCursor;
        try { action(); }
        finally { owner.Cursor = prev; }
    }

    /*================================================================
     * その他
     *==============================================================*/

    /// <summary>金額の表示 (負数は △)。</summary>
    public static string Yen(decimal value) =>
        value < 0 ? $"△{Math.Abs(value):N0}" : value.ToString("N0");

    public static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, radius, radius, 180, 90);
        path.AddArc(r.Right - radius, r.Y, radius, radius, 270, 90);
        path.AddArc(r.Right - radius, r.Bottom - radius, radius, radius, 0, 90);
        path.AddArc(r.X, r.Bottom - radius, radius, radius, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>グリッドの内容を CSV (UTF-8 BOM 付き) に書き出す。</summary>
    /// <summary>
    /// グリッドに 1 行足す。
    ///
    /// DataGridViewRowCollection.Add は null を受け付けない宣言になっているが、
    /// 実際には null を渡すと空欄になる。金額の欄を空にしたい場面が多いので、
    /// null を渡せる形にまとめておく。
    /// </summary>
    public static int AddRow(DataGridView grid, params object?[] values) =>
        grid.Rows.Add(values!);

    /// <summary>
    /// KB を、桁に応じて読みやすい単位にする。
    /// 規則は Core (SizeText) に置いてある。ブラウザ版と同じ見え方にするため。
    /// </summary>
    public static string Size(long kb) => Core.Models.SizeText.Of(kb);

    public static void ExportGridToCsv(DataGridView grid, string path)
    {
        using var sw = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));

        var headers = grid.Columns.Cast<DataGridViewColumn>()
            .Where(c => c.Visible)
            .OrderBy(c => c.DisplayIndex)
            .ToList();

        sw.WriteLine(string.Join(",", headers.Select(h => Csv(h.HeaderText))));

        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.IsNewRow) continue;
            sw.WriteLine(string.Join(",", headers.Select(h => Csv(row.Cells[h.Index].FormattedValue?.ToString()))));
        }
    }

    private static string Csv(string? s)
    {
        s ??= "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }
}
