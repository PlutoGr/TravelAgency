using System.Text.RegularExpressions;

namespace TravelAgency.Chat.UnitTests.Application.Rights;

/// <summary>
/// ТК-15: решение о правах 1-4 в прикладном коде Booking и Chat не записывается сравнением роли.
/// </summary>
public class RightsRoleSourceTests
{
    private static readonly Regex RoleCompare = new(
        @"AppRoles\.(Manager|Admin)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Допустимые проверки роли: клиент на своём объекте, цель назначения активный менеджер,
    /// поля, которых нет у клиента, ChatAccessPolicy.IsClient, шлюз сотрудника или администратора
    /// без решения о праве, отображение роли отправителя.
    /// </summary>
    private static readonly (string File, string Fragment)[] Allowed =
    [
        ("Features/Clients/ClientAccessPolicy.cs", "summary.Role == AppRoles.Manager && !summary.IsBlocked"),
        ("Features/Clients/ClientAccessPolicy.cs", "user.Role == AppRoles.Admin"),
        ("Features/Clients/ClientAccessPolicy.cs", "user.Role != AppRoles.Manager"),
        ("Mapping/BookingView.cs", "role is AppRoles.Manager or AppRoles.Admin"),
        ("Features/Bookings/BookingAccessPolicy.cs", "user.Role is AppRoles.Manager or AppRoles.Admin"),
        ("Features/Bookings/BookingAccessPolicy.cs", "user.Role == AppRoles.Admin"),
        ("Commands/AssignManager/AssignManagerCommandHandler.cs", "currentUser.Role is not (AppRoles.Manager or AppRoles.Admin)"),
        ("Commands/AssignManager/AssignManagerCommandHandler.cs", "target.Role != AppRoles.Manager"),
        ("Commands/ChangeBookingStatus/ChangeBookingStatusCommandHandler.cs", "currentUser.Role is AppRoles.Manager or AppRoles.Admin"),
        ("Commands/ConfirmProposal/ConfirmProposalCommandHandler.cs", "currentUser.Role is AppRoles.Manager or AppRoles.Admin"),
        ("Commands/ConfirmProposal/ConfirmProposalCommandHandler.cs", "currentUser.Role != AppRoles.Manager && currentUser.Role != AppRoles.Admin"),
        ("Commands/CreateBooking/CreateBookingCommandHandler.cs", "role.Role == AppRoles.Manager && !role.IsBlocked"),
        ("Commands/CreateProposal/CreateProposalCommandHandler.cs", "currentUser.Role != AppRoles.Manager && currentUser.Role != AppRoles.Admin"),
        ("Commands/TakeBooking/TakeBookingCommandHandler.cs", "currentUser.Role is not (AppRoles.Manager or AppRoles.Admin)"),
        ("Access/ChatAccessPolicy.cs", "role is AppRoles.Manager or AppRoles.Admin"),
        ("Access/ChatAccessPolicy.cs", "role == AppRoles.Admin"),
        ("Access/ChatAccessPolicy.cs", "role == AppRoles.Manager"),
        ("Conversations/ChatClientPicture.cs", "summary.Role == AppRoles.Manager"),
        ("SendConversationMessageCommandHandler.cs", "AppRoles.Manager => SenderRole.Manager"),
        ("SendConversationMessageCommandHandler.cs", "AppRoles.Admin => SenderRole.Admin")
    ];

    [Fact]
    public void Tk15_BookingAndChatApplication_DoNotDecideRightsByRoleCompare()
    {
        var root = RepoRoot();
        var files = ApplicationSources(root, "src/Services/Booking/TravelAgency.Booking.Application")
            .Concat(ApplicationSources(root, "src/Services/Chat/TravelAgency.Chat.Application"))
            .ToList();
        files.Should().NotBeEmpty();

        var unexpected = new List<string>();
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index].Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("///", StringComparison.Ordinal))
                    continue;
                if (!RoleCompare.IsMatch(line))
                    continue;

                var allowed = Allowed.Any(item =>
                    relative.EndsWith(item.File, StringComparison.Ordinal)
                    && line.Contains(item.Fragment, StringComparison.Ordinal));
                if (!allowed)
                    unexpected.Add($"{relative}:{index + 1}: {line}");
            }
        }

        unexpected.Should().BeEmpty(string.Join(Environment.NewLine, unexpected));
    }

    [Fact]
    public void Tk15_ChatAccessPolicy_DoesNotGrantAnyStaffWithoutRightsOrPicture()
    {
        var path = Path.Combine(RepoRoot(), "src/Services/Chat/TravelAgency.Chat.Application/Access/ChatAccessPolicy.cs");
        var text = File.ReadAllText(path);
        text.Should().Contain("ManagerRights.OthersClients");
        text.Should().Contain("ChatClientRelation.Own");
        text.Should().Contain("ChatClientRelation.Free");
        text.Should().NotContain("Manager or Admin)\r\n            return true");
        text.Should().NotContain("Manager or Admin)\n            return true");
    }

    private static IEnumerable<string> ApplicationSources(string root, string relative)
    {
        var dir = Path.Combine(root, relative);
        return Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TravelAgency.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Корень репозитория не найден.");
    }
}
