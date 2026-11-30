using Npgsql;

namespace Fenwick.Api.Data;

/// <summary>
/// Resolves the Postgres connection string, translating Railway's <c>DATABASE_URL</c>
/// (a <c>postgres://user:pass@host:port/db</c> URL) into the keyword format Npgsql expects.
/// </summary>
public static class ConnectionStringHelper
{
    public static string Resolve(IConfiguration configuration)
    {
        var databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (!string.IsNullOrWhiteSpace(databaseUrl))
        {
            return FromDatabaseUrl(databaseUrl);
        }

        return configuration.GetConnectionString("FenwickDb")
            ?? throw new InvalidOperationException(
                "No database connection string found. Set DATABASE_URL or ConnectionStrings:FenwickDb.");
    }

    /// <summary>Converts a <c>postgres://</c> / <c>postgresql://</c> URL to an Npgsql connection string.</summary>
    public static string FromDatabaseUrl(string databaseUrl)
    {
        var uri = new Uri(databaseUrl);
        var userInfo = uri.UserInfo.Split(':', 2);
        var host = uri.Host;
        var isLocal = host is "localhost" or "127.0.0.1" or "::1";

        var csb = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty,
            // Managed Postgres (e.g. Railway) requires TLS; local and CI Postgres have none.
            SslMode = isLocal ? SslMode.Prefer : SslMode.Require
        };

        return csb.ConnectionString;
    }
}
