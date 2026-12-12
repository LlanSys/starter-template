using ST.Application.Contracts.Interfaces.Common;

namespace ST.Application.Features.ControlPlane.Kyc.Contracts;

/// <summary>The private KYC originals store. Erasure and lifecycle operations live on <see cref="IKycEvidenceLifecycleStorage"/>.</summary>
public interface IKycDocumentStorage : IObjectStorage;
