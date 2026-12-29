using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.DemoAggregator;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.Dictionaries;

public sealed class DemoAggregatorDictionaryFillTests
{
    [Fact]
    public async Task DemoAggregatorLoad_FillsDictionariesAndHotels()
    {
        await using var factory = new DemoAggregatorApiFactory(enabled: true);
        await factory.InitializeAsync();
        using var admin = Client(factory, AppRoles.Admin);

        Guid sourceId = Guid.Empty;
        for (var i = 0; i < 50; i++)
        {
            var list = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
            var source = list?.SingleOrDefault(s => s.Code == "demo-aggregator");
            if (source is not null)
            {
                sourceId = source.Id;
                break;
            }

            await Task.Delay(50);
        }

        sourceId.Should().NotBe(Guid.Empty);
        await RunAsync(admin, sourceId, JobKinds.Dictionaries);
        await RunAsync(admin, sourceId, JobKinds.Hotels);

        using var anonymous = factory.CreateClient();
        var countries = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/countries");
        countries.Should().HaveCount(6);
        var resorts = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/resorts");
        resorts.Should().HaveCount(30);
        var cities = await anonymous.GetFromJsonAsync<List<DictionaryItemDto>>("/supply/dictionaries/departure-cities");
        cities.Should().HaveCount(3);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        (await db.Hotels.CountAsync()).Should().Be(300);
        (await db.HotelMappings.CountAsync()).Should().Be(300);
    }

    private static async Task RunAsync(HttpClient admin, Guid sourceId, string jobKind)
    {
        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{sourceId}/runs", new StartRunRequest(jobKind));
        started.EnsureSuccessStatusCode();
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
        SourceRunDto? finished = null;
        for (var i = 0; i < 240; i++)
        {
            var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={sourceId}&pageSize=50");
            finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
            if (finished is not null)
                break;
            await Task.Delay(50);
        }

        finished.Should().NotBeNull();
        finished!.Status.Should().Be("succeeded", finished.ErrorMessage);
    }

    private static HttpClient Client(DemoAggregatorApiFactory factory, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }
}
