using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class PendingRolePermissionTests_SqlServer(MsSqlDbFixture fixture) : PendingRolePermissionTests<MsSqlDbFixture>(fixture);
