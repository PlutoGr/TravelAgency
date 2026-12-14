using Microsoft.AspNetCore.SignalR;
using TravelAgency.Chat.API.Extensions;
using TravelAgency.Chat.API.Hosting;
using TravelAgency.Chat.API.Hubs;
using TravelAgency.Chat.API.Middleware;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Infrastructure;
using TravelAgency.Chat.Infrastructure.GrpcServices;
using TravelAgency.Shared.Infrastructure.Authorization;
using TravelAgency.Shared.Infrastructure.GrpcServices;
using TravelAgency.Shared.Infrastructure.Hosting;
using TravelAgency.Shared.Infrastructure.Logging;
using TravelAgency.Shared.Infrastructure.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.UseServiceListenPorts();

builder.Services.AddSingleton<IExceptionMapper, ChatExceptionMapper>();

builder.Host.AddChatSerilog();

builder.Services.AddControllers();
builder.Services.AddSingleton<ChatConnectionRegistry>();
builder.Services.AddSingleton<TypingGate>();
builder.Services.AddSingleton<SignalRChatEventPublisher>();
builder.Services.AddSingleton<IChatEventPublisher>(sp => sp.GetRequiredService<SignalRChatEventPublisher>());
builder.Services.AddSingleton<SessionRevocationHubFilter>();
builder.Services.AddSignalR(options => options.AddFilter<SessionRevocationHubFilter>());
builder.Services.AddChatAuthentication(builder.Configuration);
builder.Services.AddChatAuthorization();
builder.Services.AddChatInfrastructure(builder.Configuration);
builder.Services.AddSessionRevocation(builder.Configuration);
builder.Services.AddHostedService<SessionRevocationListener>();
builder.Services.AddChatCors(builder.Configuration);
builder.Services.AddChatHealthChecks(builder.Configuration);
builder.Services.AddChatTracing();
builder.Services.AddSingleton<GrpcAuthInterceptor>();
builder.Services.AddGrpc(options => options.Interceptors.Add<GrpcAuthInterceptor>());

var app = builder.Build();

app.UseGrpcListenPortGuard();
app.UseChatMigrations();
app.UseChatCors();

app.UseTravelAgencyRequestLogging();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<GlobalExceptionHandlerMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseMiddleware<SessionRevocationMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapGrpcServiceOnGrpcPort<ChatInternalGrpcService>();
app.MapHub<TravelAgency.Chat.API.Hubs.ChatHub>("/hubs/chat");
app.MapChatHealthChecks();

app.Run();

public partial class Program { }
