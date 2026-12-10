using Rutitas.Application.RecurringIdempotency;
using Xunit;

namespace Rutitas.UnitTests;

// Rules shared by C08-R1 (credential recovery) and C08-R2 (durable result query).
// The tests only assert the candidate rules that were confirmed before implementation:
// read-only reproduction, the seven-day result window and fail-closed classification.
public sealed class IdempotencyRecoveryRulesTests
{
    private const string Secret = "unit-test-idempotency-secret-0123456789abcdef";
    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly Guid Intent = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ResultWindowStaysAtSevenDays() =>
        Assert.Equal(TimeSpan.FromDays(7), IdempotencyCredentialRules.ResultWindow);

    [Fact]
    public void ResultWindowIsOpenOnlyInsideTheRecordedWindow()
    {
        Assert.True(IdempotencyRecoveryRules.ResultWindowOpen(Now.AddMinutes(-1), Now));
        Assert.True(IdempotencyRecoveryRules.ResultWindowOpen(
            Now.AddDays(-7).AddSeconds(1), Now));
        Assert.False(IdempotencyRecoveryRules.ResultWindowOpen(Now.AddDays(-7), Now));
        Assert.False(IdempotencyRecoveryRules.ResultWindowOpen(Now.AddSeconds(1), Now));
    }

    [Theory]
    [InlineData(201, null, IdempotencyRecoveryRules.CompletedState)]
    [InlineData(204, null, IdempotencyRecoveryRules.CompletedState)]
    [InlineData(409, "IDEMPOTENCY_KEY_REUSED", IdempotencyRecoveryRules.RejectedState)]
    [InlineData(400, "INVALID_REQUEST", IdempotencyRecoveryRules.RejectedState)]
    public void TerminalOutcomesAreClassifiedWithoutInventingAState(int status, string? code,
        string expected) =>
        Assert.Equal(expected, IdempotencyRecoveryRules.StateFor(status, code));

    [Fact]
    public void DigestComparisonAcceptsOnlyTheExactCredential()
    {
        var input = IdempotencyCredentialRules.Rehydrate(Intent, "CREATE_PUBLICATION", null,
            Fingerprint);
        var credential = IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", input);
        var stored = IdempotencyCredentialRules.Hash(credential);

        Assert.True(IdempotencyCredentialRules.DigestMatches(credential, stored));
        Assert.False(IdempotencyCredentialRules.DigestMatches(credential + "x", stored));
        Assert.False(IdempotencyCredentialRules.DigestMatches(credential, null));
        Assert.False(IdempotencyCredentialRules.DigestMatches(credential, stored[..62]));
    }

    [Fact]
    public void RehydratingReproducesTheIssuedCredential()
    {
        var parsed = IdempotencyCredentialRules.Parse(
            $$"""{"intentId":"{{Intent:D}}","operation":"CREATE_PUBLICATION","fingerprint":"{{Fingerprint}}"}""");
        var rehydrated = IdempotencyCredentialRules.Rehydrate(Intent, "CREATE_PUBLICATION",
            null, Fingerprint);

        Assert.Equal(parsed, rehydrated);
        Assert.Equal(
            IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", parsed),
            IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", rehydrated));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "CREATE_PUBLICATION", null, Fingerprint)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e", "UNKNOWN", null, Fingerprint)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e", "CREATE_PUBLICATION", "route1", Fingerprint)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e", "UPDATE_TRIP", null, Fingerprint)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e", "CREATE_PUBLICATION", null, "ABC")]
    public void RehydratingRejectsPersistedParametersThatCouldNotBeIssued(Guid intentId,
        string operation, string? resourceId, string fingerprint) =>
        Assert.Throws<ArgumentException>(() =>
            IdempotencyCredentialRules.Rehydrate(intentId, operation, resourceId, fingerprint));

    [Fact]
    public void MutationIntentIsDerivedFromAccountEnvironmentAndCredential()
    {
        var first = IdempotencyCredentialRules.DeriveMutationIntentId("account1", "Testing", "rt1.a");
        var again = IdempotencyCredentialRules.DeriveMutationIntentId("account1", "Testing", "rt1.a");

        Assert.Equal(first, again);
        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(first,
            IdempotencyCredentialRules.DeriveMutationIntentId("account2", "Testing", "rt1.a"));
        Assert.NotEqual(first,
            IdempotencyCredentialRules.DeriveMutationIntentId("account1", "Production", "rt1.a"));
        Assert.NotEqual(first,
            IdempotencyCredentialRules.DeriveMutationIntentId("account1", "Testing", "rt1.b"));
    }

    [Fact]
    public void RecoveryAcceptsOnlyCanonicalNonEmptyIntentIdentifiers()
    {
        Assert.True(IdempotencyCredentialRules.TryParseIntentId(Intent.ToString("D"),
            out var parsed));
        Assert.Equal(Intent, parsed);

        Assert.False(IdempotencyCredentialRules.TryParseIntentId(null, out _));
        Assert.False(IdempotencyCredentialRules.TryParseIntentId(string.Empty, out _));
        Assert.False(IdempotencyCredentialRules.TryParseIntentId(
            Guid.Empty.ToString("D"), out _));
        Assert.False(IdempotencyCredentialRules.TryParseIntentId(Intent.ToString("N"), out _));
        Assert.False(IdempotencyCredentialRules.TryParseIntentId("not-a-guid", out _));
    }
}
