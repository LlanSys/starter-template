namespace ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

public class UpdateTenantRequest
{
    public required string DisplayName { get; set; }
    public required string HostName { get; set; }
    public string? ContactEmail { get; set; }

    /// <summary>Null keeps the current reference. A customer workspace cannot clear it.</summary>
    public string? CustomerReference { get; set; }

    public int MaxUsers { get; set; }
    public required string SubscriptionTier { get; set; }

    public string? DatabaseProvider { get; set; }
    public string? DatabaseConnectionString { get; set; }
}
