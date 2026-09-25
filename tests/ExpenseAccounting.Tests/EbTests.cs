using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 振込依頼人名の正規化と、似ている度合いの検証。
///
/// ここが甘いと「同じ会社なのに毎回不明になる」か
/// 「違う会社に自動で付いてしまう」かのどちらかになる。
/// 前者は手間が増えるだけだが、後者は売掛金が誤って消える。
/// そのため<b>落としすぎない</b>ことを重点的に確かめる。
/// </summary>
public sealed class PayerNameMatcherTests
{
    [Theory]
    [InlineData("ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    [InlineData("(ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    [InlineData("(ｶﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    [InlineData("ﾔﾏﾀﾞｼｮｳｼﾞ(ｶ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    [InlineData("ｶﾌﾞｼｷｶﾞｲｼｬﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    [InlineData("ﾕｳｹﾞﾝｶﾞｲｼｬﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼﾖｳｼﾞ")]
    public void 法人格の書き方が違っても_同じ形になる(string input, string expected)
    {
        Assert.Equal(expected, PayerNameMatcher.Normalize(input));
    }

    [Fact]
    public void 全角とひらがなと半角が_同じ形になる()
    {
        /* 銀行によって全角で来ることがある。
           全銀は小書きカナを使わないので、どれも大書き (ｼﾖｳｼﾞ) に寄せて揃える。
           揃えないと、同じ会社なのに一致しない。 */
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ヤマダショウジ"));
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("やまだしょうじ"));
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ﾔﾏﾀﾞｼｮｳｼﾞ"));

        // 3 つのどれとどれを比べても一致する
        Assert.Equal(100, PayerNameMatcher.Similarity("ヤマダショウジ", "ﾔﾏﾀﾞｼｮｳｼﾞ"));
    }

    [Fact]
    public void 空白と区切り記号は_落とす()
    {
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ﾔﾏﾀﾞ ｼｮｳｼﾞ"));
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ﾔﾏﾀﾞ･ｼｮｳｼﾞ"));
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ﾔﾏﾀﾞｼｮｳｼﾞ."));
    }

    [Fact]
    public void 漢字だけの名前は_突合に使えない()
    {
        /* 銀行の明細はカナしか入らないので、全銀で使えない文字は落とす。
           結果として漢字だけの名前は空になり、何とも一致しない。
           そのため候補を探すときは<b>取引先のカナ</b>と比べる。 */
        Assert.Equal("", PayerNameMatcher.Normalize("株式会社山田商事"));
        Assert.Equal(0, PayerNameMatcher.Similarity("ﾔﾏﾀﾞｼﾖｳｼﾞ", "山田商事"));
    }

    [Fact]
    public void 英数字は_大文字にそろえる()
    {
        Assert.Equal("ABCｼﾖｳｼﾞ", PayerNameMatcher.Normalize("abcｼｮｳｼﾞ"));
        Assert.Equal("ABCｼﾖｳｼﾞ", PayerNameMatcher.Normalize("ＡＢＣｼｮｳｼﾞ"));
    }

    [Fact]
    public void 部署名は_落とさない()
    {
        /* 落としてしまうと、部署ごとに振込元が違う相手を区別できなくなる。
           似ている度合いで拾えばよい、という判断。 */
        Assert.Equal("ﾔﾏﾀﾞｼﾖｳｼﾞｹｲﾘﾌﾞ", PayerNameMatcher.Normalize("ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ ｹｲﾘﾌﾞ"));
    }

    [Fact]
    public void 空や記号だけなら_空文字にする()
    {
        // 空どうしを一致させないため。一致させると全部が同じ相手になる
        Assert.Equal("", PayerNameMatcher.Normalize(null));
        Assert.Equal("", PayerNameMatcher.Normalize("   "));
        Assert.Equal("", PayerNameMatcher.Normalize("()"));
    }

    [Fact]
    public void 同じ名義は_100になる()
    {
        Assert.Equal(100, PayerNameMatcher.Similarity("ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼｮｳｼﾞ"));
    }

    [Fact]
    public void 部署名が付いただけなら_高い点になる()
    {
        var score = PayerNameMatcher.Similarity("ﾔﾏﾀﾞｼｮｳｼﾞｹｲﾘﾌﾞ", "ﾔﾏﾀﾞｼｮｳｼﾞ");
        Assert.True(score >= 60, $"部署名付きが拾えていません : {score}");
    }

    [Fact]
    public void 一文字違いなら_高い点になる()
    {
        var score = PayerNameMatcher.Similarity("ﾔﾏﾀﾞｼｮｳｼﾞ", "ﾔﾏﾀﾞｼｮｳﾃﾝ");
        Assert.InRange(score, 55, 99);
    }

    [Fact]
    public void まったく別の名前は_低い点になる()
    {
        var score = PayerNameMatcher.Similarity("ﾔﾏﾀﾞｼｮｳｼﾞ", "ｽｽﾞｷｹﾝｾﾂ");
        Assert.True(score < 40, $"別の会社に点が付きすぎています : {score}");
    }

    [Fact]
    public void 空とは_一致させない()
    {
        Assert.Equal(0, PayerNameMatcher.Similarity("", "ﾔﾏﾀﾞｼｮｳｼﾞ"));
        Assert.Equal(0, PayerNameMatcher.Similarity("ﾔﾏﾀﾞｼｮｳｼﾞ", null));
    }

    [Fact]
    public void 短い名前が長い名前に含まれるだけでは_高くならない()
    {
        // 「ｱ」が「ｱｲｳｴｵｶｷｸｹｺ」に含まれるからといって、同じ相手ではない
        var score = PayerNameMatcher.Similarity("ｱ", "ｱｲｳｴｵｶｷｸｹｺ");
        Assert.True(score < 70, $"短すぎる一致を拾っています : {score}");
    }

    [Fact]
    public void 編集距離は_よく知られた値と合う()
    {
        Assert.Equal(3, PayerNameMatcher.EditDistance("kitten", "sitting"));
        Assert.Equal(0, PayerNameMatcher.EditDistance("abc", "abc"));
        Assert.Equal(3, PayerNameMatcher.EditDistance("", "abc"));
    }
}

/// <summary>ファイルの読み取りの検証。</summary>
public sealed class EbFileReaderTests
{
    private static EbFormat FixedFormat()
    {
        var format = new EbFormat
        {
            FormatCode = "T",
            FileFormat = EbCodes.FormatFixed,
            FileEncoding = "SHIFT_JIS",
            LengthUnit = EbCodes.UnitByte,
            RecordTypePos = 1,
            RecordTypeLen = 1,
            DataRecordValue = "2",
            HeaderRecordValue = "1",
            DateFormat = "yyMMdd",
        };

        format.Fields.AddRange(new[]
        {
            new EbField { RecordType = EbCodes.RecordHeader, FieldName = "口座番号", TargetField = EbCodes.SelfAccountNo, StartPos = 2, FieldLength = 7 },
            new EbField { RecordType = EbCodes.RecordData, FieldName = "勘定日", TargetField = EbCodes.ValueDate, StartPos = 2, FieldLength = 6, DataType = EbCodes.TypeDate },
            new EbField { RecordType = EbCodes.RecordData, FieldName = "入払区分", TargetField = EbCodes.InOut, StartPos = 8, FieldLength = 1 },
            new EbField { RecordType = EbCodes.RecordData, FieldName = "金額", TargetField = EbCodes.Amount, StartPos = 9, FieldLength = 10, DataType = EbCodes.TypeAmount },
            new EbField { RecordType = EbCodes.RecordData, FieldName = "依頼人名", TargetField = EbCodes.PayerName, StartPos = 19, FieldLength = 20, DataType = EbCodes.TypeKana },
        });

        return format;
    }

    private static EbFormat CsvFormat()
    {
        var format = new EbFormat
        {
            FormatCode = "C",
            FileFormat = EbCodes.FormatCsv,
            FileEncoding = "UTF-8",
            LengthUnit = EbCodes.UnitChar,
            HasHeaderLine = true,
            DateFormat = "yyyy/MM/dd",
        };

        format.Fields.AddRange(new[]
        {
            new EbField { FieldName = "日付", TargetField = EbCodes.ValueDate, ColumnIndex = 0, DataType = EbCodes.TypeDate },
            new EbField { FieldName = "区分", TargetField = EbCodes.InOut, ColumnIndex = 1 },
            new EbField { FieldName = "金額", TargetField = EbCodes.Amount, ColumnIndex = 2, DataType = EbCodes.TypeAmount },
            new EbField { FieldName = "依頼人", TargetField = EbCodes.PayerName, ColumnIndex = 3, DataType = EbCodes.TypeKana },
        });

        return format;
    }

    /// <summary>明細行を組み立てる。桁を手で数えると必ずどこかずれるため。</summary>
    private static string DataLine(string date, string inOut, long amount, string payer, string remarks = "")
        => "2" + date + inOut + amount.ToString().PadLeft(10, '0')
           + payer.PadRight(20) + remarks.PadRight(8);

    [Fact]
    public void レコード区分で_ヘッダーと明細とその他を見分ける()
    {
        var lines = new[]
        {
            "11234567",                                   // ヘッダー
            DataLine("260401", "1", 1234, "ﾔﾏﾀﾞｼｮｳｼﾞ"),   // 明細
            "8000000000",                                 // トレーラ
            "9         ",                                 // エンド
        };

        var result = EbFileReader.Read(lines, FixedFormat());

        Assert.NotNull(result.Header);
        Assert.Equal("1234567", result.Header!.Text(EbCodes.SelfAccountNo));
        Assert.Single(result.Records);
        Assert.Equal(2, result.SkippedCount);
    }

    [Fact]
    public void 固定長の桁を_正しく切り出す()
    {
        var lines = new[] { DataLine("260401", "1", 1234, "ﾔﾏﾀﾞｼｮｳｼﾞ") };
        var rec = EbFileReader.Read(lines, FixedFormat()).Records.Single();

        Assert.Equal(new DateTime(2026, 4, 1), rec.Date(EbCodes.ValueDate));
        Assert.Equal("1", rec.Text(EbCodes.InOut));
        Assert.Equal(1234m, rec.Money(EbCodes.Amount));
        Assert.Equal("ﾔﾏﾀﾞｼｮｳｼﾞ", rec.Text(EbCodes.PayerName));
    }

    [Fact]
    public void バイトで数える設定なら_全角が混じっても桁がずれない()
    {
        /* 全銀の桁はバイトで決まっている。文字数で切ると、
           摘要に全角が入ったとたんに後ろの項目が全部ずれる。 */
        var format = FixedFormat();
        format.Fields.Add(new EbField
        {
            RecordType = EbCodes.RecordData, FieldName = "摘要", TargetField = EbCodes.Remarks,
            StartPos = 39, FieldLength = 8,
        });

        /* 依頼人名の欄に全角を 2 文字 (= 4 バイト) 入れる。
           文字数で切ると、ここで 2 桁ずれて摘要が読めなくなる。 */
        var line = "2" + "260401" + "1" + "0000001234"
                   + "全角ﾔﾏﾀﾞｼｮｳｼﾞ" + new string(' ', 20 - 4 - 9)
                   + "ﾃｷﾖｳ    ";

        var rec = EbFileReader.Read(new[] { line }, format).Records.Single();

        Assert.Equal("ﾃｷﾖｳ", rec.Text(EbCodes.Remarks));
    }

    [Fact]
    public void CSVは_見出し行を読み飛ばす()
    {
        var lines = new[]
        {
            "日付,区分,金額,依頼人",
            "2026/04/01,1,123456,ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ",
        };

        var records = EbFileReader.Read(lines, CsvFormat()).Records;

        Assert.Single(records);
        Assert.Equal(123456m, records[0].Money(EbCodes.Amount));
        Assert.Equal("ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ", records[0].Text(EbCodes.PayerName));
    }

    [Fact]
    public void 囲み文字の中の区切りは_分けない()
    {
        var values = EbFileReader.SplitDelimited("a,\"b,c\",d", ",", '"');
        Assert.Equal(new[] { "a", "b,c", "d" }, values);
    }

    [Fact]
    public void 囲みの中の囲み文字は_2つ並べて表す()
    {
        var values = EbFileReader.SplitDelimited("\"a\"\"b\",c", ",", '"');
        Assert.Equal(new[] { "a\"b", "c" }, values);
    }

    [Theory]
    [InlineData("260401", "yyMMdd", 80, 2026)]
    [InlineData("990401", "yyMMdd", 80, 1999)]   // 基準 80 より大きいので 1900 年代
    [InlineData("790401", "yyMMdd", 80, 2079)]
    [InlineData("20260401", "yyyyMMdd", 80, 2026)]
    public void 年2桁は_基準で世紀を決める(string raw, string pattern, int pivot, int expectedYear)
    {
        var date = EbFileReader.ParseDate(raw, pattern, pivot);

        Assert.NotNull(date);
        Assert.Equal(expectedYear, date!.Value.Year);
    }

    [Fact]
    public void 書式が違っても_よくある形なら読める()
    {
        // 銀行ごとの細かな違いで取り込めない、という事態を避ける
        Assert.NotNull(EbFileReader.ParseDate("2026/04/01", "yyMMdd", 80));
        Assert.NotNull(EbFileReader.ParseDate("2026-04-01", "yyMMdd", 80));
        Assert.Null(EbFileReader.ParseDate("ではない", "yyMMdd", 80));
    }

    [Fact]
    public void 必須の項目が空なら_注記を残す()
    {
        var format = CsvFormat();
        format.Fields.First(f => f.TargetField == EbCodes.Amount).IsRequired = true;

        var rec = EbFileReader.Read(new[] { "見出し", "2026/04/01,1,,ﾔﾏﾀﾞ" }, format).Records.Single();

        Assert.NotEmpty(rec.Errors);
    }

    [Fact]
    public void 読み飛ばしの指定が効く()
    {
        var format = CsvFormat();
        format.HasHeaderLine = false;
        format.SkipLines = 2;
        format.SkipFooterLines = 1;

        var lines = new[]
        {
            "捨てる1", "捨てる2",
            "2026/04/01,1,100,ｱ", "2026/04/02,1,200,ｲ",
            "捨てる3",
        };

        var records = EbFileReader.Read(lines, format).Records;
        Assert.Equal(2, records.Count);
    }
}

/// <summary>取引先の突き止め方の検証。</summary>
public sealed class EbMatchTests
{
    private static PartnerAccount Account(string partner, string name, string? accountNo = null) => new()
    {
        AccountId = Math.Abs((partner + name).GetHashCode() % 10000) + 1,
        PartnerCode = partner,
        PayerName = name,
        NormalizedName = PayerNameMatcher.Normalize(name),
        AccountNo = accountNo,
        IsActive = true,
    };

    private static EbLine Line(string payer, string? accountNo = null) => new()
    {
        PayerName = payer,
        NormalizedName = PayerNameMatcher.Normalize(payer),
        PayerAccountNo = accountNo,
        Amount = 100000m,
    };

    [Fact]
    public void 名義が完全一致すれば_自動で確定する()
    {
        var accounts = new List<PartnerAccount> { Account("P001", "ｶ)ﾔﾏﾀﾞｼｮｳｼﾞ") };

        // 書き方が違っても、正規化すれば同じ
        var result = EbImportService.Match(Line("ｶﾌﾞｼｷｶﾞｲｼｬﾔﾏﾀﾞｼｮｳｼﾞ"), accounts);

        Assert.Equal(EbCodes.MatchAuto, result.Status);
        Assert.Equal("P001", result.PartnerCode);
    }

    [Fact]
    public void 登録が無ければ_不明にする()
    {
        var result = EbImportService.Match(Line("ｽｽﾞｷｹﾝｾﾂ"), new List<PartnerAccount>());

        Assert.Equal(EbCodes.MatchUnknown, result.Status);
        Assert.Null(result.PartnerCode);
    }

    [Fact]
    public void 同じ名義が2社にあれば_自動で決めない()
    {
        /* ここで片方に付けてしまうと、売掛金が誤って消える。
           人が選ぶまで不明のままにする。 */
        var accounts = new List<PartnerAccount>
        {
            Account("P001", "ﾔﾏﾀﾞｼｮｳｼﾞ"),
            Account("P002", "ﾔﾏﾀﾞｼｮｳｼﾞ"),
        };

        var result = EbImportService.Match(Line("ﾔﾏﾀﾞｼｮｳｼﾞ"), accounts);

        Assert.Equal(EbCodes.MatchUnknown, result.Status);
        Assert.Contains("2 社", result.Reason);
    }

    [Fact]
    public void 口座まで一致すれば_同じ名義が2社にあっても決まる()
    {
        var accounts = new List<PartnerAccount>
        {
            Account("P001", "ﾔﾏﾀﾞｼｮｳｼﾞ", "1234567"),
            Account("P002", "ﾔﾏﾀﾞｼｮｳｼﾞ", "7654321"),
        };

        var result = EbImportService.Match(Line("ﾔﾏﾀﾞｼｮｳｼﾞ", "1234567"), accounts);

        Assert.Equal(EbCodes.MatchAuto, result.Status);
        Assert.Equal("P001", result.PartnerCode);
    }

    [Fact]
    public void 口座番号の先頭の0は_無視して比べる()
    {
        // ファイルによって 0 埋めの有無が違う
        var accounts = new List<PartnerAccount> { Account("P001", "ﾔﾏﾀﾞｼｮｳｼﾞ", "1234567") };

        var result = EbImportService.Match(Line("ﾔﾏﾀﾞｼｮｳｼﾞ", "01234567"), accounts);

        Assert.Equal(EbCodes.MatchAuto, result.Status);
    }

    [Fact]
    public void 使用しない名義は_一致させない()
    {
        var accounts = new List<PartnerAccount> { Account("P001", "ﾔﾏﾀﾞｼｮｳｼﾞ") };
        accounts[0].IsActive = false;

        Assert.Equal(EbCodes.MatchUnknown, EbImportService.Match(Line("ﾔﾏﾀﾞｼｮｳｼﾞ"), accounts).Status);
    }

    [Fact]
    public void 振込依頼人名が空なら_不明にする()
    {
        var accounts = new List<PartnerAccount> { Account("P001", "ﾔﾏﾀﾞｼｮｳｼﾞ") };

        var result = EbImportService.Match(Line("   "), accounts);

        Assert.Equal(EbCodes.MatchUnknown, result.Status);
        Assert.Contains("振込依頼人名", result.Reason);
    }

    [Fact]
    public void コード値の名前が_すべて付いている()
    {
        foreach (var s in new[] { EbCodes.MatchAuto, EbCodes.MatchConfirmed, EbCodes.MatchUnknown,
                                  EbCodes.MatchIgnored, EbCodes.MatchDone })
        {
            Assert.NotEqual(s, EbCodes.MatchStatusName(s));
        }

        foreach (var (key, name) in EbCodes.DataTargets.Concat(EbCodes.HeaderTargets))
        {
            Assert.Equal(name, EbCodes.TargetName(key));
        }
    }

    [Fact]
    public void 明細とヘッダーで_選べる受け皿が分かれている()
    {
        var data = EbCodes.TargetsFor(EbCodes.RecordData).Select(t => t.Key).ToList();
        var header = EbCodes.TargetsFor(EbCodes.RecordHeader).Select(t => t.Key).ToList();

        Assert.Contains(EbCodes.PayerName, data);
        Assert.DoesNotContain(EbCodes.SelfAccountNo, data);
        Assert.Contains(EbCodes.SelfAccountNo, header);
    }
}

/// <summary>
/// 実データベースに対する検証。
/// SQL Server に接続できない環境ではスキップする。
/// </summary>
public sealed class EbDatabaseTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(AppSettings.Load().ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static EbImportService Service()
    {
        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var invoice = new InvoiceService(db, audit, master);
        return new EbImportService(db, audit, master, invoice,
            new ReceiptService(db, audit, master, invoice));
    }

    [SkippableFact]
    public void 既定の取込形式が_2つ入っている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var formats = Service().ListFormats(activeOnly: false);

        Assert.Contains(formats, f => f.FormatCode == "ZENGIN200");
        Assert.Contains(formats, f => f.FormatCode == "CSV_STD");
    }

    [SkippableFact]
    public void どの形式も_保存できる状態になっている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var service = Service();
        var bad = new List<string>();

        foreach (var f in service.ListFormats(activeOnly: false))
        {
            var errors = service.ValidateFormat(f).Where(i => i.IsError).ToList();
            if (errors.Count > 0)
                bad.Add($"{f.FormatCode} : {string.Join(" / ", errors.Select(e => e.Message))}");
        }

        Assert.True(bad.Count == 0, string.Join(" / ", bad));
    }

    [SkippableFact]
    public void 固定長の形式は_桁が重なっていない()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* 桁の重なりは、黙って間違った値を拾う。
           既定として配るものは、必ず重なっていない状態にしておく。 */
        var overlaps = new List<string>();

        foreach (var f in Service().ListFormats(activeOnly: false).Where(f => f.IsFixedLength))
        {
            foreach (var group in f.Fields.GroupBy(x => x.RecordType))
            {
                var sorted = group.OrderBy(x => x.StartPos).ToList();
                for (var i = 1; i < sorted.Count; i++)
                {
                    if (sorted[i].StartPos <= sorted[i - 1].EndPos)
                        overlaps.Add($"{f.FormatCode} : {sorted[i - 1].FieldName} と {sorted[i].FieldName}");
                }
            }
        }

        Assert.True(overlaps.Count == 0, string.Join(" / ", overlaps));
    }

    [SkippableFact]
    public void 登録済みの名義は_いまの正規化と食い違っていない()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* 正規化の規則を変えたのに、保存済みの値を作り直していないと、
           突合できない名義が残る。それをここで見つける。 */
        var stale = Service().ListAccounts(activeOnly: false)
            .Where(a => a.NormalizedName != PayerNameMatcher.Normalize(a.PayerName))
            .Select(a => $"{a.PartnerCode} {a.PayerName} : {a.NormalizedName} ≠ {PayerNameMatcher.Normalize(a.PayerName)}")
            .ToList();

        Assert.True(stale.Count == 0, "正規化の形が古いままの名義 : " + string.Join(" / ", stale));
    }

    [SkippableFact]
    public void 同じ名義が_2つの取引先に登録されていない()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        // 登録されていると、その名義の入金が永遠に不明のままになる
        var duplicated = Service().ListAccounts()
            .Where(a => !a.HasAccount)
            .GroupBy(a => a.NormalizedName, StringComparer.Ordinal)
            .Where(g => g.Select(a => a.PartnerCode).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.True(duplicated.Count == 0, "重複している名義 : " + string.Join(", ", duplicated));
    }
}

/// <summary>
/// 入金伝票を作ったあとの状態の検証。
///
/// 入金は外部キーで行に結び付くため、入金の画面から消そうとすると止まる。
/// EB の画面から取り消すと結び付きが外れ、行は「確定」に戻って作り直せる。
/// </summary>
public sealed class EbReceiptStateTests
{
    private static EbLine Line(string status, int? receiptId) => new()
    {
        MatchStatus = status,
        ReceiptId = receiptId,
        PartnerCode = "P001",
        Amount = 100000m,
    };

    [Fact]
    public void 入金を作った行は_もう作れない()
    {
        Assert.False(Line(EbCodes.MatchDone, 10).CanCreateReceipt);
        Assert.Equal("入金済", Line(EbCodes.MatchDone, 10).MatchStatusName);
    }

    [Fact]
    public void 入金を取り消した行は_確定に戻って作り直せる()
    {
        /* 外部キーが ON DELETE SET NULL なので、入金を消すと結び付きだけ外れる。
           「入金済なのに伝票が無い」という見え方にならないよう、確定として扱う。 */
        var line = Line(EbCodes.MatchDone, null);

        Assert.True(line.CanCreateReceipt);
        Assert.Equal("確定", line.MatchStatusName);
    }

    [Fact]
    public void 不明と対象外の行は_入金を作れない()
    {
        Assert.False(Line(EbCodes.MatchUnknown, null).CanCreateReceipt);
        Assert.False(Line(EbCodes.MatchIgnored, null).CanCreateReceipt);
    }

    [Fact]
    public void 取引先が決まっていない行は_入金を作れない()
    {
        var line = Line(EbCodes.MatchAuto, null);
        line.PartnerCode = null;

        Assert.False(line.CanCreateReceipt);
    }

    [Fact]
    public void 金額が0の行は_入金を作れない()
    {
        var line = Line(EbCodes.MatchAuto, null);
        line.Amount = 0m;

        Assert.False(line.CanCreateReceipt);
    }
}
