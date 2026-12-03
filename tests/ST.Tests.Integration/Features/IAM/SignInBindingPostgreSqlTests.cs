using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.Features.IAM;

public sealed class SignInBindingPostgreSqlTests(PostgreSqlDbFixture fixture) : SignInBindingProviderTests<PostgreSqlDbFixture>(fixture);
