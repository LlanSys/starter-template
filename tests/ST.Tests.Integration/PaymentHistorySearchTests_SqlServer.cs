using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public sealed class PaymentHistorySearchTests_SqlServer(MsSqlDbFixture fixture) : PaymentHistorySearchTests<MsSqlDbFixture>(fixture);
