namespace NasSystem.IntegrationTests;

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NasSystem.Infrastructure;
using NasSystem.Infrastructure.Persistence;
using Xunit;

public class UserTokenVersionMigrationTests
{
    [Fact]
    public async Task MigrateUserTokenVersionColumn_IsIdempotentAndDefaultsExistingRowsToZero()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"TokenMigration_{Guid.NewGuid():N}.db");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={dbPath};Pooling=False"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddInfrastructureServices(config);
        using var provider = services.BuildServiceProvider();
        try
        {
            var session = provider.GetRequiredService<PalormSessionHolder>();
            var db = await session.GetAsync();
            await db.ExecuteAsync($"CREATE TABLE Users (Id TEXT PRIMARY KEY)");
            await db.ExecuteAsync($"INSERT INTO Users (Id) VALUES ('existing-user')");

            await NasSystem.Infrastructure.DependencyInjection.MigrateUserTokenVersionColumnAsync(db, NullLogger.Instance);
            await NasSystem.Infrastructure.DependencyInjection.MigrateUserTokenVersionColumnAsync(db, NullLogger.Instance);

            var columns = await db.ScalarAsync<long>(
                System.Runtime.CompilerServices.FormattableStringFactory.Create(
                    "SELECT COUNT(*) FROM pragma_table_info('Users') WHERE name = 'TokenVersion'"), false);
            var version = await db.ScalarAsync<long>(
                System.Runtime.CompilerServices.FormattableStringFactory.Create(
                    "SELECT TokenVersion FROM Users WHERE Id = 'existing-user'"), false);
            columns.Should().Be(1);
            version.Should().Be(0);
        }
        finally
        {
            provider.Dispose();
            File.Delete(dbPath);
        }
    }
}
