using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.Features.IAM;

public sealed class SignInBindingSqlServerTests(MsSqlDbFixture fixture) : SignInBindingProviderTests<MsSqlDbFixture>(fixture);
