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
public sealed class OrdersEndpointTests(AmasApiFactory factory) : IClassFixture<AmasApiFactory>
{
    [Fact]
    public async Task OrderLifecycle_DeductsOnce_AndCancellationRestoresOnce()
    {
        var dbName = Guid.NewGuid().ToString();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => {
            s.RemoveAll<AmasDbContext>(); s.RemoveAll<DbContextOptions<AmasDbContext>>(); s.RemoveAll<IDbContextOptionsConfiguration<AmasDbContext>>();
            var connection = Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
            s.AddDbContext<AmasDbContext>(o => { if (connection is null) o.UseInMemoryDatabase(dbName); else o.UseNpgsql(connection); });
        }));
        using var client=app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/orders")).StatusCode);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",TestJwt.CreateToken(["inventory.read"]));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/orders")).StatusCode);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",TestJwt.CreateToken());
        Guid customerId, itemId, legacyId;
        using (var scope=app.Services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<AmasDbContext>();
            var customer=new Customer { FullName="Cliente prueba", Phone=Guid.NewGuid().ToString() };
            var item=new InventoryItem { Name="Camiseta", Sku=Guid.NewGuid().ToString(), Type="Product", Unit="unidad", CurrentStock=8, IsActive=true };
            var legacySeed=new Order { Customer=customer, Status="Pending", Total=123 };
            db.AddRange(customer,item,legacySeed); await db.SaveChangesAsync(); customerId=customer.Id; itemId=item.Id; legacyId=legacySeed.Id;
        }
        var orderId=Guid.NewGuid();
        var request=new OrderCreateRequest(orderId,customerId,"WhatsApp",new DateOnly(2027,2,10),null,
            [new(itemId,"Camiseta",2,45000),new(null,"Diseño",1,25000)]);
        Assert.Equal(HttpStatusCode.Created,(await client.PostAsJsonAsync("/api/v1/orders",request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync("/api/v1/orders",request)).StatusCode);
        var edited=await client.PutAsJsonAsync($"/api/v1/orders/{orderId}",request with { Notes = "Regalo" });
        Assert.True(edited.IsSuccessStatusCode);
        var editedOrder=(await edited.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync($"/api/v1/orders/{orderId}",request with { Notes = "Cambio obsoleto" })).StatusCode);
        var rescheduled=await client.PutAsJsonAsync($"/api/v1/orders/{orderId}/delivery-date",new OrderDeliveryDateRequest(new DateOnly(2027,2,11),editedOrder.UpdatedAt));
        Assert.Equal(HttpStatusCode.OK,rescheduled.StatusCode);
        var scheduledOrder=(await rescheduled.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        await Verify(8,0);
        var confirmed=await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",new OrderStatusRequest("Confirmed",null,ExpectedUpdatedAt:scheduledOrder.UpdatedAt));
        Assert.True(confirmed.StatusCode == HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        var confirmedOrder=(await confirmed.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",new OrderStatusRequest("Confirmed",null))).StatusCode);
        await Verify(6,1);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",new OrderStatusRequest("Cancelled",null,ExpectedUpdatedAt:confirmedOrder.UpdatedAt))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",new OrderStatusRequest("Cancelled",null,true,confirmedOrder.UpdatedAt))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",new OrderStatusRequest("Cancelled",null,true))).StatusCode);
        await Verify(8,2);
        var list=await client.GetFromJsonAsync<ApiResponse<List<OrderDto>>>("/api/v1/orders");
        var order=list!.Data!.Single(x=>x.Id==orderId);
        Assert.Equal(115000,order.Total); Assert.Equal(5,order.History.Count); Assert.Equal("Cliente prueba",order.CustomerName); Assert.Equal(new DateOnly(2027,2,11),order.DeliveryDate);
        var legacy=list.Data!.Single(x=>x.Id==legacyId);
        Assert.Equal("Anterior",legacy.Source); Assert.Equal("Cliente prueba",legacy.CustomerName);
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync($"/api/v1/orders/{legacyId}/status",new OrderStatusRequest("Confirmed",null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PutAsJsonAsync($"/api/v1/customers/{customerId}",new CustomerRequest("Cliente actualizado", Guid.NewGuid().ToString(), null))).StatusCode);
        var afterCustomerUpdate=await client.GetFromJsonAsync<ApiResponse<List<OrderDto>>>("/api/v1/orders");
        Assert.Equal("Cliente prueba",afterCustomerUpdate!.Data!.Single(x=>x.Id==orderId).CustomerName);
        var secondId=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created,(await client.PostAsJsonAsync("/api/v1/orders",request with { Id=secondId })).StatusCode);
        var secondConfirmed=await client.PostAsJsonAsync($"/api/v1/orders/{secondId}/status",new OrderStatusRequest("Confirmed",null));
        Assert.Equal(HttpStatusCode.OK,secondConfirmed.StatusCode);
        var secondOrder=(await secondConfirmed.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync($"/api/v1/orders/{secondId}/status",new OrderStatusRequest("Cancelled",null,false,secondOrder.UpdatedAt))).StatusCode);
        await Verify(6,3);
        async Task Verify(decimal stock,int movements) { using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<AmasDbContext>(); Assert.Equal(stock,(await db.InventoryItems.SingleAsync(i=>i.Id==itemId)).CurrentStock); Assert.Equal(movements,await db.InventoryMovements.CountAsync(m=>m.InventoryItemId==itemId)); }
    }
    [Fact]
    public async Task InsufficientStock_DoesNotPartiallyDeduct()
    {
        var dbName=Guid.NewGuid().ToString();
        using var app=factory.WithWebHostBuilder(b=>b.ConfigureTestServices(s=>{
            s.RemoveAll<AmasDbContext>(); s.RemoveAll<DbContextOptions<AmasDbContext>>(); s.RemoveAll<IDbContextOptionsConfiguration<AmasDbContext>>();
            var connection=Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
            s.AddDbContext<AmasDbContext>(o=>{if(connection is null)o.UseInMemoryDatabase(dbName);else o.UseNpgsql(connection);});
        }));
        using var client=app.CreateClient(); client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",TestJwt.CreateToken());
        var customer=new Customer{FullName="Cliente",Phone=Guid.NewGuid().ToString()};
        var a=new InventoryItem{Name="A",Sku=Guid.NewGuid().ToString(),Type="Supply",Unit="u",CurrentStock=10,IsActive=true};
        var b=new InventoryItem{Name="B",Sku=Guid.NewGuid().ToString(),Type="Supply",Unit="u",CurrentStock=1,IsActive=true};
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<AmasDbContext>(); db.AddRange(customer,a,b);await db.SaveChangesAsync();}
        var id=Guid.NewGuid(); var request=new OrderCreateRequest(id,customer.Id,"Manual",null,null,[new(a.Id,"A",3,1),new(b.Id,"B",2,1)]);
        Assert.Equal(HttpStatusCode.Created,(await client.PostAsJsonAsync("/api/v1/orders",request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync($"/api/v1/orders/{id}/status",new OrderStatusRequest("Confirmed",null))).StatusCode);
        using var check=app.Services.CreateScope(); var verify=check.ServiceProvider.GetRequiredService<AmasDbContext>();
        Assert.Equal(10,(await verify.InventoryItems.SingleAsync(x=>x.Id==a.Id)).CurrentStock); Assert.Equal(1,(await verify.InventoryItems.SingleAsync(x=>x.Id==b.Id)).CurrentStock);
        Assert.Equal(0,await verify.InventoryMovements.CountAsync(x=>x.InventoryItemId==a.Id || x.InventoryItemId==b.Id));
        Assert.Equal("Draft",(await verify.Orders.SingleAsync(x=>x.Id==id)).Status);
    }
    [Fact]
    public async Task SimultaneousConfirmation_RecordsOnlyOneMovement()
    {
        var connection=Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
        if (connection is null) return; // This assertion relies on real transactional PostgreSQL behavior.
        using var app=factory.WithWebHostBuilder(b=>b.ConfigureTestServices(s=>{
            s.RemoveAll<AmasDbContext>(); s.RemoveAll<DbContextOptions<AmasDbContext>>(); s.RemoveAll<IDbContextOptionsConfiguration<AmasDbContext>>();
            s.AddDbContext<AmasDbContext>(o=>o.UseNpgsql(connection));
        }));
        using var client=app.CreateClient(); client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",TestJwt.CreateToken());
        var customer=new Customer{FullName="Concurrencia",Phone=Guid.NewGuid().ToString()};
        var item=new InventoryItem{Name="Existencia",Sku=Guid.NewGuid().ToString(),Type="Product",Unit="u",CurrentStock=10,IsActive=true};
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<AmasDbContext>();db.AddRange(customer,item);await db.SaveChangesAsync();}
        var id=Guid.NewGuid();var request=new OrderCreateRequest(id,customer.Id,"Manual",null,null,[new(item.Id,"Existencia",3,1)]);
        Assert.Equal(HttpStatusCode.Created,(await client.PostAsJsonAsync("/api/v1/orders",request)).StatusCode);
        var responses=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>client.PostAsJsonAsync($"/api/v1/orders/{id}/status",new OrderStatusRequest("Confirmed",null))));
        Assert.Contains(responses,r=>r.StatusCode==HttpStatusCode.OK);
        Assert.All(responses,r=>Assert.True(r.StatusCode==HttpStatusCode.OK || r.StatusCode==HttpStatusCode.Conflict));
        using var scope2=app.Services.CreateScope();var verify=scope2.ServiceProvider.GetRequiredService<AmasDbContext>();
        Assert.Equal(7,(await verify.InventoryItems.SingleAsync(x=>x.Id==item.Id)).CurrentStock);
        Assert.Equal(1,await verify.InventoryMovements.CountAsync(x=>x.InventoryItemId==item.Id));
        Assert.Equal(1,await verify.OrderStatusHistory.CountAsync(x=>x.OrderId==id && x.Status=="Confirmed"));
    }

}
