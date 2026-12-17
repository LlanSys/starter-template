using ST.Tests.Integration.TestFixtures;
namespace ST.Tests.Integration.ControlPlane;
public sealed class ModuleTenantDirectoryPostgreSqlTests(PostgreSqlDbFixture fixture) : ModuleTenantDirectoryProviderTests<PostgreSqlDbFixture>(fixture);
