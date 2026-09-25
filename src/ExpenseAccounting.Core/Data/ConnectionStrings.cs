using Microsoft.Data.SqlClient;

namespace ExpenseAccounting.Core.Data;

/// <summary>
/// 接続文字列の組み替え。
///
/// グループ会社対応では「同じ接続の、データベース名だけが違う」形で
/// 会社を切り替える。会社ごとに SQL Server のインスタンスを分けたい場合は
/// サーバー名も差し替えられるようにしてある。
/// </summary>
public static class ConnectionStrings
{
    /// <summary>データベース名だけを差し替える。</summary>
    public static string WithDatabase(string connectionString, string database)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database };
        return b.ConnectionString;
    }

    /// <summary>接続先インスタンスだけを差し替える。</summary>
    public static string WithServer(string connectionString, string server)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { DataSource = server };
        return b.ConnectionString;
    }

    /// <summary>サーバーとデータベースをまとめて差し替える。server が空なら元のまま。</summary>
    public static string For(string connectionString, string? server, string database)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database };
        if (!string.IsNullOrWhiteSpace(server)) b.DataSource = server;
        return b.ConnectionString;
    }

    public static string DatabaseOf(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString).InitialCatalog;

    public static string ServerOf(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString).DataSource;

    /// <summary>画面やログに出す用の短い説明。資格情報は含めない。</summary>
    public static string Describe(string connectionString)
    {
        var b = new SqlConnectionStringBuilder(connectionString);
        return $"{b.DataSource} / {b.InitialCatalog}";
    }
}
