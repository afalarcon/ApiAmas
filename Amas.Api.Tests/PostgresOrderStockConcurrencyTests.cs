using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amas.Api.Controllers;
using Amas.Domain.Core;
using Amas.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Amas.Api.Tests;

public sealed class PostgresOrderStockConcurrencyTests(AmasApiFactory factory) : IClassFixture<AmasApiFactory>
{
    [Fact]
    public async Task DifferentContexts_StaleStockUpdateIsRejected()
    {
        var connection = Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
        if (connection is null) return; // PostgreSQL integration test; run explicitly with isolated database.
        var options = new DbContextOptionsBuilder<AmasDbContext>().UseNpgsql(connection).Options;
        var item = new InventoryItem { Name = "Actualización aislada", Sku = Guid.NewGuid().ToString(), Type = "Supply", Unit = "u", CurrentStock = 10, IsActive = true };
        await using (var seed = new AmasDbContext(options)) { seed.InventoryItems.Add(item); await seed.SaveChangesAsync(); }
        await using var first = new AmasDbContext(options);
        await using var second = new AmasDbContext(options);
        var a = await first.InventoryItems.SingleAsync(x => x.Id == item.Id);
        var b = await second.InventoryItems.SingleAsync(x => x.Id == item.Id);
        a.CurrentStock -= 3;
        b.CurrentStock -= 4;
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await using var verify = new AmasDbContext(options);
        Assert.Equal(7, (await verify.InventoryItems.SingleAsync(x => x.Id == item.Id)).CurrentStock);
    }

    [Fact]
    public async Task DifferentOrders_CompetingForStock_OnlyOneSucceeds()
    {
        var connection = Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
        if (connection is null) return; // PostgreSQL integration test; run explicitly with isolated database.
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<AmasDbContext>();
            services.RemoveAll<DbContextOptions<AmasDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AmasDbContext>>();
            services.AddDbContext<AmasDbContext>(options => options.UseNpgsql(connection));
        }));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());
        var customer = new Customer { FullName = "Concurrencia aislada", Phone = Guid.NewGuid().ToString() };
        var item = new InventoryItem { Name = "Existencia aislada", Sku = Guid.NewGuid().ToString(), Type = "Product", Unit = "u", CurrentStock = 10, IsActive = true };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AmasDbContext>();
            db.AddRange(customer, item);
            await db.SaveChangesAsync();
        }
        var orderIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        foreach (var id in orderIds)
        {
            var order = new OrderCreateRequest(id, customer.Id, "Manual", null, null, [new(item.Id, item.Name, 7, 1)]);
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/orders", order)).StatusCode);
        }
        var results = await Task.WhenAll(orderIds.Select(id =>
            client.PostAsJsonAsync($"/api/v1/orders/{id}/status", new OrderStatusRequest("Confirmed", null))));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
        using var verification = app.Services.CreateScope();
        var dbVerify = verification.ServiceProvider.GetRequiredService<AmasDbContext>();
        Assert.Equal(3, (await dbVerify.InventoryItems.SingleAsync(x => x.Id == item.Id)).CurrentStock);
        Assert.Equal(1, await dbVerify.InventoryMovements.CountAsync(x => x.InventoryItemId == item.Id));
        Assert.Equal(1, await dbVerify.Orders.CountAsync(x => orderIds.Contains(x.Id) && x.Status == "Confirmed"));
        Assert.Equal(1, await dbVerify.Orders.CountAsync(x => orderIds.Contains(x.Id) && x.Status == "Draft"));
    }
}
