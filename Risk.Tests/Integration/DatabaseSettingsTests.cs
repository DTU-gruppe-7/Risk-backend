using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Risk.Infrastructure.Persistence;

namespace Risk.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class DatabaseSettingsTests(ApiFixture api)
{
    // JIT compilation cost 100+ ms per query and made the dev database use most of a CPU
    // (task 26). The test runs against a real Postgres and checks the connection the API builds itself.
    [Fact]
    public async Task The_api_connection_has_jit_turned_off()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var jit = await db.Database
            .SqlQueryRaw<string>("SELECT current_setting('jit') AS \"Value\"")
            .SingleAsync();

        Assert.Equal("off", jit);
    }

    // Npgsql's default is 100 connections, but Postgres has only 97 free. In the stress test that gave
    // error 53300, and a pool of 20 gave more throughput on one CPU (task 27).
    [Fact]
    public async Task The_api_connection_pool_is_limited()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var builder = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.Equal(20, builder.MaxPoolSize);
    }
}