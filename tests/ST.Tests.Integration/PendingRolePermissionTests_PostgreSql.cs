using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class PendingRolePermissionTests_PostgreSql(PostgreSqlDbFixture fixture) : PendingRolePermissionTests<PostgreSqlDbFixture>(fixture);
