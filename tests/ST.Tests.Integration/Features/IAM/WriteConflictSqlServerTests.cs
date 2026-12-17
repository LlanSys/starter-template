using ST.Tests.Integration.TestFixtures;
namespace ST.Tests.Integration.Features.IAM;
public sealed class WriteConflictSqlServerTests(MsSqlDbFixture fixture) : WriteConflictProviderTests<MsSqlDbFixture>(fixture);
