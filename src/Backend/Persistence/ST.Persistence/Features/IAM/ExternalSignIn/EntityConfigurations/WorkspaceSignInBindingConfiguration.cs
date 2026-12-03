using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;

namespace ST.Persistence.Features.IAM.ExternalSignIn.EntityConfigurations;

internal sealed class WorkspaceSignInBindingConfiguration : IEntityTypeConfiguration<WorkspaceSignInBinding>
{
    public void Configure(EntityTypeBuilder<WorkspaceSignInBinding> builder)
    {
        builder.ToTable("WorkspaceSignInBindings");
        builder.HasKey(binding => binding.Id);
        builder.Property(binding => binding.Provider).IsRequired().HasMaxLength(32).IsUnicode(false);
        builder.Property(binding => binding.DirectoryKey).IsRequired().HasMaxLength(253).IsUnicode(false);
        builder.Property(binding => binding.DirectoryLabel).IsRequired().HasMaxLength(253);
        builder.Property(binding => binding.AccountCreation).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(binding => binding.AutoJoinRoleId).HasMaxLength(450);
        builder.Property(binding => binding.BoundByUserId).IsRequired().HasMaxLength(450);
        builder.Property(binding => binding.DeletedBy).HasMaxLength(450);
        builder.Property(binding => binding.ReleaseReason).HasMaxLength(500);

        // One active binding per provider and directory across every workspace in the database.
        builder.HasIndex(binding => new { binding.Provider, binding.DirectoryKey })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(binding => binding.TenantId);
    }
}
