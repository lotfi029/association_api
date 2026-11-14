using BuildingBlocks;
using Kitchen.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kitchen.Infrastructure.Configurations;

/// <summary>K0 disagreement 13/R2 (owner review): the CHECK constraint is the database-enforced
/// half of <see cref="MealTransaction.Record"/>'s own C# guard - only a
/// <see cref="Kitchen.Domain.Enums.MealTransactionType.Wasted"/> row (stored byte value 3) may
/// carry a null <see cref="MealTransaction.EmployeeId"/>.</summary>
internal sealed class MealTransactionConfiguration : IEntityTypeConfiguration<MealTransaction>
{
    public void Configure(EntityTypeBuilder<MealTransaction> builder)
    {
        builder.ToTable("MealTransactions", t => t.HasCheckConstraint(
            "CK_MealTransactions_EmployeeId", "\"EmployeeId\" IS NOT NULL OR \"TransactionType\" = 3"));
        builder.ConfigureEntityConventions();

        builder.Property(t => t.Quantity).HasPrecision(18, 3);
        builder.Property(t => t.TransactionType).HasConversion<byte>();
        builder.Property(t => t.SourceDocumentType).HasMaxLength(50).IsRequired();

        builder.HasOne<MealBatch>().WithMany().HasForeignKey(t => t.MealBatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.ProductionLineId);
        builder.HasIndex(t => t.MealBatchId);

        // Deliberately not a foreign key - SourceDocumentType names one of several document
        // tables, a polymorphic reference EF cannot span.
        builder.HasIndex(t => new { t.SourceDocumentType, t.SourceDocumentId });
    }
}
