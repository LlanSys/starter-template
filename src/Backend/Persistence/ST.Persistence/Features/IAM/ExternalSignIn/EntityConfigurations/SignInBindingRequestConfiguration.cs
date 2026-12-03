using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;

namespace ST.Persistence.Features.IAM.ExternalSignIn.EntityConfigurations;

internal sealed class SignInBindingRequestConfiguration : IEntityTypeConfiguration<SignInBindingRequest>
{
    public void Configure(EntityTypeBuilder<SignInBindingRequest> builder)
    {
        builder.ToTable("SignInBindingRequests");
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Provider).IsRequired().HasMaxLength(32).IsUnicode(false);
        builder.Property(request => request.TicketHash).IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(request => request.RequestedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(request => request.DeletedBy).HasMaxLength(450);
        builder.HasIndex(request => new { request.TenantId, request.TicketHash }).IsUnique();
        builder.HasIndex(request => request.ExpiresAt);
    }
}
