using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tread.Data;

/// <summary>Registers the app's data.</summary>
public static class TreadDataServiceCollectionExtensions
{
    /// <summary>The file the database lives in, inside the data folder.</summary>
    public const string DatabaseFileName = "tread.db";

    /// <summary>Registers <see cref="TreadData"/> as a singleton over <c>&lt;dataDirectory&gt;/tread.db</c>. It uses
    /// the registered <see cref="TimeProvider"/> (the system clock when none) for "now" and the local time zone.</summary>
    public static IServiceCollection AddTreadData(this IServiceCollection services, string dataDirectory)
    {
        var path = Path.Combine(Path.GetFullPath(dataDirectory), DatabaseFileName);
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            // Seconds a writer waits for another one (an import chunk) before giving up.
            DefaultTimeout = 30,
        }.ToString();
        services.AddDbContextFactory<TreadDbContext>(options => options.UseSqlite(connection));
        services.AddSingleton(provider => new TreadData(
            provider.GetRequiredService<IDbContextFactory<TreadDbContext>>(),
            path,
            provider.GetService<TimeProvider>() ?? TimeProvider.System,
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        return services;
    }
}
