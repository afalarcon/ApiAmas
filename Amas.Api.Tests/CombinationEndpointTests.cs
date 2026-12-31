using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amas.Api.Contracts;
using Amas.Application.Abstractions;
using Amas.Application.Combinations;
using Amas.Domain.Core;
using Amas.Infrastructure.Persistence;
using Amas.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Amas.Api.Tests;

public sealed class CombinationEndpointTests(AmasApiFactory baseFactory) : IClassFixture<AmasApiFactory>
{
    private WebApplicationFactory<Program> Factory()
    {
        var database = $"combinations-{Guid.NewGuid():N}";
        return baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<AmasDbContext>();
            services.AddScoped(_ => new AmasDbContext(new DbContextOptionsBuilder<AmasDbContext>().UseInMemoryDatabase(database).Options));
            services.RemoveAll<IProductRepository>();
            services.AddScoped<IProductRepository, ProductRepository>();
            services.RemoveAll<IImageStorage>();
            services.AddSingleton<IImageStorage, RecordingImageStorage>();
        }));
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory, string[]? permissions = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(permissions));
        return client;
    }

    private static MultipartFormDataContent Form(string kind = "packaging", Guid? productId = null, string mode = "icon", bool active = true, Guid? revision = null, byte[]? image = null, string icon = "box")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(kind), "kind" }, { new StringContent("Caja prueba"), "name" },
            { new StringContent("caja"), "packagingType" }, { new StringContent(mode), "visualMode" },
            { new StringContent(icon), "icon" }, { new StringContent(active.ToString()), "isActive" },
            { new StringContent("0"), "sortOrder" }
        };
        if (productId.HasValue) form.Add(new StringContent(productId.ToString()!), "productId");
        if (revision.HasValue) form.Add(new StringContent(revision.ToString()!), "revision");
        if (image is not null)
        {
            var bytes = new ByteArrayContent(image);
            bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(bytes, "image", "individual.png");
        }
        return form;
    }

    [Fact]
    public async Task Admin_RequiresAuthenticationAndActualContentPermissions()
    {
        using var factory = Factory();
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/combinations/admin/options")).StatusCode);
        using var noPermissions = Client(factory, []);
        Assert.Equal(HttpStatusCode.Forbidden, (await noPermissions.GetAsync("/api/v1/combinations/admin/options")).StatusCode);
        using var reader = Client(factory, ["content.read"]);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/combinations/admin/options")).StatusCode);
        using var form = Form();
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("/api/v1/combinations/admin/options", form)).StatusCode);
    }

    [Fact]
    public async Task IconPackaging_IsPublicWithoutDownloadingAStoredPhoto_AndCanBeHidden()
    {
        using var factory = Factory();
        using var client = Client(factory);
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1cAAAAASUVORK5CYII=");
        using var create = Form(mode: "image", image: image);
        var created = await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", create));
        using var icon = Form(revision: created.Revision);
        var updated = await SaveDto(await client.PutAsync($"/api/v1/combinations/admin/options/{created.Id}", icon));
        Assert.NotNull(updated.ImageUrl); // Original derivative remains available for future editing.
        var page = await Page(factory, "kind=packaging");
        Assert.Null(Assert.Single(page.Items).ImageUrl);
        Assert.Equal("icon", page.Items[0].VisualMode);
        using var hide = Form(active: false, revision: updated.Revision);
        await SaveDto(await client.PutAsync($"/api/v1/combinations/admin/options/{created.Id}", hide));
        Assert.Empty((await Page(factory, "kind=packaging")).Items);
    }

    [Fact]
    public async Task IndividualProduct_RequiresPhoto_AndPreservesOriginalCatalogImage()
    {
        using var factory = Factory();
        var product = new Product { Name = new string('A', 180), Slug = "source", IsActive = true };
        product.Images.Add(new ProductImage { Url = "/media/catalog-original.png", IsPrimary = true, SortOrder = 1 });
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AmasDbContext>();
            db.Products.Add(product); await db.SaveChangesAsync();
        }
        using var client = Client(factory);
        using var missing = Form("product", product.Id, "image");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/combinations/admin/options", missing)).StatusCode);
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1cAAAAASUVORK5CYII=");
        using var create = Form("product", product.Id, "image", image: image);
        var option = await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", create));
        Assert.Equal(product.Id, option.ProductId);
        Assert.StartsWith("/media/combinations/", option.ImageUrl);
        using var duplicate = Form("product", product.Id, "image", image: image);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/v1/combinations/admin/options", duplicate)).StatusCode);
        using var scope2 = factory.Services.CreateScope();
        var context = scope2.ServiceProvider.GetRequiredService<AmasDbContext>();
        Assert.Equal("/media/catalog-original.png", (await context.ProductImages.SingleAsync()).Url);
        Assert.Single((await Page(factory, "kind=product")).Items);
        (await context.Products.SingleAsync()).IsActive = false;
        await context.SaveChangesAsync();
        Assert.Empty((await Page(factory, "kind=product")).Items);
    }

    [Fact]
    public async Task PublicPagination_IsBoundedOrderedAndExcludesDraftsAndMissingPhotos()
    {
        using var factory = Factory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AmasDbContext>();
            for (var i = 0; i < 14; i++) db.CombinationOptions.Add(new() { Kind = "packaging", Name = $"Caja {i}", PackagingType = "caja", VisualMode = "icon", IsActive = true, SortOrder = i });
            db.CombinationOptions.Add(new() { Kind = "packaging", Name = "Draft", VisualMode = "icon", IsActive = false });
            db.CombinationOptions.Add(new() { Kind = "packaging", Name = "No photo", VisualMode = "image", IsActive = true });
            await db.SaveChangesAsync();
        }
        var first = await Page(factory, "kind=packaging&page=1&pageSize=12&packagingType=caja");
        var second = await Page(factory, "kind=packaging&page=2&pageSize=12&packagingType=caja");
        Assert.Equal(12, first.Items.Count); Assert.True(first.HasMore);
        Assert.Equal(2, second.Items.Count); Assert.False(second.HasMore);
        Assert.Equal("Caja 0", first.Items[0].Name);
        Assert.Empty(first.Items.Select(x => x.Id).Intersect(second.Items.Select(x => x.Id)));
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/combinations/options?pageSize=500")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentEditor_CannotOverwriteTheSavedRevision()
    {
        using var factory = Factory(); using var client = Client(factory);
        using var create = Form();
        var option = await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", create));
        using var current = Form(revision: option.Revision, active: false);
        await SaveDto(await client.PutAsync($"/api/v1/combinations/admin/options/{option.Id}", current));
        using var stale = Form(revision: option.Revision);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsync($"/api/v1/combinations/admin/options/{option.Id}", stale)).StatusCode);
        Assert.Empty((await Page(factory, "kind=packaging")).Items);
    }

    [Theory]
    [InlineData("<svg>script</svg>")]
    [InlineData("<html>not an image</html>")]
    public async Task RejectsForgedImagesBeforeStorage(string fake)
    {
        using var factory = Factory(); using var client = Client(factory);
        using var form = Form(mode: "image", image: System.Text.Encoding.UTF8.GetBytes(fake));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/combinations/admin/options", form)).StatusCode);
        Assert.Empty((await Page(factory, "kind=packaging")).Items);
        Assert.Equal(0, ((RecordingImageStorage)factory.Services.GetRequiredService<IImageStorage>()).Writes);
    }

    [Fact]
    public async Task RejectsUnknownIconsAndOversizedUploads()
    {
        using var factory = Factory(); using var client = Client(factory);
        using var unknown = Form(icon: "untrusted-css-class");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/combinations/admin/options", unknown)).StatusCode);
        using var oversized = Form(mode: "image", image: new byte[CombinationRules.MaxImageBytes + 1]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/combinations/admin/options", oversized)).StatusCode);
        Assert.Equal(0, ((RecordingImageStorage)factory.Services.GetRequiredService<IImageStorage>()).Writes);
    }

    [Fact]
    public async Task Delete_RequiresWritePermissionAndCurrentRevision_AndPreservesCatalog()
    {
        using var factory = Factory();
        var product = new Product { Name = "Agenda", Slug = "agenda-delete-test", IsActive = true };
        product.Images.Add(new ProductImage { Url = "/media/original-kept.png", IsPrimary = true, SortOrder = 3 });
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AmasDbContext>();
            db.Products.Add(product);
            await db.SaveChangesAsync();
        }
        using var client = Client(factory);
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1cAAAAASUVORK5CYII=");
        using var create = Form("product", product.Id, "image", image: image);
        var option = await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", create));
        var url = $"/api/v1/combinations/admin/options/{option.Id}?revision={option.Revision}";
        using var anonymous = factory.CreateClient();
        using var reader = Client(factory, ["content.read"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/v1/combinations/admin/options/{option.Id}?revision={Guid.NewGuid()}")).StatusCode);
        Assert.Single((await Page(factory, "kind=product")).Items);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(url)).StatusCode);
        Assert.Empty((await Page(factory, "kind=product")).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(url)).StatusCode);
        using var scope2 = factory.Services.CreateScope();
        var context = scope2.ServiceProvider.GetRequiredService<AmasDbContext>();
        Assert.Equal(product.Id, (await context.Products.SingleAsync()).Id);
        var original = await context.ProductImages.SingleAsync();
        Assert.Equal("/media/original-kept.png", original.Url);
        Assert.True(original.IsPrimary);
        Assert.Equal(3, original.SortOrder);
        Assert.Empty(await context.CombinationOptions.ToListAsync());
        using var recreate = Form("product", product.Id, "image", image: image);
        await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", recreate));
    }

    [Fact]
    public async Task DeletePackaging_RejectsAnOldRevisionAfterInactivation()
    {
        using var factory = Factory(); using var client = Client(factory);
        using var create = Form();
        var option = await SaveDto(await client.PostAsync("/api/v1/combinations/admin/options", create));
        using var hide = Form(active: false, revision: option.Revision);
        var inactive = await SaveDto(await client.PutAsync($"/api/v1/combinations/admin/options/{option.Id}", hide));
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/v1/combinations/admin/options/{option.Id}?revision={option.Revision}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/v1/combinations/admin/options/{option.Id}")).StatusCode);
        using var reactivate = Form(revision: inactive.Revision);
        var active = await SaveDto(await client.PutAsync($"/api/v1/combinations/admin/options/{option.Id}", reactivate));
        Assert.Single((await Page(factory, "kind=packaging")).Items);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/v1/combinations/admin/options/{option.Id}?revision={active.Revision}")).StatusCode);
        Assert.Empty((await Page(factory, "kind=packaging")).Items);
    }

    [Fact]
    public async Task ProductGallery_ReordersRejectsForeignIdsAndRemovesWithoutLosingCover()
    {
        using var factory = Factory();
        using var client = Client(factory);
        var product = new Product { Name = "Gallery", Slug = "gallery", IsActive = true };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AmasDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync();
        const string url = "/api/v1/combinations/admin/options";
        using var create = Form("product", product.Id, "image");
        create.Add(new StringContent("new,new"), "galleryOrder");
        for (int i = 0; i < 2; i++)
        {
            var file = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1cAAAAASUVORK5CYII="));
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            create.Add(file, "images", $"image{i}.png");
        }
        var item = await SaveDto(await client.PostAsync(url, create));
        Assert.Equal(2, item.Images.Count);
        var a = item.Images[0];
        var b = item.Images[1];
        Assert.Equal(a.Url, item.ImageUrl);
        async Task<HttpResponseMessage> Edit(string order)
        {
            using var edit = Form("product", product.Id, "image", revision: item.Revision);
            edit.Add(new StringContent(order), "galleryOrder");
            return await client.PutAsync($"{url}/{item.Id}", edit);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Edit(Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Edit($"{a.Id},{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Edit("empty")).StatusCode);
        item = await SaveDto(await Edit($"{b.Id},{a.Id}"));
        Assert.Equal(b.Url, item.ImageUrl);
        Assert.Equal(b.Id, (await Page(factory, "kind=product")).Items.Single().Images.First().Id);
        item = await SaveDto(await Edit(a.Id.ToString()));
        Assert.Equal(a.Id, Assert.Single(item.Images).Id);
        Assert.Equal(a.Url, item.ImageUrl);
        Assert.Single(await db.Set<CombinationOptionImage>().ToListAsync());
        Assert.Equal(2, ((RecordingImageStorage)factory.Services.GetRequiredService<IImageStorage>()).Writes);
    }

    private static async Task<CombinationOptionDto> SaveDto(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<CombinationOptionDto>>())!.Data!;
    }
    private static async Task<CombinationPageDto> Page(WebApplicationFactory<Program> factory, string query)
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync($"/api/v1/combinations/options?{query}");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<CombinationPageDto>>())!.Data!;
    }
    private sealed class RecordingImageStorage : IImageStorage
    {
        public int Writes { get; private set; }
        public Task<StoredImageFile> SaveAsync(ImageStorageRequest request, CancellationToken ct)
        {
            Writes++;
            return Task.FromResult(new StoredImageFile($"/media/{request.Container}/{Writes}.png", $"{request.Container}/{Writes}.png", "Test", $"{Writes}.png", request.ContentType, request.SizeBytes));
        }
    }
}
