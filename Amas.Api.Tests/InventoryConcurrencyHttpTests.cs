using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amas.Application.Abstractions;
using Amas.Application.Inventory;
using Amas.Domain.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Amas.Api.Tests;

public sealed class InventoryConcurrencyHttpTests(AmasApiFactory factory) : IClassFixture<AmasApiFactory>
{
    [Fact]
    public async Task ConcurrentWrite_ReturnsConflictWithoutDatabaseDetails()
    {
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IInventoryRepository>();
            services.AddSingleton<IInventoryRepository, ConflictRepository>();
        }));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());
        var response = await client.PostAsJsonAsync("/api/v1/inventory/items",
            new CreateInventoryItemRequest(null, "Prueba", "TEST", "Supply", "unidad", 0, 0, true));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Refresh and try again", body);
        Assert.DoesNotContain("DbUpdateConcurrencyException", body);
    }

    private sealed class ConflictRepository : IInventoryRepository
    {
        public Task<IReadOnlyList<InventoryItem>> ListItemsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InventoryItem>>([]);
        public Task<InventoryItem?> GetItemByIdAsync(Guid id, CancellationToken ct) => Task.FromResult<InventoryItem?>(null);
        public Task<bool> ProductExistsAsync(Guid id, CancellationToken ct) => Task.FromResult(false);
        public Task AddItemAsync(InventoryItem item, CancellationToken ct) => throw new DbUpdateConcurrencyException();
        public Task AddMovementAsync(InventoryMovement movement, CancellationToken ct) => Task.CompletedTask;
        public Task SaveChangesAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
