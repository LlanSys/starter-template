using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class LocalMigrationWorkflowPostgreSqlTests(PostgreSqlDbFixture fixture) : LocalMigrationWorkflowTests<PostgreSqlDbFixture>(fixture);
