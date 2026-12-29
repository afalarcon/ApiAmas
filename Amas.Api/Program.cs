using System.Threading.RateLimiting;
using System.Text;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Amas.Api.Configuration;
using Amas.Api.Contracts;
using Amas.Api.Options;
using Amas.Application;
using Amas.Infrastructure;
using Amas.Infrastructure.Redis;
using Amas.Infrastructure.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.FileProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

DotEnv.Load();

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
});

builder.Services.AddControllers();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("inventory.items.read", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
        context.User.HasClaim("permission", "admin.full_access") ||
        context.User.HasClaim("permission", "inventory.read") ||
        context.User.HasClaim("permission", "inventory.invoices.read")));
    options.AddPolicy("inventory.read", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
        context.User.HasClaim("permission", "admin.full_access") ||
        context.User.HasClaim("permission", "inventory.read")));
    options.AddPolicy("inventory.write", policy => policy.RequireAuthenticatedUser().RequireClaim("permission", "admin.full_access"));
    options.AddPolicy("identity.manage", policy => policy.RequireAuthenticatedUser().RequireClaim("permission", "admin.full_access"));
    foreach (var permission in new[] { "users.read", "products.create", "products.update", "products.delete",
        "categories.create", "categories.update", "categories.delete", "images.create", "content.update", "suppliers.read" })
    {
        options.AddPolicy(permission, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
            context.User.HasClaim("permission", "admin.full_access") || context.User.HasClaim("permission", permission)));
    }
    options.AddPolicy("inventory.invoices", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
        context.User.HasClaim("permission", "admin.full_access") ||
        context.User.HasClaim("permission", "inventory.invoices.read")));
    foreach (var access in new[] { (Policy: "combinations.read", Permission: "content.read"), (Policy: "combinations.write", Permission: "content.update") })
    {
        options.AddPolicy(access.Policy, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
            context.User.HasClaim("permission", "admin.full_access") || context.User.HasClaim("permission", access.Permission)));
    }
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste only the JWT token. Swagger will send it as Bearer."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document, null)] = []
    });
});
builder.Services.AddOpenApi();
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.Configure<RateLimitOptions>(builder.Configuration.GetSection("RateLimiting"));

// Forwarded addresses are accepted only from explicitly configured immediate proxies.
builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var value in configuration.GetSection("ForwardedHeaders:TrustedProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(IPAddress.TryParse(value, out var address)
            ? address : throw new InvalidOperationException("Invalid ForwardedHeaders:TrustedProxies entry."));
    foreach (var value in configuration.GetSection("ForwardedHeaders:TrustedNetworks").Get<string[]>() ?? [])
        options.KnownIPNetworks.Add(System.Net.IPNetwork.TryParse(value, out var network)
            ? network : throw new InvalidOperationException("Invalid ForwardedHeaders:TrustedNetworks entry."));
});

var rateLimitOptions = builder.Configuration.GetSection("RateLimiting").Get<RateLimitOptions>() ?? new RateLimitOptions();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            ApiResponse<object>.Failure("Too many requests. Try again later."),
            cancellationToken);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartition(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitOptions.GlobalPermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitOptions.GlobalWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("auth-login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartition(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitOptions.LoginPermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitOptions.LoginWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("contact-public", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            GetClientPartition(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitOptions.ContactPermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitOptions.ContactWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddCors();
builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>().Configure<IConfiguration>((options, configuration) =>
{
    var allowedOrigins = (configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
        .Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
    if (allowedOrigins.Any(value => value == "*"))
        throw new InvalidOperationException("Cors:AllowedOrigins must list explicit origins.");
    options.AddPolicy("AmasCors", policy =>
    {
        // No configured origins means browsers receive no cross-origin permission.
        if (allowedOrigins.Length > 0) policy.WithOrigins(allowedOrigins);
        policy.AllowAnyHeader().AllowAnyMethod();
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.Secret))
{
    throw new InvalidOperationException("Jwt:Secret is required.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret))
        };
    });

var postgres = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required.");
var redisOptions = builder.Configuration.GetSection("Redis").Get<RedisOptions>() ?? new RedisOptions();
var redisConnection = RedisConnectionStringBuilder.Build(redisOptions);

builder.Services.AddHealthChecks()
    .AddNpgSql(postgres, name: "postgres")
    .AddRedis(redisConnection, name: "redis");

var app = builder.Build();

var forwardedOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ForwardedHeadersOptions>>().Value;
// Middleware with no known proxies trusts all senders; never enable it in that configuration.
if (forwardedOptions.KnownProxies.Count > 0 || forwardedOptions.KnownIPNetworks.Count > 0)
    app.UseForwardedHeaders();

app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (DbUpdateConcurrencyException) when (!context.Response.HasStarted)
    {
        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(
            ApiResponse<object>.Failure("The data changed. Refresh and try again."),
            context.RequestAborted);
    }
});


var swaggerEnabled = app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}

var mediaStorageOptions = builder.Configuration.GetSection("MediaStorage").Get<MediaStorageOptions>() ?? new MediaStorageOptions();
app.UseAuthentication();
if (string.Equals(mediaStorageOptions.Provider, "Local", StringComparison.OrdinalIgnoreCase))
{
    var mediaRoot = LocalImageStorage.GetRootPath(mediaStorageOptions.LocalPath);
    var protectedInvoices = new PathString(GetMediaRequestPath(mediaStorageOptions.PublicBaseUrl).TrimEnd('/') + "/inventory/invoices");
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments(protectedInvoices))
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                await context.ChallengeAsync();
                return;
            }
            var authorization = context.RequestServices.GetRequiredService<IAuthorizationService>();
            if (!(await authorization.AuthorizeAsync(context.User, "inventory.invoices")).Succeeded)
            {
                await context.ForbidAsync();
                return;
            }
        }
        await next(context);
    });
    Directory.CreateDirectory(mediaRoot);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(mediaRoot),
        RequestPath = GetMediaRequestPath(mediaStorageOptions.PublicBaseUrl),
        OnPrepareResponse = context =>
        {
            if (context.Context.Request.Path.StartsWithSegments(protectedInvoices))
            {
                context.Context.Response.Headers.CacheControl = "private, no-store";
            }
            else
            {
                const int cacheDurationSeconds = 31536000;
                context.Context.Response.Headers.CacheControl = $"public,max-age={cacheDurationSeconds},immutable";
            }
        }
    });
}

app.UseCors("AmasCors");
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapControllers();

app.Run();

static string GetMediaRequestPath(string publicBaseUrl)
{
    if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri))
    {
        return uri.AbsolutePath;
    }

    return publicBaseUrl.StartsWith('/') ? publicBaseUrl : $"/{publicBaseUrl}";
}

static string GetClientPartition(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
    return address?.ToString() ?? "unknown-client";
}

public partial class Program;
