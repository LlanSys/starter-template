using ST.Tests.Integration.TestFixtures;
namespace ST.Tests.Integration.ControlPlane;
public sealed class ModuleTenantDirectorySqlServerTests(MsSqlDbFixture fixture) : ModuleTenantDirectoryProviderTests<MsSqlDbFixture>(fixture);
