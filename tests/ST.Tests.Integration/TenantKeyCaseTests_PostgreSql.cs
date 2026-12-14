using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class TenantKeyCaseTests_PostgreSql(PostgreSqlDbFixture fixture) : TenantKeyCaseTests<PostgreSqlDbFixture>(fixture);
