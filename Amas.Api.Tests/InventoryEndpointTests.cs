using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amas.Application.Inventory;
using Xunit;

namespace Amas.Api.Tests;

public sealed class InventoryEndpointTests : IClassFixture<AmasApiFactory>
{
    private readonly AmasApiFactory factory;

    public InventoryEndpointTests(AmasApiFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task CreateInventoryItem_WithoutJwt_ReturnsUnauthorized()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateInventoryMovement_ExitGreaterThanStock_ReturnsBadRequest()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());

        var created = await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest());
        await AssertSuccessAsync(created);

        var body = await created.Content.ReadFromJsonAsync<ApiResponse<InventoryItemDto>>();
        var itemId = body!.Data!.Id;

        var response = await client.PostAsJsonAsync(
            $"/api/v1/inventory/items/{itemId}/movements",
            new CreateInventoryMovementRequest("Exit", 20, null, "Prueba salida", "test"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateInventoryMovement_EntryAndExit_UpdatesStock()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());

        var created = await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest());
        await AssertSuccessAsync(created);
        var createdBody = await created.Content.ReadFromJsonAsync<ApiResponse<InventoryItemDto>>();
        var itemId = createdBody!.Data!.Id;

        var entry = await client.PostAsJsonAsync(
            $"/api/v1/inventory/items/{itemId}/movements",
            new CreateInventoryMovementRequest("Entry", 5, null, "Compra", "OC-1"));
        await AssertSuccessAsync(entry);

        var exit = await client.PostAsJsonAsync(
            $"/api/v1/inventory/items/{itemId}/movements",
            new CreateInventoryMovementRequest("Exit", 3, null, "Uso", "REQ-1"));
        await AssertSuccessAsync(exit);

        var response = await client.GetFromJsonAsync<ApiResponse<InventoryItemDto>>($"/api/v1/inventory/items/{itemId}");

        Assert.Equal(12, response!.Data!.CurrentStock);
    }


    [Theory]
    [InlineData("/api/v1/inventory/items")]
    [InlineData("/api/v1/inventory/items/00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/v1/inventory/items/00000000-0000-0000-0000-000000000001/movements")]
    [InlineData("/api/v1/inventory/invoices/imports")]
    public async Task InventoryReads_RequireAuthentication(string path)
    {
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task InventoryRead_WithUnrelatedPermission_IsForbidden()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["users.read"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/inventory/items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/inventory/invoices/imports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest())).StatusCode);
    }

    [Fact]
    public async Task InventoryReadPermission_DoesNotGrantWrite()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["inventory.read"]));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/inventory/items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/inventory/invoices/imports")).StatusCode);
    }

    [Fact]
    public async Task InvoicePermission_AllowsItemLookupButNotMovements()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["inventory.invoices.read"]));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/inventory/items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/inventory/items/00000000-0000-0000-0000-000000000001/movements")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/inventory/items", ValidInventoryItemRequest())).StatusCode);
    }

    private static CreateInventoryItemRequest ValidInventoryItemRequest() =>
        new(
            null,
            "Filamento PLA",
            $"PLA-{Guid.NewGuid():N}",
            "Supply",
            "kg",
            10,
            2,
            true);

    private static async Task AssertSuccessAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Expected success, got {response.StatusCode}. Body: {body}");
    }
}

public sealed record ApiResponse<T>(bool Succeeded, T? Data, string? Error);
