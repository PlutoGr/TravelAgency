using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Chat.Application.Access;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.Features.Messages;

namespace TravelAgency.Chat.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddChatApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddScoped<ConversationSupport>();
        services.AddScoped<ChatAccessGuard>();
        services.AddScoped<AppendSystemMessageService>();

        return services;
    }
}
