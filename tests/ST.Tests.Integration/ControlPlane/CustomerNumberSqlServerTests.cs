using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ControlPlane;

public sealed class CustomerNumberSqlServerTests(MsSqlDbFixture fixture) : CustomerNumberTests<MsSqlDbFixture>(fixture);
