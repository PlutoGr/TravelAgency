using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class MealTypeConfiguration : IEntityTypeConfiguration<MealType>
{
    public void Configure(EntityTypeBuilder<MealType> builder)
    {
        builder.ToTable("meal_types");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique();

        builder.HasData(
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111101"), Code = "RO", Name = "Без питания" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111102"), Code = "BB", Name = "Завтрак" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111103"), Code = "HB", Name = "Полупансион" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111104"), Code = "FB", Name = "Полный пансион" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111105"), Code = "AI", Name = "Всё включено" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111106"), Code = "UAI", Name = "Ультра всё включено" },
            new MealType { Id = Guid.Parse("a1111111-1111-4111-8111-111111111107"), Code = "OTHER", Name = "другое" });
    }
}
