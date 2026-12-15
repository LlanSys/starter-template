using Microsoft.EntityFrameworkCore;

namespace ST.Tests.Integration;

public sealed class ModuleProbeDBContext(DbContextOptions<ModuleProbeDBContext> options) : DbContext(options);
