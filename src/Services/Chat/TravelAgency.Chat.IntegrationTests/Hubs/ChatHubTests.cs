using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using TravelAgency.Chat.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;
using Xunit;

namespace TravelAgency.Chat.IntegrationTests.Hubs;

/// <summary>
/// Интеграционные проверки хаба чата на /hubs/chat.
/// </summary>
[Collection("Chat API")]
public class ChatHubTests
{
    private readonly ChatApiFixture _fixture;

    public ChatHubTests(ChatApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static HubConnection CreateHubConnection(ChatApiApplicationFactory factory, string accessToken)
    {
        var baseAddress = factory.Server.BaseAddress ?? new Uri("http://localhost");
        var hubUrl = new Uri(baseAddress, "hubs/chat");

        return new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .Build();
    }

    [Fact]
    public async Task Connect_WithValidJWT_Succeeds()
    {
        var token = JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        await using var connection = CreateHubConnection(_fixture.Factory, token);

        var act = async () => await connection.StartAsync();

        await act.Should().NotThrowAsync();
        connection.State.Should().Be(HubConnectionState.Connected);
    }

    [Fact]
    public async Task BookingHubMethods_AreGone()
    {
        var token = JwtTokenHelper.GenerateToken(role: AppRoles.Client);
        await using var connection = CreateHubConnection(_fixture.Factory, token);
        await connection.StartAsync();
        var bookingId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

        var join = async () => await connection.InvokeAsync("JoinBookingGroup", bookingId);
        var send = async () => await connection.InvokeAsync("SendMessage", bookingId, "текст", (IReadOnlyList<string>?)null);

        await join.Should().ThrowAsync<HubException>();
        await send.Should().ThrowAsync<HubException>();
    }
}
