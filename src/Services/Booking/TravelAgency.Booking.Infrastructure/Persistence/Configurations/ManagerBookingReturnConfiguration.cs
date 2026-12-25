using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Infrastructure.Persistence.Configurations;

public sealed class ManagerBookingReturnConfiguration : IEntityTypeConfiguration<ManagerBookingReturn>
{
    public void Configure(EntityTypeBuilder<ManagerBookingReturn> builder)
    {
        builder.ToTable("ManagerBookingReturns");
        builder.HasKey(row => row.OperationId);
        builder.Property(row => row.OperationId).ValueGeneratedNever();
        builder.Property(row => row.ManagerId).IsRequired();
        builder.Property(row => row.ReturnedCount).IsRequired();
        builder.Property(row => row.CreatedAt).IsRequired();
        builder.HasIndex(row => row.ManagerId);
    }
}