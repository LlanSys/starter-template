using ST.Tests.Integration.TestFixtures;
namespace ST.Tests.Integration.Features.IAM;
public sealed class WriteConflictPostgreSqlTests(PostgreSqlDbFixture fixture) : WriteConflictProviderTests<PostgreSqlDbFixture>(fixture);
