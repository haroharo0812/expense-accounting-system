using System.Data;
using Microsoft.Data.SqlClient;

namespace ExpenseAccounting.Core.Data;

/// <summary>
/// ADO.NET の薄いラッパー。
/// パラメータ化クエリのみを提供し、文字列連結による SQL 組み立ては行わない。
/// </summary>
public sealed class Database
{
    private readonly string _connectionString;

    public Database(string connectionString)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    public string ConnectionString => _connectionString;

    public SqlConnection OpenConnection()
    {
        var con = new SqlConnection(_connectionString);
        con.Open();
        return con;
    }

    /// <summary>接続確認。失敗時は例外メッセージを返す。</summary>
    public string? TestConnection()
    {
        try
        {
            using var con = OpenConnection();
            using var cmd = new SqlCommand("SELECT 1", con);
            cmd.ExecuteScalar();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static SqlCommand CreateCommand(SqlConnection con, string sql, SqlTransaction? tx, params (string Name, object? Value)[] parameters)
    {
        var cmd = new SqlCommand(sql, con, tx) { CommandTimeout = 120 };
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return cmd;
    }

    /*----------------------------------------------------------------
     * 接続を内部で開閉する簡易 API
     *--------------------------------------------------------------*/

    public List<T> Query<T>(string sql, Func<SqlDataReader, T> map, params (string, object?)[] parameters)
    {
        using var con = OpenConnection();
        return Query(con, null, sql, map, parameters);
    }

    public T? QueryFirst<T>(string sql, Func<SqlDataReader, T> map, params (string, object?)[] parameters)
    {
        using var con = OpenConnection();
        return QueryFirst(con, null, sql, map, parameters);
    }

    public int Execute(string sql, params (string, object?)[] parameters)
    {
        using var con = OpenConnection();
        using var cmd = CreateCommand(con, sql, null, parameters);
        return cmd.ExecuteNonQuery();
    }

    public object? Scalar(string sql, params (string, object?)[] parameters)
    {
        using var con = OpenConnection();
        return Scalar(con, null, sql, parameters);
    }

    /*----------------------------------------------------------------
     * 既存の接続 / トランザクションを使う API
     *--------------------------------------------------------------*/

    public static List<T> Query<T>(SqlConnection con, SqlTransaction? tx, string sql, Func<SqlDataReader, T> map, params (string, object?)[] parameters)
    {
        var list = new List<T>();
        using var cmd = CreateCommand(con, sql, tx, parameters);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(map(reader));
        }
        return list;
    }

    public static T? QueryFirst<T>(SqlConnection con, SqlTransaction? tx, string sql, Func<SqlDataReader, T> map, params (string, object?)[] parameters)
    {
        using var cmd = CreateCommand(con, sql, tx, parameters);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? map(reader) : default;
    }

    public static int Execute(SqlConnection con, SqlTransaction? tx, string sql, params (string, object?)[] parameters)
    {
        using var cmd = CreateCommand(con, sql, tx, parameters);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqlConnection con, SqlTransaction? tx, string sql, params (string, object?)[] parameters)
    {
        using var cmd = CreateCommand(con, sql, tx, parameters);
        var v = cmd.ExecuteScalar();
        return v == DBNull.Value ? null : v;
    }

    /*----------------------------------------------------------------
     * トランザクション
     *--------------------------------------------------------------*/

    public void InTransaction(Action<SqlConnection, SqlTransaction> body)
    {
        InTransaction<object?>((con, tx) => { body(con, tx); return null; });
    }

    public T InTransaction<T>(Func<SqlConnection, SqlTransaction, T> body)
    {
        using var con = OpenConnection();
        using var tx = con.BeginTransaction(IsolationLevel.ReadCommitted);
        try
        {
            var result = body(con, tx);
            tx.Commit();
            return result;
        }
        catch
        {
            try { tx.Rollback(); } catch { /* 既にロールバック済み */ }
            throw;
        }
    }

    /*----------------------------------------------------------------
     * SqlDataReader 読み出しヘルパー
     *--------------------------------------------------------------*/

    public static string GetString(SqlDataReader r, string name) => r.GetString(r.GetOrdinal(name));

    public static string? GetStringOrNull(SqlDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    public static int GetInt(SqlDataReader r, string name) => r.GetInt32(r.GetOrdinal(name));

    public static int? GetIntOrNull(SqlDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetInt32(i);
    }

    public static long GetLong(SqlDataReader r, string name) => r.GetInt64(r.GetOrdinal(name));

    public static decimal GetDecimal(SqlDataReader r, string name) => r.GetDecimal(r.GetOrdinal(name));

    public static decimal? GetDecimalOrNull(SqlDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetDecimal(i);
    }

    public static bool GetBool(SqlDataReader r, string name) => r.GetBoolean(r.GetOrdinal(name));

    public static DateTime GetDate(SqlDataReader r, string name) => r.GetDateTime(r.GetOrdinal(name));

    public static DateTime? GetDateOrNull(SqlDataReader r, string name)
    {
        var i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetDateTime(i);
    }

    public static byte GetByte(SqlDataReader r, string name) => r.GetByte(r.GetOrdinal(name));

    public static byte[] GetBytes(SqlDataReader r, string name) => (byte[])r[r.GetOrdinal(name)];

    public static char GetChar(SqlDataReader r, string name)
    {
        var s = r.GetString(r.GetOrdinal(name));
        return s.Length > 0 ? s[0] : ' ';
    }
}
