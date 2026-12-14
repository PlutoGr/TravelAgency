using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using TravelAgency.Gateway.Extensions;
using TravelAgency.Gateway.Middleware;
using TravelAgency.Shared.Infrastructure.Authorization;
using TravelAgency.Shared.Infrastructure.Logging;
using TravelAgency.Shared.Infrastructure.Middleware;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

// Serilog
builder.Host.AddGatewaySerilog();

// Services
builder.Services.AddGatewayAuthentication(configuration);
builder.Services.AddGatewayAuthorization();
builder.Services.AddSessionRevocation(configuration);
builder.Services.AddGatewayYarp(configuration);
builder.Services.AddGatewayRateLimiting(configuration);
builder.Services.AddGatewayCors(configuration);
builder.Services.AddGatewayHealthChecks(configuration);
builder.Services.AddGatewayTracing(configuration, builder.Environment);
builder.Services.AddGatewayDataProtection(configuration);

var app = builder.Build();

// Middleware pipeline (order matters!)
// Предел тела загрузки до того, как кто-либо начнёт читать тело. YARP повторяет тот же предел на своём маршруте.
app.UseMiddleware<MediaUploadBodyLimitMiddleware>();
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    KnownIPNetworks =
    {
        new System.Net.IPNetwork(IPAddress.Parse("10.0.0.0"), 8),
        new System.Net.IPNetwork(IPAddress.Parse("172.16.0.0"), 12),
        new System.Net.IPNetwork(IPAddress.Parse("192.168.0.0"), 16)
    }
});
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "no-referrer");
    context.Response.Headers.Append("X-XSS-Protection", "1; mode=block");
    context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'");
    await next();
});
app.UseTravelAgencyRequestLogging();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<GlobalExceptionHandlerMiddleware>();
app.UseCors(CorsExtensions.GatewayCorsPolicyName);
app.UseGatewayRateLimiting();
app.UseMiddleware<CookieToAuthHeaderMiddleware>();
app.UseAuthentication();
app.UseMiddleware<SessionRevocationMiddleware>();
app.UseAuthorization();
app.UseMiddleware<AuthRequestMiddleware>();

// Endpoints
app.MapGatewayHealthChecks();
app.MapGatewayYarp();

app.Run();

public partial class Program { }
