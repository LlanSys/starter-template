namespace ST.Application.Features.ControlPlane.Modules;
public interface IEffectiveModulePolicy
{
    Task<EffectiveModuleAccess> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>What the current workspace could use if it were also assigned <paramref name="moduleKey"/>. Changes nothing.</summary>
    Task<EffectiveModuleAccess> PreviewAsync(string moduleKey, CancellationToken cancellationToken = default);
}
