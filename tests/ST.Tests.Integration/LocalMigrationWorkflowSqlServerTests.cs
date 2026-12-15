using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class LocalMigrationWorkflowSqlServerTests(MsSqlDbFixture fixture) : LocalMigrationWorkflowTests<MsSqlDbFixture>(fixture);
