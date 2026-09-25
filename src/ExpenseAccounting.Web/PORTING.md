# WinForms 版 → Web 版 (ASP.NET Core Razor Pages) 移植の決まりごと

Web 版は **WinForms 版と同じ仕様** を、**同じ業務ロジック (ExpenseAccounting.Core) と同じデータベース** で動かす。
作り直すのは画面だけ。WinForms の画面 (`src/ExpenseAccounting.App/Forms/*.cs`) が仕様書であり、
Web の画面はそれと **同じ項目・同じボタン・同じ確認文言・同じ入力チェック・同じサービス呼び出し** にする。

参考になる完成済みの画面 (必ず読むこと):

| 画面 | Web | WinForms |
|---|---|---|
| 一覧 + 行選択ボタン + 帳票出力 | `Pages/Expense/Index.cshtml(.cs)` | `ExpenseListView.cs` |
| 明細行を持つ入力画面 | `Pages/Expense/Edit.cshtml(.cs)` + `_ExpenseLine.cshtml` | `ExpenseEditForm.cs` + `ExpenseLineForm.cs` |
| 詳細 + 承認操作 + 証憑 | `Pages/Expense/Detail.cshtml(.cs)` | `ExpenseDetailForm.cs` |
| 確認画面 (ダイアログの置き換え) | `Pages/Accounting/JournalPreview.cshtml(.cs)` | `JournalPreviewForm.cs` |
| KPI タイル + 2 つの表 | `Pages/Dashboard.cshtml(.cs)` | `DashboardView.cs` |

ブラウザ版 (Node + React、`C:\Users\HideoA\Desktop\Calude\workflow-kikan-web\web\src\views\*.jsx`) も同じ仕様を
Web 画面にしたものなので、「ダイアログを Web でどう見せたか」の参考にしてよい (仕様の正は WinForms 版)。

## 1. 置き場所と名前

- URL は `Infrastructure/FeatureRoutes.cs` に決めてある (機能キー → パス)。メニューはここから作る。
  例: `sales.quotation` → `/Sales/Quotations` → `Pages/Sales/Quotations.cshtml`。
  一覧から開く入力・詳細画面は同じフォルダに `<名前>Edit` / `<名前>Detail` などで置く
  (例 `Pages/Sales/QuotationEdit.cshtml`)。フォルダ名 = URL。
- 名前空間は `ExpenseAccounting.Web.Pages.<フォルダ>`、クラス名は `<ページ名>Model`。
- `.cshtml` の先頭は `@page` と `@model <完全な型名>`。
- **自分の担当以外のファイルは編集しない**。とくに `Infrastructure/*`、`Pages/Shared/*`、
  `wwwroot/css/site.css`、`wwwroot/js/site.js`、`Program.cs`、`FeatureRoutes.cs` は触らない。
  共通部分に足りないものがあれば、最終報告に「共通部分への要望」として書く。
  画面だけで使う CSS は `@section Head { <style>…</style> }`、JS は `@section Scripts { <script>…</script> }` に書く。
  担当画面のフォルダの中に、その画面専用の部分ビュー (`_Xxx.cshtml`) や小さなクラスを足すのはよい。

## 2. PageModel

```csharp
[Feature(Codes.Features.SalesQuote)]           // メニューと同じ判定。見えない利用者は /Denied へ
public sealed class QuotationsModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }   // 検索条件は GET で受ける
    public GridModel Grid { get; } = new();
    public void OnGet() => Load();
    public IActionResult OnPostDelete(int id)                               // 操作は POST
    {
        if (TryRun(() => S.SalesQuote.Delete(Me, id))) FlashInfo = "削除しました。";
        return ReturnToSelf();                                               // 同じ条件の一覧に戻る
    }
}
```

- `S` = 業務サービス一式 (WinForms 版の `Session` と同じ名前のプロパティ。`S.Expense` / `S.Master` / `S.Invoice` …)。
  `Me` = ログイン中の利用者 (`Session.CurrentUser`)。`S.CurrentFiscalYear` / `S.CompanyName` / `S.Config` もある。
- **SQL を書かない**。WinForms の画面がサービスを呼んでいるなら同じサービスを同じ引数で呼ぶ。
  画面側で計算していたこと (合計・色分け・表示用の文言) は、同じ式をそのまま移す。
- `TryRun(() => …)` : 例外を `FlashError` に入れて false を返す (WinForms の `Run`/`TryRun` と同じ)。
  `TryGet(() => …)` は値を返す版。`Describe(ex)` で文言を作れる。
- メッセージ: `FlashInfo` (Ui.Info)・`FlashWarn` (Ui.Warn)・`FlashError` (エラー) は次の画面に 1 回出る。
  同じ応答で出すときは `ViewData["Error"] = "…"` (レイアウトが出す)。
- POST のあとは必ずリダイレクトする: `ReturnToSelf()` (同じ画面・同じ検索条件。`ReturnToSelf(new { id = 5 })` で値を足せる)、
  `ReturnTo(returnUrl, "/既定")`。入力エラーで入力内容を残したいときだけ `return Page();`。
- ほかの画面へ行って戻ってくる場合は `returnUrl` を渡す (`CurrentUrl` がいまの URL。`HandlerUrl("Csv")` は同じ条件で別ハンドラ)。
- **PageModel のプロパティ名に `Request` `Response` `Page` `Content` `Url` `User` `HttpContext` `RouteData`
  `ViewData` `TempData` `ModelState` `PageContext` `File` `Redirect` `Partial` `SignIn` を使わない** (基底クラスと衝突する)。
  `S` `Me` `Session` も基底が使っている。
- `.cshtml` (ページ) の中で `Context` は使えない。`HttpContext` を使う (部分ビューでは `Context` 可)。
- 権限: WinForms で「経理・管理者だけボタンを出す」(`user.IsAccountingStaff` 等) はそのまま同じ条件で出し分ける。
  サービス側でも判定しているので、画面は導線だけ合わせればよい。

## 3. 一覧 (DataGridView → GridModel)

```csharp
Grid.Col("RequestNo", "申請番号", 130).Date("RequestDate", "申請日").Money("TotalAmount", "税込金額")
    .Num("Qty", "数量", 70, "#,##0.##").Col("Status", "状態", 90);
var row = Grid.Add(r.RequestId, r.RequestNo, r.RequestDate, r.TotalAmount, r.Qty, r.StatusName);  // 先頭が行のキー
row.Label = $"{r.RequestNo} {r.Title}";          // 確認文の {label} に入る
row.Href = $"/Expense/Detail?id={r.RequestId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";  // ダブルクリック
row.Css("Status", "text-warning");               // セルの色 (text-warning / text-danger / text-accent / text-sub / text-primary / bold)
row.RowClass = "total";                          // 行全体 (total = 合計行・muted = 灰色)
```
```html
<partial name="_Grid" model="Model.Grid" />
```
- **列の名前 (第 1 引数) は WinForms の `Ui.Col("名前", …)` と同じにする**。帳票 (Excel・印刷) は
  `ReportCatalog` の列キーとこの名前で突き合わせるため。
- 値は生の型で入れる (金額は decimal、日付は DateTime)。書式は列の種類で付く。負の金額は △。
- 1 画面に表が複数あるときは `new GridModel("lines")` のように id を変える。
- 選択しない表は `new GridModel("x") { Selectable = false }`。
- 大きな表は `MaxHeight = 400` で高さを抑えられる。

### 行を選んで押すボタン (WinForms の「行を選んでボタン」)

```html
<form method="post" class="toolbar">
  <a class="btn" data-grid="grid" data-need-select="対象を選択してください。" data-nav="/X/Edit?id={id}&returnUrl=@back">編集</a>
  <button class="btn" asp-page-handler="Delete" data-grid="grid" data-confirm="{label}&#10;&#10;削除しますか?">削除</button>
  <button class="btn" asp-page-handler="Cancel" data-grid="grid"
          data-prompt="{label}&#10;&#10;理由を入力してください。" data-prompt-title="取消" data-prompt-required>取消</button>
</form>
```
- `data-grid="表の id"` : 選んだ行のキーを `id` (GridModel.SelectName) として送る。未選択なら `data-need-select` の文言で止める。
- `data-nav` : 画面を移る (`{id}` が選んだ行のキー)。
- `data-confirm` : 確認 (Ui.Confirm)。`{label}` は行の Label、改行は `&#10;`。
- `data-prompt` : 文字を入れてもらう (CommentForm)。入れた値は `comment` で届く (`data-prompt-name` で変更可)。
  `data-prompt-required` で必須。`data-prompt-value` で初期値。
- 選択に関係ない確認付きボタンは `data-confirm` だけ付ける。
- 値を変えたらすぐ送る select には `data-autosubmit`。

### 帳票 (ReportOutput.Buttons → _ReportButtons)

WinForms で `ReportOutput.Buttons(this, Session, _grid, ReportCatalog.Xxx, () => "表題", () => "副題")` があったら:
```csharp
protected override ReportSource? GetReport(string? which)
{
    Load();   // 画面と同じ条件で読み込む (検索条件は [BindProperty(SupportsGet = true)] で届いている)
    return new ReportSource(Grid, ReportCatalog.Xxx, "表題", "副題");
}
```
```html
<partial name="_ReportButtons" model='new ReportButtons(ReportCatalog.Xxx)' />
```
表が複数あって帳票が切り替わる場合は `new ReportButtons(key, "which値")` とし、`GetReport(which)` で分岐する。
CSV 出力ボタンは `return Csv(Grid, "ファイル名");` (ハンドラ `OnGetCsv`、リンクは `@Model.HandlerUrl("Csv")`)。

## 4. ダイアログ (Form) の置き換え

- 大きな入力画面 (XxxEditForm) → 別ページ。`returnUrl` を受け取り、保存したら戻る。
- 小さな確認・理由入力 (CommentForm / Ui.Confirm) → `data-confirm` / `data-prompt`。
- 数項目の小さなダイアログ (支払作成・期間指定など) → 同じページ内の `<details>` か `<div class="card">` に
  入力欄を置いた POST フォーム、または小さな別ページ。どちらでもよいが、**項目・既定値・入力チェック・確認文言は同じにする**。
- 選択ダイアログ (XxxPickerForm) → `<select>` か、候補付き入力 (datalist)。件数が多い場合は検索付きの別ページでもよい。
- `SaveFileDialog` → `return File(bytes, mime, name)` でダウンロード。`OpenFileDialog` → `<input type="file">` + `IFormFile`
  (サービスがパスを受け取る場合は一時ファイルに保存して渡す。`Infrastructure/EvidenceUpload.cs` が例)。
- `Process.Start` でファイルやフォルダを開く → ダウンロードで返す / サーバー上のパスを表示する。
- サーバー上のフォルダを指定する設定 (EDI の取込フォルダなど) はそのまま文字で入力 (サーバーのパス)。
- **`<form>` の中に `<form>` を書かない** (HTML では入れ子にできない。内側が消える)。
  証憑の部分ビュー `_Evidence` は中に form を持つので、必ずほかの form の外に置く。

## 5. 明細行のある入力 (WinForms で DataGridView を直接編集 / 行ごとのダイアログ)

`Pages/Expense/Edit.cshtml` と `_ExpenseLine.cshtml` の形を使う。
- 行は `<tbody class="row">` か `<tr>`。各行に `<input type="hidden" name="Lines.Index" value="キー">` と
  `name="Lines[キー].項目"` を置く (`List<LineInput> Lines` に届く。並び順 = 画面の順)。
- 行の追加は `<template id="…">` (キーは `__i__`) + `<button type="button" data-add-row="template の id" data-target="tbody/table の id" data-max="40">`。
  行の削除は行の中に `<button type="button" class="btn small row-remove">削除</button>`。
- 合計・税・入力チェックは **サーバーで計算して出し直す** ([再計算] のハンドラで `return Page();`)。
  保存のときも必ず同じ計算を通す。POST の値を出し直すときは `ModelState.Clear()` してからプロパティに入れ直す。
- 金額の入力欄は `class="money"` (桁区切りを付けて見せ、送るときは外す)。

## 6. そのほかの部品

- 勘定科目・取引先などコード入力 + 候補 (CodePickerBox):
  ```html
  <input name="AccountCode" list="dl-account" data-picker id="acc1" class="w-s" /> <span data-picker-name-for="acc1"></span>
  <datalist id="dl-account">@foreach (var a in Model.Accounts) { <option value="@a.AccountCode" label="@a.AccountName"></option> }</datalist>
  ```
- グラフ (ChartPanel) → `Infrastructure/ChartSvg.cs`。
  ```csharp
  var chart = new ChartSvg { Kind = ChartKind.Bar, Title = "月次推移", Height = 280 }
      .SetData(labels, new ChartSeries("売上", ChartSvg.PaletteAt(0), values), new ChartSeries("利益", ChartSvg.PaletteAt(1), v2) { AsLine = true });
  ```
  `.cshtml` で `@chart.Render()`。`ValueSuffix` (既定 "円")・`ShowValues`・`ShowLegend` は WinForms と同じ。
- 証憑 (EvidencePanel) → `<partial name="_Evidence" model='new EvidenceBox(EvidenceSource.Invoice, id, readOnly, Model.CurrentUrl)' />`
  (form の外に置く)。新規作成中 (id=0) は「保存後に添付できます」と出すか、Expense/Edit のように保存時に登録する。
- タブ (TabControl) → `<div class="tabs"><a class="active" href="?tab=a">…</a></div>` で GET 切替、または 1 ページに縦に並べる。
- 見出し: `<div class="page-header"><h1>表題</h1><p>説明</p></div>` (WinForms の `Ui.PageHeader` と同じ文言)。
- 枠: `<div class="card"><h2>見出し</h2>…</div>` (Ui.Card)。KPI タイルは `<div class="cards"><div class="kpi">…`。
- 検索条件の帯: `<form method="get" class="filter">…</form>`。ボタン並び: `<div class="toolbar">`。
- 入力の並び: `<div class="form-grid">` (見出し 150px + 入力) / `form-grid two` (2 列)。必須は `<label class="req">`。
- 左右 2 分割 (SplitContainer / TableLayoutPanel) → `<div class="split">` または `<div class="cols">`。
- 画面から別の機能へ移る導線 (RequestNavigate) → `FeatureRoutes.PathOf(key)` へのリンク。

## 7. ビルドと確認 (並行作業)

複数の人が同時にビルドするので、**必ず自分専用の出力先を使う**:
```powershell
$env:KIKAN_AGENT = "C:\Users\HideoA\AppData\Local\Temp\claude\C--Users-HideoA-Desktop-Calude\5780df33-1f24-4220-8ee9-76a3334c676c\scratchpad\build\<自分の名前>"
dotnet build C:\Users\HideoA\Desktop\Calude\expense-accounting-system\src\ExpenseAccounting.Web\ExpenseAccounting.Web.csproj -v q --nologo 2>&1 | Select-String 'error' 
```
- ほかの担当の途中のファイルでエラーが出ることがある。**自分のファイルのエラーだけ直す** (他人のファイルは触らない)。
  自分のファイルがエラー 0 になれば完了でよい。
- 動かして確かめる (任意・推奨): 自分専用のポートで起動し、スモークテストを流す。
  ```powershell
  $dll = "$env:KIKAN_AGENT\bin\ExpenseAccounting.Web\Debug\net10.0-windows\ExpenseAccounting.Web.dll"
  $env:ASPNETCORE_ENVIRONMENT = "Development"
  Start-Process dotnet -ArgumentList "`"$dll`" --contentRoot C:\Users\HideoA\Desktop\Calude\expense-accounting-system\src\ExpenseAccounting.Web --web:urls=http://localhost:<52xx> --web:ediScheduler=false" -PassThru
  powershell -File C:\Users\HideoA\AppData\Local\Temp\claude\C--Users-HideoA-Desktop-Calude\5780df33-1f24-4220-8ee9-76a3334c676c\scratchpad\smoke.ps1 -BaseUrl http://localhost:<52xx> -Paths "/Sales/Quotations","/Sales/QuotationEdit?id=1"
  ```
  終わったら起動したプロセスを止める (`Stop-Process -Id <pid>`)。**ほかの dotnet プロセスは止めない**。
  失敗 (EXCEPTION) が出たら直して、再ビルド・再起動して確かめる。
- **データベースは利用者の実データ (デモデータ) なので、確認は GET (表示) だけにする**。
  POST で登録・確定・転記・削除を試さない (どうしても試すなら、自分で作った下書きを自分で消すところまで)。
  ログインは admin / Admin#2026 (会社 C001)。一般利用者は yamada / Pass#2026 など (m_user 参照)。
