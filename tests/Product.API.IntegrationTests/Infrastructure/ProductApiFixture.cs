using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Product.API.Data;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Product.API.IntegrationTests.Infrastructure.ProductApiFixture))]

namespace Product.API.IntegrationTests.Infrastructure;

/// <summary>
/// One real PostgreSQL container and one in-process Product.API for the whole test assembly.
/// </summary>
public sealed class ProductApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();

        // Applies the real migrations; ProductDbContext's UseAsyncSeeding then inserts the seed products.
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
        await db.Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("Chaos:Enabled", "false");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
