using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using SeenItems.Api.Catalogue;
using SeenItems.Api.Search;
using SeenItems.Api.Servers;
using SeenItems.Api.Upload;
using IPNetwork = System.Net.IPNetwork;

const int maxSprite = 133072;
var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = UploadReader.MaxBodyBytes);
builder.Services.AddRequestDecompression();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp =>
    NpgsqlDataSource.Create(CatalogueConnection(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddSingleton<CatalogueWriter>();
builder.Services.AddSingleton<CatalogueReader>();
builder.Services.AddSingleton(sp => new ServerList(
    sp.GetRequiredService<IConfiguration>().GetSection("Servers").Get<string[]>() ?? ["tlg.abyss.codes_5555"]));
builder.Services.AddSingleton(sp => new RecordValidator(
    new ValidationLimits(SpriteMax(sp.GetRequiredService<IConfiguration>())),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Loopback is trusted by default. A proxy elsewhere is listed by address, or by network when its address
    // changes, as Traefik's does on Dokploy's Docker network.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    // With two proxies in a row (Caddy, then Traefik), the second rewrites X-Forwarded-For, so the first
    // passes the client in a header of its own.
    if (builder.Configuration["Proxy:ClientHeader"] is { Length: > 0 } clientHeader)
    {
        options.ForwardedForHeaderName = clientHeader;
    }

    foreach (var proxy in builder.Configuration.GetSection("Proxy:KnownProxies").Get<string[]>() ?? [])
    {
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    }

    foreach (var network in builder.Configuration.GetSection("Proxy:KnownNetworks").Get<string[]>() ?? [])
    {
        options.KnownIPNetworks.Add(IPNetwork.Parse(network));
    }
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(
        UploadEndpoint.RateLimitPolicy,
        context =>
        {
            var config = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("RateLimit");
            return RateLimitPartition.GetFixedWindowLimiter(
                ClientKey.For(context.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = config.GetValue("PermitLimit", 30),
                    Window = TimeSpan.FromSeconds(config.GetValue("WindowSeconds", 600)),
                    QueueLimit = 0,
                });
        });
});

var app = builder.Build();

SpriteMax(app.Configuration);
Migrator.Run(CatalogueConnection(app.Configuration));

// First in the pipeline, so it answers before the automatic Development exception page can show details.
app.UseExceptionHandler(errors => errors.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.Headers.XContentTypeOptions = "nosniff"; // The handler cleared the headers.
    await context.Response.WriteAsJsonAsync(new { error = "internal error" });
}));
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    await next();
});
app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseRequestDecompression();
app.MapUpload();
app.MapItems();
app.MapGet(
    "/health",
    async (NpgsqlDataSource db, CancellationToken ct) =>
    {
        try
        {
            await using var command = db.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(ct);
            return Results.Json(new { status = "ok" });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    });

app.Run();

static int SpriteMax(IConfiguration config)
{
    var value = config.GetValue("Limits:SpriteMaxExclusive", maxSprite);
    return value is > 0 and <= maxSprite
        ? value
        : throw new InvalidOperationException($"Limits:SpriteMaxExclusive must be in 1..{maxSprite}.");
}

static string CatalogueConnection(IConfiguration config) =>
    CatalogueConnectionString.Normalize(
        config.GetConnectionString("Catalogue")
        ?? throw new InvalidOperationException(
            "ConnectionStrings__Catalogue (ConnectionStrings:Catalogue) is not set."));

public partial class Program;
