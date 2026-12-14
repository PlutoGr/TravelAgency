using Xunit;

namespace TravelAgency.Chat.IntegrationTests;

/// <summary>
/// xUnit collection fixture for Chat API integration tests. Shares WebApplicationFactory and PostgreSQL container.
/// </summary>
[CollectionDefinition("Chat API")]
public sealed class ChatApiCollection : ICollectionFixture<ChatApiFixture>;

public sealed class ChatApiFixture : IAsyncLifetime
{
    private readonly ChatApiApplicationFactory _factory = new();

    /// <summary>
    /// Exposes the factory for tests that need to configure mocks (e.g. IBookingGrpcClient).
    /// </summary>
    public ChatApiApplicationFactory Factory => _factory;

    public HttpClient CreateClient() => _factory.CreateClient();

    public async Task InitializeAsync()
    {
        await _factory.InitializeAsync();
        using var warmup = _factory.CreateClient();
    }

    public Task DisposeAsync() => _factory.DisposeAsync();
}
