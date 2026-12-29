using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amas.Api.Controllers;
using Amas.Domain.Core;
using Amas.Domain.Identity;
using Amas.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Amas.Api.Tests;
public sealed class OrderAssigneeTests(AmasApiFactory factory) : IClassFixture<AmasApiFactory>
{
    [Fact]
    public async Task Assignment_ValidatesUsers_RecordsChanges_AndPreservesOldClients()
    {
        var dbName=Guid.NewGuid().ToString();
        using var app=factory.WithWebHostBuilder(b=>b.ConfigureTestServices(s=>{
            s.RemoveAll<AmasDbContext>(); s.RemoveAll<DbContextOptions<AmasDbContext>>(); s.RemoveAll<IDbContextOptionsConfiguration<AmasDbContext>>();
            var connection=Environment.GetEnvironmentVariable("AMAS_ORDERS_TEST_POSTGRES");
            s.AddDbContext<AmasDbContext>(o=>{if(connection is null)o.UseInMemoryDatabase(dbName);else o.UseNpgsql(connection);});
        }));
        using var client=app.CreateClient(); client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",TestJwt.CreateToken());
        var customer=new Customer{FullName="Cliente",Phone=Guid.NewGuid().ToString()};
        var first=new User{FullName="Ana Responsable",Email=Guid.NewGuid()+"@example.invalid",PasswordHash="test-only",IsActive=true};
        var second=new User{FullName="Luis Responsable",Email=Guid.NewGuid()+"@example.invalid",PasswordHash="test-only",IsActive=true};
        var inactive=new User{FullName="Inactivo",Email=Guid.NewGuid()+"@example.invalid",PasswordHash="test-only",IsActive=false};
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<AmasDbContext>();db.AddRange(customer,first,second,inactive);await db.SaveChangesAsync();}
        var id=Guid.NewGuid();
        var request=new OrderCreateRequest(id,customer.Id,"Manual",null,null,[new(null,"Servicio",1,100)],AssignedUserId:first.Id);
        var created=await client.PostAsJsonAsync("/api/v1/orders",request);
        Assert.Equal(HttpStatusCode.Created,created.StatusCode);
        var createdOrder=(await created.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(first.Id,createdOrder.AssignedUserId); Assert.Equal("Ana Responsable",createdOrder.AssignedUserName);
        var oldClientEdit=await client.PutAsJsonAsync($"/api/v1/orders/{id}",request with { AssignedUserId=null, Notes="Editado" });
        Assert.Equal(HttpStatusCode.OK,oldClientEdit.StatusCode);
        var edited=(await oldClientEdit.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(first.Id,edited.AssignedUserId);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PutAsJsonAsync($"/api/v1/orders/{id}/assignee",new OrderAssigneeRequest(inactive.Id,edited.UpdatedAt))).StatusCode);
        var changed=await client.PutAsJsonAsync($"/api/v1/orders/{id}/assignee",new OrderAssigneeRequest(second.Id,edited.UpdatedAt));
        Assert.Equal(HttpStatusCode.OK,changed.StatusCode);
        var updated=(await changed.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Equal(second.Id,updated.AssignedUserId); Assert.Equal("Luis Responsable",updated.AssignedUserName);
        Assert.Contains(updated.History, h=>h.Note!=null && h.Note.Contains("Ana Responsable") && h.Note.Contains("Luis Responsable"));
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync($"/api/v1/orders/{id}/assignee",new OrderAssigneeRequest(null,edited.UpdatedAt))).StatusCode);
        var cleared=await client.PutAsJsonAsync($"/api/v1/orders/{id}/assignee",new OrderAssigneeRequest(null,updated.UpdatedAt));
        Assert.Equal(HttpStatusCode.OK,cleared.StatusCode);
        var noAssignee=(await cleared.Content.ReadFromJsonAsync<ApiResponse<OrderDto>>())!.Data!;
        Assert.Null(noAssignee.AssignedUserId); Assert.Null(noAssignee.AssignedUserName);
        var retrieved=await client.GetFromJsonAsync<ApiResponse<OrderDto>>($"/api/v1/orders/{id}");
        Assert.Null(retrieved!.Data!.AssignedUserId);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync($"/api/v1/orders/{id}/status",new OrderStatusRequest("Cancelled",null,ExpectedUpdatedAt:noAssignee.UpdatedAt))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync($"/api/v1/orders/{id}/assignee",new OrderAssigneeRequest(first.Id))).StatusCode);
    }
}
