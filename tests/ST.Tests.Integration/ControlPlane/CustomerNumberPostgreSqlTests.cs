using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ControlPlane;

public sealed class CustomerNumberPostgreSqlTests(PostgreSqlDbFixture fixture) : CustomerNumberTests<PostgreSqlDbFixture>(fixture);
