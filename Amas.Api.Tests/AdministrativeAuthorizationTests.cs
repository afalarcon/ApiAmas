using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;

namespace Amas.Api.Tests;

public sealed class AdministrativeAuthorizationTests : IClassFixture<AmasApiFactory>
{
    private readonly AmasApiFactory factory;
    public AdministrativeAuthorizationTests(AmasApiFactory factory) => this.factory = factory;

    public static IEnumerable<object[]> SensitiveWrites()
    {
        const string id = "11111111-1111-1111-1111-111111111111";
        yield return ["POST", "/api/v1/identity/users"];
        yield return ["PUT", $"/api/v1/identity/users/{id}"];
        yield return ["POST", "/api/v1/identity/roles"];
        yield return ["PUT", $"/api/v1/identity/roles/{id}"];
        yield return ["POST", "/api/v1/products"];
        yield return ["PUT", $"/api/v1/products/{id}"];
        yield return ["DELETE", $"/api/v1/products/{id}"];
        yield return ["POST", "/api/v1/categories"];
        yield return ["PUT", $"/api/v1/categories/{id}"];
        yield return ["DELETE", $"/api/v1/categories/{id}"];
        yield return ["POST", $"/api/v1/categories/{id}/products/{id}"];
        yield return ["PUT", $"/api/v1/categories/{id}/products/reorder"];
        yield return ["DELETE", $"/api/v1/categories/{id}/products/{id}"];
        yield return ["POST", $"/api/v1/products/{id}/images"];
        yield return ["PUT", $"/api/v1/products/{id}/images/reorder"];
        yield return ["PUT", $"/api/v1/products/{id}/images/{id}/primary"];
        yield return ["DELETE", $"/api/v1/products/{id}/images/{id}"];
        yield return ["POST", $"/api/v1/categories/{id}/images"];
        yield return ["PUT", "/api/v1/configurations/test"];
        yield return ["POST", "/api/v1/suppliers"];
        yield return ["PUT", $"/api/v1/suppliers/{id}"];
        yield return ["POST", "/api/v1/catalogs/cache/warmup"];
    }

    [Theory]
    [MemberData(nameof(SensitiveWrites))]
    public async Task AdministrativeWrites_RejectAnonymousAndUnrelatedPermission(string method, string path)
    {
        using var client = factory.CreateClient();
        async Task<HttpResponseMessage> Send() => await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        { Content = method == "DELETE" ? null : method == "POST" && path.EndsWith("/images")
            ? new MultipartFormDataContent() : JsonContent.Create(new { }) });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send()).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["inventory.read"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send()).StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/v1/identity/users")]
    [InlineData("PUT", "/api/v1/identity/users/11111111-1111-1111-1111-111111111111")]
    [InlineData("POST", "/api/v1/identity/roles")]
    [InlineData("PUT", "/api/v1/identity/roles/11111111-1111-1111-1111-111111111111")]
    public async Task IdentityWrites_RejectDelegatedIdentityPermissions(string method, string path)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["users.create", "users.update", "roles.create", "roles.update"]));
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/identity/users")]
    [InlineData("/api/v1/identity/roles")]
    [InlineData("/api/v1/identity/permissions")]
    public async Task IdentityReads_RequireReadPermissionOrAdministrator(string path)
    {
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["inventory.read"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["users.read"]));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task ProductCreate_AllowsItsSpecificPermission()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["products.create"]));
        var product = new { name = "Producto de prueba", slug = $"prueba-{Guid.NewGuid():N}", description = "Prueba", sku = $"SKU-{Guid.NewGuid():N}", price = 100, isActive = true };
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/products", product)).StatusCode);
    }

    [Fact]
    public async Task IdentityWrite_AdminReachesIdentityService()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken());
        var payload = new { email = "test@example.invalid", fullName = "Usuario de prueba", password = "example-password", isActive = true, roleIds = Array.Empty<Guid>() };
        // The isolated test service returns BadRequest for writes; reaching it proves authorization passed.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/identity/users", payload)).StatusCode);
    }
}
