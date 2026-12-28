using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.SignalR;
using CamCare.Api.Endpoints;
using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logs, one line per event, ready for a log collector.
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);

builder.Services.AddOptions<ApiOptions>()
    .Bind(builder.Configuration.GetSection(ApiOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
var api = builder.Configuration.GetSection(ApiOptions.Section).Get<ApiOptions>() ?? new ApiOptions();

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<CamCare.Application.Abstractions.IAccountStatusCache, CamCare.Api.Infrastructure.MemoryAccountStatusCache>();
builder.Services.AddApplicationHandlers();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddCamCareAuthorization();

// Enums travel as readable text such as "payment_pending", the same words as in the database.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

// Live chat. Events use the same JSON shape as the REST answers (camelCase, enums as "photo", "text").
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));
builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
builder.Services.AddSingleton<IChatNotifier, SignalRChatNotifier>();

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context => ProblemLanguage.Translate(context.HttpContext.Request, context.ProblemDetails));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    // Credentials are allowed because the SignalR browser client sends them; the origins are still an explicit list.
    policy.WithOrigins(api.AllowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Sign-in routes are limited more tightly than the rest of the API.
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = api.AuthRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    // Renewing a session happens by itself every 15 minutes, for everybody behind one address: far more often than signing in.
    options.AddPolicy("refresh", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = api.RefreshRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = api.RequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Behind a reverse proxy the real client address arrives in a header. Configure KnownProxies for your host.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var proxy in api.TrustedProxies)
    {
        if (proxy.Contains('/', StringComparison.Ordinal))
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
        }
        else
        {
            options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        }
    }
});

// No request body may be larger than this (the uploads have their own, smaller limits).
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = api.MaxRequestBodyBytes);

builder.Services.AddOpenApiDocs();

var app = builder.Build();

app.UseForwardedHeaders();

// The correlation id and security headers come first, so error answers and error logs carry them too.
app.UseMiddleware<CorrelationIdMiddleware>();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    await next();
});

app.UseExceptionHandler();
app.UseStatusCodePages();

// TLS ends at the reverse proxy (Phase 12), which redirects HTTP to HTTPS. The API only adds the HSTS header.
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAccountStatusCheck();
app.UseAuthorization();
app.UseOpenApiDocs();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();

var v1 = app.MapGroup("/api/v1");
v1.MapCategoryEndpoints();
v1.MapBookingEndpoints();
v1.MapMarketplaceEndpoints();
v1.MapBookingLifecycleEndpoints();
v1.MapAuthEndpoints(phoneCodes: app.Environment.IsDevelopment() || app.Configuration.GetValue("Auth:PhoneCodes", false));
v1.MapProviderAndAdminEndpoints();
v1.MapAdminConsoleEndpoints();
v1.MapPaymentEndpoints(app.Environment);
v1.MapChatEndpoints();
v1.MapMoneyEndpoints();
v1.MapAlertEndpoints();
v1.MapTrustEndpoints();
v1.MapAccountEndpoints();
// A live chat connection ends when its sign-in token expires (at most 15 minutes), so a suspended or signed-out
// person stops receiving messages; the apps reconnect at once with a fresh token.
app.MapHub<ChatHub>(ChatHub.Path, options => options.CloseOnAuthenticationExpiration = true);

app.Run();

// Lets integration tests start the application.
public partial class Program;
