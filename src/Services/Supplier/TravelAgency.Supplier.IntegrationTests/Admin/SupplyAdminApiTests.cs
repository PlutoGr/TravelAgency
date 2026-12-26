using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Infrastructure.Persistence;
using TravelAgency.Supplier.IntegrationTests.Helpers;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.IntegrationTests.Admin;

public sealed class SupplyAdminApiTests : IClassFixture<SupplierApiFactory>
{
    private readonly SupplierApiFactory _factory;

    public SupplyAdminApiTests(SupplierApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Tk4_AdminCanManageSourcesRunsAndMetrics_OthersGet403()
    {
        using var admin = Client(AppRoles.Admin);
        using var manager = Client(AppRoles.Manager);

        var forbidden = await manager.GetAsync("/supply/admin/sources");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.GetAsync("/supply/admin/runs")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.GetAsync("/supply/admin/metrics")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var list = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
        list.Should().NotBeNull();
        list!.Should().Contain(s => s.Id == _factory.SourceId);

        var updated = await admin.PutAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}", new UpdateSourceRequest(
            true, 80, 30, 8, 120, new BudgetShareDto(60, 25, 15), "Europe/Moscow", null));
        updated.StatusCode.Should().Be(HttpStatusCode.OK);

        var started = await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new StartRunRequest("health"));
        started.StatusCode.Should().Be(HttpStatusCode.OK);
        var run = await started.Content.ReadFromJsonAsync<StartRunResponse>();
        run.Should().NotBeNull();

        SourceRunListDto? journal = null;
        for (var i = 0; i < 50; i++)
        {
            journal = await admin.GetFromJsonAsync<SourceRunListDto>("/supply/admin/runs");
            if (journal?.Items.Any(r => r.Id == run!.RunId && r.Status != "running") == true)
                break;
            await Task.Delay(50);
        }

        journal.Should().NotBeNull();
        journal!.Items.Should().Contain(r => r.Id == run!.RunId && r.RequestsUsed >= 0);

        var metrics = await admin.GetFromJsonAsync<AdminMetricsDto>("/supply/admin/metrics");
        metrics.Should().NotBeNull();
        metrics!.Sources.Should().Contain(s => s.Source == "fake");
    }

    [Fact]
    public async Task Tk5_SecretIsAbsentFromApiDatabaseAndLogs()
    {
        using var admin = Client(AppRoles.Admin);
        var body = await (await admin.GetAsync("/supply/admin/sources")).Content.ReadAsStringAsync();
        body.Should().NotContain(SupplierApiFactory.Secret);

        await admin.PostAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}/runs", new StartRunRequest("health"));
        await Task.Delay(200);

        var runs = await (await admin.GetAsync("/supply/admin/runs")).Content.ReadAsStringAsync();
        runs.Should().NotContain(SupplierApiFactory.Secret);
        var metrics = await (await admin.GetAsync("/supply/admin/metrics")).Content.ReadAsStringAsync();
        metrics.Should().NotContain(SupplierApiFactory.Secret);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
        var dump = string.Join('|', await db.Sources.Select(s => s.Code + s.Name + s.BudgetShares).ToListAsync())
                   + string.Join('|', await db.Runs.Select(r => (r.ErrorMessage ?? "") + r.JobKind).ToListAsync());
        dump.Should().NotContain(SupplierApiFactory.Secret);
        string.Join('\n', _factory.Logs.Lines).Should().NotContain(SupplierApiFactory.Secret);
    }

    [Fact]
    public async Task Tk2_BudgetDay_ResetsAfterSourceMidnight()
    {
        using var admin = Client(AppRoles.Admin);
        await admin.PutAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}", new UpdateSourceRequest(
            true, 90, 60, 8, 20, new BudgetShareDto(60, 25, 15), "Europe/Moscow", null));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SupplierDbContext>();
            db.SourceBudgetDays.RemoveRange(db.SourceBudgetDays);
            await db.SaveChangesAsync();
        }

        var before = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
        var day = before!.Single(s => s.Id == _factory.SourceId).Budget.Day;

        _factory.Clock.Advance(TimeSpan.FromHours(11));
        var after = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
        after!.Single(s => s.Id == _factory.SourceId).Budget.Day.Should().NotBe(day);
    }

    [Fact]
    public async Task AdminDisable_SurvivesCatalogSynchronizerRestart()
    {
        using var admin = Client(AppRoles.Admin);
        var disabled = await admin.PutAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}", new UpdateSourceRequest(
            false, null, null, null, null, null, null, null));
        disabled.StatusCode.Should().Be(HttpStatusCode.OK);

        await using var scope = _factory.Services.CreateAsyncScope();
        var synchronizer = scope.ServiceProvider.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .OfType<TravelAgency.Supplier.Infrastructure.Hosting.SourceCatalogSynchronizer>()
            .Single();
        await synchronizer.StartAsync(CancellationToken.None);

        var list = await admin.GetFromJsonAsync<List<SourceAdminDto>>("/supply/admin/sources");
        list!.Single(s => s.Id == _factory.SourceId).Enabled.Should().BeFalse();

        await admin.PutAsJsonAsync($"/supply/admin/sources/{_factory.SourceId}", new UpdateSourceRequest(
            true, null, null, null, null, null, null, null));
    }

    private HttpClient Client(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTokenHelper.GenerateToken(Guid.NewGuid(), role));
        return client;
    }
}
