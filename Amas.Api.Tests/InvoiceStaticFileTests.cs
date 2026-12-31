using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace Amas.Api.Tests;

public sealed class InvoiceStaticFileTests(AmasApiFactory factory) : IClassFixture<AmasApiFactory>
{
    [Fact]
    public async Task InvoiceFile_RequiresInvoicePermission_AndIsNotPubliclyCached()
    {
        var name = Guid.NewGuid().ToString("N") + ".pdf";
        var directory = Path.Combine(Path.GetTempPath(), "amas-api-tests-media", "inventory", "invoices", "test");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        await File.WriteAllTextAsync(path, "isolated test file");
        try
        {
            using var client = factory.CreateClient();
            var url = "/media/inventory/invoices/test/" + name;
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["users.read"]));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(["inventory.invoices.read"]));
            var allowed = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            Assert.Contains("no-store", allowed.Headers.CacheControl!.ToString());
            Assert.DoesNotContain("public", allowed.Headers.CacheControl.ToString());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RegularPublicImages_RemainAccessible()
    {
        var name = Guid.NewGuid().ToString("N") + ".png";
        var directory = Path.Combine(Path.GetTempPath(), "amas-api-tests-media", "products", "test");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        await File.WriteAllTextAsync(path, "isolated test image");
        try
        {
            using var client = factory.CreateClient();
            var response = await client.GetAsync("/media/products/test/" + name);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl!.Public);
        }
        finally { File.Delete(path); }
    }
}
