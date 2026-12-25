using FluentAssertions;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Admin;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.UnitTests.Application.Features;

public class ManagerRightsDelegationTests
{
    [Fact]
    public void Admin_CanReplaceAnyCodes_OnOrdinaryAndSeniorManager()
    {
        var next = ManagerRightsDelegation.Resolve(
            actorRole: UserRole.Admin,
            actorRights: ManagerRights.All,
            actorId: Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            targetId: Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            targetRole: UserRole.Manager,
            currentCodes: [ManagerRights.TakeQueue],
            requestedCodes: ManagerRights.SeniorManager);

        next.Should().Equal(ManagerRights.SeniorManager);
    }

    [Fact]
    public void Senior_CannotGrantRightTheyDoNotHave_AndDatabaseWouldStay()
    {
        var act = () => ManagerRightsDelegation.Resolve(
            actorRole: UserRole.Manager,
            actorRights: ManagerRights.SeniorManager,
            actorId: Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            targetId: Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            targetRole: UserRole.Manager,
            currentCodes: [ManagerRights.TakeQueue],
            requestedCodes: [ManagerRights.TakeQueue, ManagerRights.Showcase]);

        act.Should().Throw<ForbiddenException>();
    }

    [Fact]
    public void Senior_CannotChangeAnotherSenior_Self_OrRight7()
    {
        var actorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var seniorTarget = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var ordinary = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

        var changeSenior = () => ManagerRightsDelegation.Resolve(
            UserRole.Manager,
            ManagerRights.SeniorManager,
            actorId,
            seniorTarget,
            UserRole.Manager,
            ManagerRights.SeniorManager,
            [ManagerRights.TakeQueue]);
        changeSenior.Should().Throw<ForbiddenException>();

        var changeSelf = () => ManagerRightsDelegation.Resolve(
            UserRole.Manager,
            ManagerRights.SeniorManager,
            actorId,
            actorId,
            UserRole.Manager,
            ManagerRights.SeniorManager,
            [ManagerRights.TakeQueue]);
        changeSelf.Should().Throw<ForbiddenException>();

        var grantRight7 = () => ManagerRightsDelegation.Resolve(
            UserRole.Manager,
            ManagerRights.SeniorManager,
            actorId,
            ordinary,
            UserRole.Manager,
            [ManagerRights.TakeQueue],
            [ManagerRights.TakeQueue, ManagerRights.ManageManagerRights]);
        grantRight7.Should().Throw<ForbiddenException>();
    }

    [Fact]
    public void UnknownCode_IsRejected()
    {
        var act = () => ManagerRightsDelegation.Resolve(
            UserRole.Admin,
            ManagerRights.All,
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            UserRole.Manager,
            [],
            ["not-a-right"]);

        act.Should().Throw<BadRequestException>().WithMessage(UserAdminText.UnknownRight);
    }
}
