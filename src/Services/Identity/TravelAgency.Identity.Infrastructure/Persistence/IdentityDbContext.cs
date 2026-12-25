using Microsoft.EntityFrameworkCore;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Infrastructure.Persistence;

public class IdentityDbContext : DbContext, IUnitOfWork
{
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<SiteSettings> SiteSettings => Set<SiteSettings>();
    public DbSet<SiteSettingsAudit> SiteSettingsAudits => Set<SiteSettingsAudit>();
    public DbSet<UserAdminAudit> UserAdminAudits => Set<UserAdminAudit>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<EmailChangeRequest> EmailChangeRequests => Set<EmailChangeRequest>();
    public DbSet<ManagerTripPhoto> ManagerTripPhotos => Set<ManagerTripPhoto>();
    public DbSet<ManagerRightsGrant> ManagerRights => Set<ManagerRightsGrant>();

    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }

    public async Task CommitCurrentAndContinueAsync(CancellationToken cancellationToken = default)
    {
        var current = Database.CurrentTransaction;
        if (current is null)
            return;

        await current.CommitAsync(cancellationToken);
        await current.DisposeAsync();
        await Database.BeginTransactionAsync(cancellationToken);
        if (Database.IsNpgsql())
        {
            await Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({TravelAgency.Identity.Infrastructure.Services.UserAdminLock.PostgresKey})",
                cancellationToken);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
    }
}
