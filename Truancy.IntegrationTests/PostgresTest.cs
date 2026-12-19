using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Truancy.Tests;

public abstract class PostgresTest : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    protected DbContextOptions<SemesterDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("TRUANCY_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _container = new PostgreSqlBuilder("postgres:16").Build();
            await _container.StartAsync();
            connectionString = _container.GetConnectionString();
        }
        else
        {
            connectionString = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = $"truancy_test_{Guid.NewGuid():N}"
            }.ConnectionString;
        }

        _options = new DbContextOptionsBuilder<SemesterDbContext>().UseNpgsql(connectionString).Options;
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        else if (_options is not null)
        {
            await using var database = new SemesterDbContext(_options);
            await database.Database.EnsureDeletedAsync();
        }
    }
}
