using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Fenwick.Api.Data;

/// <summary>
/// Lets <c>dotnet ef</c> build the context at design time without a running app or live database.
/// The connection string here is only used to select the provider for migration generation.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FenwickDbContext>
{
    public FenwickDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } url
            ? ConnectionStringHelper.FromDatabaseUrl(url)
            : "Host=localhost;Port=5432;Database=fenwick_dev;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<FenwickDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new FenwickDbContext(options);
    }
}
