using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class PaymentHistorySearchTests_PostgreSql(PostgreSqlDbFixture fixture) : PaymentHistorySearchTests<PostgreSqlDbFixture>(fixture);
