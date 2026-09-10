using System.Text;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class ZenginWriterTests
{
    private static ZenginHeader SampleHeader => new()
    {
        RequestorCode = "1234567890",
        RequestorName = "ｻﾝﾌﾟﾙｸｳﾁｮｳｾﾂﾋﾞ(ｶ",
        TransferDate = new DateTime(2026, 9, 25),
        BankCode = "0001",
        BankName = "ﾐｽﾞﾎ",
        BranchCode = "001",
        BranchName = "ﾎﾝﾃﾝ",
        AccountType = "1",
        AccountNo = "1234567",
    };

    private static ZenginRecord SampleRecord => new()
    {
        BankCode = "0005",
        BankName = "ﾐﾂｲｽﾐﾄﾓ",
        BranchCode = "123",
        BranchName = "ｼﾌﾞﾔ",
        AccountType = "1",
        AccountNo = "2000002",
        PayeeName = "ﾔﾏﾀﾞ ｲﾁﾛｳ",
        Amount = 9320m,
        CustomerCode1 = "PAY-202609-0001",
    };

    private static List<string> BuildLines(int recordCount = 1)
    {
        var records = Enumerable.Range(0, recordCount).Select(_ => SampleRecord).ToList();
        var text = ZenginWriter.Build(SampleHeader, records);
        return text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    [Fact]
    public void 全レコードが120バイト固定長になる()
    {
        var lines = BuildLines(3);
        var sjis = ZenginWriter.ShiftJis;

        Assert.Equal(6, lines.Count);   // ヘッダ + データ3 + トレーラ + エンド
        foreach (var line in lines)
        {
            Assert.Equal(120, sjis.GetByteCount(line));
        }
    }

    [Fact]
    public void レコード区分が仕様どおりに並ぶ()
    {
        var lines = BuildLines(2);

        Assert.Equal('1', lines[0][0]);   // ヘッダ
        Assert.Equal('2', lines[1][0]);   // データ
        Assert.Equal('2', lines[2][0]);
        Assert.Equal('8', lines[3][0]);   // トレーラ
        Assert.Equal('9', lines[4][0]);   // エンド
    }

    [Fact]
    public void ヘッダに種別コード21と取組日が入る()
    {
        var header = BuildLines()[0];

        Assert.Equal("21", header.Substring(1, 2));
        Assert.Equal("0", header.Substring(3, 1));
        Assert.Equal("1234567890", header.Substring(4, 10));
        Assert.Equal("0925", header.Substring(54, 4));   // 取組日 MMDD
    }

    [Fact]
    public void データレコードの金額は右詰めゼロ埋め10桁になる()
    {
        var data = BuildLines()[1];

        Assert.Equal("0005", data.Substring(1, 4));
        Assert.Equal("123", data.Substring(20, 3));
        Assert.Equal("2000002", data.Substring(43, 7));
        Assert.Equal("0000009320", data.Substring(80, 10));
    }

    [Fact]
    public void トレーラに件数と合計金額が入る()
    {
        var lines = BuildLines(3);
        var trailer = lines[^2];

        Assert.Equal("000003", trailer.Substring(1, 6));
        Assert.Equal("000000027960", trailer.Substring(7, 12));   // 9320 * 3
    }

    [Theory]
    [InlineData("ヤマダ", "ﾔﾏﾀﾞ")]
    [InlineData("カブシキガイシャ", "ｶﾌﾞｼｷｶﾞｲｼﾔ")]   // 拗音は大文字に変換する
    [InlineData("やまだ", "ﾔﾏﾀﾞ")]
    [InlineData("ヴィラ", "ｳﾞｲﾗ")]
    [InlineData("ａｂｃ", "ABC")]
    [InlineData("株式会社", "    ")]          // 変換できない漢字は空白
    [InlineData("ﾀﾅｶ ｼﾞﾛｳ", "ﾀﾅｶ ｼﾞﾛｳ")]
    public void 全角カナや小書き文字を全銀で使える文字に変換する(string input, string expected)
    {
        Assert.Equal(expected, ZenginWriter.ToHalfWidthKana(input));
    }

    [Theory]
    [InlineData("キャッシュ", "ｷﾔﾂｼﾕ")]
    [InlineData("ジョウホウ", "ｼﾞﾖｳﾎｳ")]
    [InlineData("ファイル", "ﾌｱｲﾙ")]
    public void 拗音促音は全銀の慣行にあわせて大文字に変換する(string input, string expected)
    {
        Assert.Equal(expected, ZenginWriter.ToHalfWidthKana(input));
    }

    [Fact]
    public void カナ項目は指定桁で切り詰め左詰めされる()
    {
        var s = ZenginWriter.Kana("ヤマダイチロウ", 10);

        Assert.Equal(10, s.Length);
        Assert.StartsWith("ﾔﾏﾀﾞ", s);
        Assert.EndsWith(" ", s);
    }

    [Fact]
    public void ファイルはShiftJISで書き出される()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zengin_test_{Guid.NewGuid():N}.txt");
        try
        {
            ZenginWriter.WriteFile(path, SampleHeader, new[] { SampleRecord });

            var bytes = File.ReadAllBytes(path);
            Assert.Equal((120 + 2) * 4, bytes.Length);   // 4レコード × (120 + CRLF)

            var text = ZenginWriter.ShiftJis.GetString(bytes);
            Assert.StartsWith("121", text);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
