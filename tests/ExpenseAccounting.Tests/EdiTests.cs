using System.Text;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class EdiFileReaderTests
{
    private static EdiInterface CsvDef(params (string Target, int Col, string Type, string? Format)[] fields)
    {
        var def = new EdiInterface
        {
            InterfaceCode = "TEST",
            FileFormat = EdiCodes.FormatCsv,
            FileEncoding = EdiCodes.EncodingUtf8,
            HasHeaderLine = true,
            DataType = EdiCodes.DataPurchaseOrder,
        };

        var no = 1;
        foreach (var (target, col, type, format) in fields)
        {
            def.Fields.Add(new EdiField
            {
                FieldNo = no,
                DisplayOrder = no,
                FieldName = target,
                TargetField = target,
                ColumnIndex = col,
                DataType = type,
                FieldFormat = format,
            });
            no++;
        }
        return def;
    }

    private static string WriteTemp(string content, Encoding? encoding = null)
    {
        var path = Path.Combine(Path.GetTempPath(), "edi_" + Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllText(path, content, encoding ?? new UTF8Encoding(false));
        return path;
    }

    /*================================================================
     * 区切りの解釈
     *==============================================================*/

    [Fact]
    public void 単純なカンマ区切りを分割する()
    {
        Assert.Equal(new[] { "A", "B", "C" }, EdiFileReader.SplitDelimited("A,B,C", ',', '"'));
    }

    [Fact]
    public void 囲み文字の中の区切り文字は分割しない()
    {
        Assert.Equal(new[] { "A", "B,C", "D" }, EdiFileReader.SplitDelimited("A,\"B,C\",D", ',', '"'));
    }

    [Fact]
    public void 二重にした囲み文字は1文字として扱う()
    {
        Assert.Equal(new[] { "A", "B\"C" }, EdiFileReader.SplitDelimited("A,\"B\"\"C\"", ',', '"'));
    }

    [Fact]
    public void 空の項目も列として残す()
    {
        Assert.Equal(new[] { "A", "", "C" }, EdiFileReader.SplitDelimited("A,,C", ',', '"'));
    }

    [Fact]
    public void タブ区切りも扱える()
    {
        Assert.Equal(new[] { "A", "B", "C" }, EdiFileReader.SplitDelimited("A\tB\tC", '\t', '"'));
    }

    /*================================================================
     * 読み取り
     *==============================================================*/

    [Fact]
    public void 見出し行を読み飛ばして本体だけを取り出す()
    {
        var def = CsvDef((EdiCodes.Target.ExternalNo, 0, EdiCodes.TypeString, null));
        var path = WriteTemp("伝票番号\nA001\nA002\n");
        try
        {
            var records = EdiFileReader.Read(path, def);
            Assert.Equal(2, records.Count);
            Assert.Equal("A001", records[0].Text(EdiCodes.Target.ExternalNo));

            // 行番号はファイル内の実際の位置を指す (見出しを 1 行目とする)
            Assert.Equal(2, records[0].LineNo);
            Assert.Equal(3, records[1].LineNo);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 先頭と末尾の読み飛ばし行を除いて読む()
    {
        var def = CsvDef((EdiCodes.Target.ExternalNo, 0, EdiCodes.TypeString, null));
        def.HasHeaderLine = false;
        def.SkipLines = 1;
        def.SkipFooterLines = 1;

        var path = WriteTemp("HEADER\nA001\nA002\nTRAILER\n");
        try
        {
            var records = EdiFileReader.Read(path, def);
            Assert.Equal(new[] { "A001", "A002" },
                records.Select(r => r.Text(EdiCodes.Target.ExternalNo)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 日付は設定した書式で読み取る()
    {
        var def = CsvDef((EdiCodes.Target.OrderDate, 0, EdiCodes.TypeDate, "yyyyMMdd"));
        var path = WriteTemp("日付\n20260910\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.False(r.HasError);
            Assert.Equal(new DateTime(2026, 9, 10), r.Date(EdiCodes.Target.OrderDate));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 読み取れない日付はエラーになる()
    {
        var def = CsvDef((EdiCodes.Target.OrderDate, 0, EdiCodes.TypeDate, "yyyyMMdd"));
        var path = WriteTemp("日付\nBADDATE\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.True(r.HasError);
            Assert.Contains("日付として読み取れません", r.Errors[0].Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 曖昧な日付は実行環境の地域設定に左右されず拒否する()
    {
        // 「26/09/12」は書式 yyyyMMdd にも不変カルチャの一般形式にも当てはまらない
        var def = CsvDef((EdiCodes.Target.OrderDate, 0, EdiCodes.TypeDate, "yyyyMMdd"));
        var path = WriteTemp("日付\n26/09/12\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.True(r.HasError);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 数値は桁区切りを外して読み取る()
    {
        var def = CsvDef((EdiCodes.Target.UnitPrice, 0, EdiCodes.TypeAmount, null));
        var path = WriteTemp("単価\n\"19,800\"\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.False(r.HasError);
            Assert.Equal(19_800m, r.Decimal(EdiCodes.Target.UnitPrice));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 数値でない値はエラーになる()
    {
        var def = CsvDef((EdiCodes.Target.Quantity, 0, EdiCodes.TypeNumber, null));
        var path = WriteTemp("数量\nたくさん\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.True(r.HasError);
            Assert.Contains("数値として読み取れません", r.Errors[0].Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 必須項目が空ならエラーになる()
    {
        var def = CsvDef((EdiCodes.Target.ItemName, 0, EdiCodes.TypeString, null));
        def.Fields[0].IsRequired = true;

        var path = WriteTemp("品名\n\n \n");
        try
        {
            var records = EdiFileReader.Read(path, def);
            Assert.All(records, r => Assert.True(r.HasError));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 空欄は既定値で補われる()
    {
        var def = CsvDef(
            (EdiCodes.Target.ItemName, 0, EdiCodes.TypeString, null),
            (EdiCodes.Target.TaxCode, 1, EdiCodes.TypeString, null));
        def.Fields[1].DefaultValue = "T10";

        var path = WriteTemp("品名,税区分\nテスト品,\n");
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.False(r.HasError);
            Assert.Equal("T10", r.Text(EdiCodes.Target.TaxCode));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 空行は読み飛ばす()
    {
        var def = CsvDef((EdiCodes.Target.ExternalNo, 0, EdiCodes.TypeString, null));
        var path = WriteTemp("伝票番号\nA001\n\n   \nA002\n");
        try
        {
            var records = EdiFileReader.Read(path, def);
            Assert.Equal(new[] { "A001", "A002" },
                records.Select(r => r.Text(EdiCodes.Target.ExternalNo)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 固定長は開始位置と文字数で切り出す()
    {
        var def = new EdiInterface
        {
            FileFormat = EdiCodes.FormatFixed,
            FileEncoding = EdiCodes.EncodingShiftJis,
            DataType = EdiCodes.DataOrderReceipt,
        };
        def.Fields.Add(new EdiField
        {
            FieldNo = 1, DisplayOrder = 1, FieldName = "発注番号",
            TargetField = EdiCodes.Target.OrderNo, StartPos = 1, FieldLength = 20,
            DataType = EdiCodes.TypeString,
        });
        def.Fields.Add(new EdiField
        {
            FieldNo = 2, DisplayOrder = 2, FieldName = "検収日",
            TargetField = EdiCodes.Target.ReceivedDate, StartPos = 21, FieldLength = 8,
            DataType = EdiCodes.TypeDate, FieldFormat = "yyyyMMdd",
        });

        var path = Path.Combine(Path.GetTempPath(), "edi_" + Guid.NewGuid().ToString("N") + ".txt");
        var line = "PO-202609-0001".PadRight(20) + "20260918";
        File.WriteAllLines(path, new[] { line }, EdiFileReader.ResolveEncoding(EdiCodes.EncodingShiftJis));

        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.False(r.HasError);
            Assert.Equal("PO-202609-0001", r.Text(EdiCodes.Target.OrderNo));
            Assert.Equal(new DateTime(2026, 9, 18), r.Date(EdiCodes.Target.ReceivedDate));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 行が短くても取れる範囲だけ切り出す()
    {
        var def = new EdiInterface { FileFormat = EdiCodes.FormatFixed, DataType = EdiCodes.DataOrderReceipt };
        def.Fields.Add(new EdiField
        {
            FieldNo = 1, DisplayOrder = 1, FieldName = "メモ",
            TargetField = EdiCodes.Target.ReceiptNote, StartPos = 5, FieldLength = 40,
            DataType = EdiCodes.TypeString,
        });

        var path = Path.Combine(Path.GetTempPath(), "edi_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllLines(path, new[] { "1234ABC" });
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.Equal("ABC", r.Text(EdiCodes.Target.ReceiptNote));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ShiftJisのファイルを読める()
    {
        var def = CsvDef((EdiCodes.Target.ItemName, 0, EdiCodes.TypeString, null));
        def.FileEncoding = EdiCodes.EncodingShiftJis;

        var path = Path.Combine(Path.GetTempPath(), "edi_" + Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllText(path, "品名\nデジタル風量計\n", EdiFileReader.ResolveEncoding(EdiCodes.EncodingShiftJis));
        try
        {
            var r = EdiFileReader.Read(path, def).Single();
            Assert.Equal("デジタル風量計", r.Text(EdiCodes.Target.ItemName));
        }
        finally { File.Delete(path); }
    }
}

public class EdiScheduleTests
{
    private static EdiInterface Interval(int minutes) => new()
    {
        ScheduleType = EdiCodes.ScheduleInterval,
        IntervalMinutes = minutes,
    };

    [Fact]
    public void 一定間隔は前回の終了時刻から次回を決める()
    {
        var from = new DateTime(2026, 9, 7, 20, 0, 0);
        Assert.Equal(from.AddMinutes(60), EdiService.CalculateNextRun(Interval(60), from));
        Assert.Equal(from.AddMinutes(15), EdiService.CalculateNextRun(Interval(15), from));
    }

    [Fact]
    public void 毎日実行は当日の時刻を過ぎていれば翌日になる()
    {
        var def = new EdiInterface
        {
            ScheduleType = EdiCodes.ScheduleDaily,
            DailyTime = new TimeSpan(7, 0, 0),
        };

        // 朝 6 時に実行 → 当日 7 時
        Assert.Equal(new DateTime(2026, 9, 7, 7, 0, 0),
            EdiService.CalculateNextRun(def, new DateTime(2026, 9, 7, 6, 0, 0)));

        // 夜 20 時に実行 → 翌日 7 時
        Assert.Equal(new DateTime(2026, 9, 8, 7, 0, 0),
            EdiService.CalculateNextRun(def, new DateTime(2026, 9, 7, 20, 0, 0)));
    }

    [Fact]
    public void 手動のみは次回予定を持たない()
    {
        var def = new EdiInterface { ScheduleType = EdiCodes.ScheduleManual };
        Assert.Null(EdiService.CalculateNextRun(def, DateTime.Now));
    }

    [Fact]
    public void 間隔が未設定なら60分として扱う()
    {
        var def = new EdiInterface { ScheduleType = EdiCodes.ScheduleInterval };
        var from = new DateTime(2026, 9, 7, 20, 0, 0);
        Assert.Equal(from.AddMinutes(60), EdiService.CalculateNextRun(def, from));
    }

    [Fact]
    public void スケジュールの表示文言を組み立てる()
    {
        Assert.Equal("60 分ごと", Interval(60).ScheduleText);
        Assert.Equal("手動のみ", new EdiInterface().ScheduleText);
        Assert.Equal("毎日 07:00", new EdiInterface
        {
            ScheduleType = EdiCodes.ScheduleDaily,
            DailyTime = new TimeSpan(7, 0, 0),
        }.ScheduleText);
    }
}

public class EdiInterfaceModelTests
{
    [Fact]
    public void 実装済みの取得方法とデータ種別だけ実行できる()
    {
        var ok = new EdiInterface
        {
            Direction = EdiCodes.Inbound,
            SourceType = EdiCodes.SourceLocalFolder,
            DataType = EdiCodes.DataPurchaseOrder,
        };
        Assert.Null(ok.Unsupported());

        var ftp = new EdiInterface
        {
            Direction = EdiCodes.Inbound,
            SourceType = EdiCodes.SourceSftp,
            DataType = EdiCodes.DataPurchaseOrder,
        };
        Assert.Contains("拡張枠", ftp.Unsupported());

        var outbound = new EdiInterface
        {
            Direction = EdiCodes.Outbound,
            SourceType = EdiCodes.SourceLocalFolder,
            DataType = EdiCodes.DataPurchaseOrder,
        };
        Assert.Contains("送信", outbound.Unsupported());
    }

    [Fact]
    public void 区切り文字は形式と設定から決まる()
    {
        Assert.Equal(',', new EdiInterface { FileFormat = EdiCodes.FormatCsv }.EffectiveDelimiter);
        Assert.Equal('\t', new EdiInterface { FileFormat = EdiCodes.FormatTsv }.EffectiveDelimiter);
        Assert.Equal('|', new EdiInterface { FileFormat = EdiCodes.FormatCsv, Delimiter = "|" }.EffectiveDelimiter);
        Assert.Equal('"', new EdiInterface().EffectiveQuote);
        Assert.Equal('\'', new EdiInterface { QuoteChar = "'" }.EffectiveQuote);
    }

    [Fact]
    public void 通知先はカンマでもセミコロンでも区切れる()
    {
        var def = new EdiInterface { NotifyEmail = "a@example.com, b@example.com; c@example.com" };
        Assert.Equal(new[] { "a@example.com", "b@example.com", "c@example.com" }, def.NotifyAddresses);
        Assert.Empty(new EdiInterface().NotifyAddresses);
    }

    [Fact]
    public void データ種別ごとの必須の取り込み先が決まっている()
    {
        var order = EdiCodes.Target.For(EdiCodes.DataPurchaseOrder).Where(t => t.Required).Select(t => t.Field).ToList();
        Assert.Contains(EdiCodes.Target.ExternalNo, order);
        Assert.Contains(EdiCodes.Target.PartnerCode, order);
        Assert.Contains(EdiCodes.Target.ItemName, order);
        Assert.Contains(EdiCodes.Target.UnitPrice, order);

        var receipt = EdiCodes.Target.For(EdiCodes.DataOrderReceipt).Where(t => t.Required).Select(t => t.Field).ToList();
        Assert.Equal(new[] { EdiCodes.Target.OrderNo, EdiCodes.Target.ReceivedDate }, receipt);
    }

    [Fact]
    public void 項目の位置を表示できる()
    {
        Assert.Equal("3 列目", new EdiField { ColumnIndex = 2 }.PositionText);
        Assert.Equal("21 文字目から 8 文字", new EdiField { StartPos = 21, FieldLength = 8 }.PositionText);
        Assert.Equal("", new EdiField().PositionText);
    }

    [Fact]
    public void 実行結果の判定に使う状態を返す()
    {
        Assert.True(new EdiJobLog { Status = EdiCodes.StatusFailed }.IsFailure);
        Assert.True(new EdiJobLog { Status = EdiCodes.StatusPartial }.IsFailure);
        Assert.False(new EdiJobLog { Status = EdiCodes.StatusSuccess }.IsFailure);
    }
}

public class MailNotifierTests
{
    [Fact]
    public void 未設定なら送信せずに理由を返す()
    {
        var notifier = new MailNotifier(new AppSettings());
        Assert.False(notifier.IsConfigured);

        var result = notifier.Send(new[] { "a@example.com" }, "件名", "本文");
        Assert.False(result.Sent);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void 宛先が空なら送信しない()
    {
        var settings = new AppSettings
        {
            Smtp = new SmtpSettings { Enabled = true, Host = "smtp.example.com", FromAddress = "from@example.com" },
        };
        var notifier = new MailNotifier(settings);
        Assert.True(notifier.IsConfigured);

        var result = notifier.Send(Array.Empty<string>(), "件名", "本文");
        Assert.False(result.Sent);
        Assert.Contains("メールアドレス", result.ErrorMessage);
    }

    [Fact]
    public void ホストと差出人がそろって初めて有効になる()
    {
        Assert.NotNull(new SmtpSettings { Enabled = true, FromAddress = "a@example.com" }.Describe());
        Assert.NotNull(new SmtpSettings { Enabled = true, Host = "smtp.example.com" }.Describe());
        Assert.Null(new SmtpSettings
        {
            Enabled = true, Host = "smtp.example.com", FromAddress = "a@example.com",
        }.Describe());
    }

    [Fact]
    public void 通知の本文に件数とエラーの中身が入る()
    {
        var def = new EdiInterface
        {
            InterfaceCode = "EDI-PO-01",
            InterfaceName = "発注データ",
            DataType = EdiCodes.DataPurchaseOrder,
            SourcePath = @"C:\edi\inbox",
            FilePattern = "PO_*.csv",
        };

        var job = new EdiJobLog
        {
            InterfaceCode = def.InterfaceCode,
            TriggeredBy = EdiCodes.TriggerSchedule,
            StartedAt = new DateTime(2026, 9, 7, 7, 0, 0),
            FinishedAt = new DateTime(2026, 9, 7, 7, 0, 3),
            Status = EdiCodes.StatusPartial,
            FileCount = 1, RecordCount = 6, SuccessCount = 4, ErrorCount = 2,
            Message = "1 ファイル / 6 行 : 取込 4 件, エラー 2 件",
        };
        job.Files.Add(new EdiFileLog
        {
            FileName = "PO_20260907.csv",
            Status = EdiCodes.StatusPartial,
            RecordCount = 6, SuccessCount = 4, ErrorCount = 2,
            Errors =
            {
                new EdiError { LineNo = 3, FieldName = "取引先コード", Message = "マスタにありません。" },
                new EdiError { LineNo = 5, FieldName = "数量", Message = "数値として読み取れません。" },
            },
        });

        var body = EdiService.BuildNotificationBody(def, job);

        Assert.Contains("発注データ (EDI-PO-01)", body);
        Assert.Contains("一部エラー", body);
        Assert.Contains("スケジュール", body);
        Assert.Contains("PO_20260907.csv", body);
        Assert.Contains("3 行目 [取引先コード] : マスタにありません。", body);
        Assert.Contains("5 行目 [数量] : 数値として読み取れません。", body);
    }
}
