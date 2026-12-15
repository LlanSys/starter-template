using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ST.Tests.Integration;

[DbContext(typeof(ModuleProbeDBContext))]
public sealed class ModuleProbeModelSnapshot : ModelSnapshot
{
    // The probe has no entities; its migration creates the table directly.
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
    }
}
