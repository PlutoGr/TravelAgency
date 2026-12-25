using FluentAssertions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Shared.Infrastructure.Tests.Authorization;

public class ManagerRightsTests
{
    [Fact]
    public void NineCodes_AndTwoSets_LiveInOneClass()
    {
        ManagerRights.All.Should().Equal(
            ManagerRights.OthersClients,
            ManagerRights.ForeignPhones,
            ManagerRights.TakeQueue,
            ManagerRights.ManageForeignBookings,
            ManagerRights.Showcase,
            ManagerRights.ModerateReviews,
            ManagerRights.ManageManagerRights,
            ManagerRights.ManageStaff,
            ManagerRights.SiteSettings);

        ManagerRights.All.Should().HaveCount(9);
        ManagerRights.All.Should().OnlyHaveUniqueItems();
        ManagerRights.Manager.Should().BeEmpty();
        ManagerRights.SeniorManager.Should().Equal(
            ManagerRights.OthersClients,
            ManagerRights.ForeignPhones,
            ManagerRights.TakeQueue,
            ManagerRights.ManageForeignBookings,
            ManagerRights.ManageManagerRights);
        ManagerRights.ExistingManagers.Should().Equal(
            ManagerRights.OthersClients,
            ManagerRights.TakeQueue,
            ManagerRights.ManageForeignBookings);
        ManagerRights.ClaimType.Should().Be("rights");
    }

    [Fact]
    public void SnapshotForRole_AdminHasAllNine_ClientIsEmpty_ManagerKeepsStoredKnownCodes()
    {
        ManagerRights.SnapshotForRole(AppRoles.Admin, [ManagerRights.Showcase])
            .Should().Equal(ManagerRights.All);
        ManagerRights.SnapshotForRole(AppRoles.Client, ManagerRights.All)
            .Should().BeEmpty();
        ManagerRights.SnapshotForRole(AppRoles.Manager, [ManagerRights.TakeQueue, "unknown", ManagerRights.OthersClients])
            .Should().Equal(ManagerRights.OthersClients, ManagerRights.TakeQueue);
        ManagerRights.SnapshotForRole(AppRoles.Manager, null)
            .Should().BeEmpty();
    }
}
