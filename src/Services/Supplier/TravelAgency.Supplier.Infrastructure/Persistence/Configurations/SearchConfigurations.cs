using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class SearchSessionConfiguration : IEntityTypeConfiguration<SearchSession>
{
    public void Configure(EntityTypeBuilder<SearchSession> builder)
    {
        builder.ToTable("search_sessions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.QueryKey).HasColumnName("query_key").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Query).HasColumnName("query").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Progress).HasColumnName("progress");
        builder.Property(x => x.SourceStates).HasColumnName("source_states").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.NextOfferSeq).HasColumnName("next_offer_seq");
        builder.HasIndex(x => x.QueryKey);
        builder.HasIndex(x => x.ExpiresAt);
    }
}

public sealed class SearchOfferConfiguration : IEntityTypeConfiguration<SearchOffer>
{
    public void Configure(EntityTypeBuilder<SearchOffer> builder)
    {
        builder.ToTable("search_offers");
        builder.HasKey(x => x.OfferId);
        builder.Property(x => x.OfferId).HasColumnName("offer_id").ValueGeneratedNever();
        builder.Property(x => x.SessionId).HasColumnName("session_id");
        builder.Property(x => x.MergeKey).HasColumnName("merge_key").HasMaxLength(64).IsRequired();
        builder.Property(x => x.FoldKey).HasColumnName("fold_key").HasMaxLength(64).IsRequired();
        builder.Property(x => x.HotelId).HasColumnName("hotel_id");
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.OperatorId).HasColumnName("operator_id");
        builder.Property(x => x.PriceRub).HasColumnName("price_rub").HasPrecision(18, 2);
        builder.Property(x => x.PublicJson).HasColumnName("public_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.StaffJson).HasColumnName("staff_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ActualizedJson).HasColumnName("actualized_json").HasColumnType("jsonb");
        builder.Property(x => x.ActualizedUntil).HasColumnName("actualized_until");
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at");
        builder.Property(x => x.ArrivalSeq).HasColumnName("arrival_seq");
        builder.HasIndex(x => new { x.SessionId, x.PriceRub });
        builder.HasIndex(x => new { x.SessionId, x.MergeKey });
        builder.HasIndex(x => new { x.SessionId, x.MergeKey, x.SourceId }).IsUnique();
        builder.HasIndex(x => new { x.SessionId, x.FoldKey });
        builder.HasIndex(x => new { x.SessionId, x.ArrivalSeq });
        builder.HasOne<SearchSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}
