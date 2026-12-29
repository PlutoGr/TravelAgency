using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Hosting;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.DemoAggregator;

public sealed class DemoAggregatorEnablementTests
{
    [Fact]
    public async Task Tk9_EnabledSource_IsListedRegisteredAndRunsJobs()
    {
        await using var factory = new DemoAggregatorApiFactory(enabled: true);
        await factory.InitializeAsync();
        using var admin = Client(factory, AppRoles.Admin);

        SourceAdminDto? source = null;
        for (var i = 0; i < 50; i++)
        {
            var list = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
            source = list?.SingleOrDefault(s => s.Code == "demo-aggregator");
            if (source is not null)
                break;
            await Task.Delay(50);
        }

        source.Should().NotBeNull();
        source!.Enabled.Should().BeTrue();
        source.AdapterType.Should().Be("demo-aggregator");

        var registry = factory.Services.GetRequiredService<ISourceRegistry>();
        registry.FindAdapter(source.AdapterType).Should().NotBeNull();
        registry.FindAdapter(source.AdapterType)!.AdapterType.Should().Be("demo-aggregator");

        foreach (var job in new[] { JobKinds.Health, JobKinds.Dictionaries, JobKinds.Hotels, JobKinds.HotOffers })
        {
            var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{source.Id}/runs", new StartRunRequest(job));
            started.StatusCode.Should().Be(HttpStatusCode.OK);
            var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
            run.Should().NotBeNull();

            SourceRunDto? finished = null;
            for (var i = 0; i < 200; i++)
            {
                var journal = await admin.GetFromJsonAsync<SourceRunListDto>($"/supply/admin/runs?sourceId={source.Id}&pageSize=50");
                finished = journal?.Items.FirstOrDefault(r => r.Id == run!.RunId && r.Status != "running");
                if (finished is not null)
                    break;
                await Task.Delay(50);
            }

            finished.Should().NotBeNull();
            finished!.Status.Should().Be("succeeded");
            (finished.ErrorMessage ?? "").Should().NotContain("не зарегистрирован");
        }
    }

    [Fact]
    public async Task Tk10_DisabledOrMissingSetting_SourceStaysOffAndJobsDoNotRun()
    {
        await using var factory = new DemoAggregatorApiFactory(enabled: false);
        await factory.InitializeAsync();
        using var admin = Client(factory, AppRoles.Admin);

        SourceAdminDto? source = null;
        for (var i = 0; i < 50; i++)
        {
            var list = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
            source = list?.SingleOrDefault(s => s.Code == "demo-aggregator");
            if (source is not null)
                break;
            await Task.Delay(50);
        }

        source.Should().NotBeNull();
        source!.Enabled.Should().BeFalse();

        await Task.Delay(200);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var runs = await db.Runs.Where(r => r.SourceId == source.Id).ToListAsync();
        runs.Should().BeEmpty();
    }

    private static HttpClient Client(DemoAggregatorApiFactory factory, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }
}
