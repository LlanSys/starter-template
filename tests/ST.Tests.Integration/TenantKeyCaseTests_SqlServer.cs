using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class TenantKeyCaseTests_SqlServer(MsSqlDbFixture fixture) : TenantKeyCaseTests<MsSqlDbFixture>(fixture);
