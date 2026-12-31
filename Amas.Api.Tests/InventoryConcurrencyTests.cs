using Amas.Domain.Core;
using Amas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Amas.Api.Tests;

public sealed class InventoryConcurrencyTests
{
    [Fact]
    public async Task ConcurrentStockUpdates_RejectStaleWrite()
    {
        var options = new DbContextOptionsBuilder<AmasDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var item = new InventoryItem { Name = "Prueba", Sku = "TEST", Type = "Supply", Unit = "unidad", CurrentStock = 10 };
        await using (var seed = new AmasDbContext(options)) { seed.InventoryItems.Add(item); await seed.SaveChangesAsync(); }
        await using var first = new AmasDbContext(options);
        await using var second = new AmasDbContext(options);
        var a = await first.InventoryItems.SingleAsync();
        var b = await second.InventoryItems.SingleAsync();
        a.CurrentStock -= 3;
        b.CurrentStock -= 4;
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await using var verify = new AmasDbContext(options);
        Assert.Equal(7, (await verify.InventoryItems.SingleAsync()).CurrentStock);
    }

    [Fact]
    public async Task ConcurrentInvoiceConfirmation_RejectsStaleState()
    {
        var options = new DbContextOptionsBuilder<AmasDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using (var seed = new AmasDbContext(options))
        {
            seed.InventoryInvoiceImports.Add(new InventoryInvoiceImport { Status = "ReadyToConfirm" });
            await seed.SaveChangesAsync();
        }
        await using var first = new AmasDbContext(options);
        await using var second = new AmasDbContext(options);
        var a = await first.InventoryInvoiceImports.SingleAsync();
        var b = await second.InventoryInvoiceImports.SingleAsync();
        a.Status = "Confirmed";
        b.Status = "Confirmed";
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
}
