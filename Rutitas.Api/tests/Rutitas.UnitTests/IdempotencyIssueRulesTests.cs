using Rutitas.Application.RecurringIdempotency;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class IdempotencyIssueRulesTests
{
    private const string Secret = "unit-test-idempotency-secret-0123456789abcdef";
    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly Guid Intent = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static string Request(string operation = "CREATE_PUBLICATION", string? resource = null,
        string fingerprint = Fingerprint) =>
        "{" +
        $"\"intentId\":\"{Intent:D}\",\"operation\":\"{operation}\"" +
        (resource is null ? string.Empty : $",\"resourceId\":\"{resource}\"") +
        $",\"fingerprint\":\"{fingerprint}\"}}";

    [Fact]
    public void SameIntentAndParametersDeriveTheSameCredential()
    {
        var input = IdempotencyCredentialRules.Parse(Request());
        var first = IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", input);
        var second = IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", input);
        Assert.Equal(first, second);
        Assert.Matches("^rt1\\.[a-f0-9]{64}$", first);
        Assert.Equal(64, IdempotencyCredentialRules.Hash(first).Length);
    }

    [Fact]
    public void DifferentIntentOrAccountDerivesADifferentCredential()
    {
        var input = IdempotencyCredentialRules.Parse(Request());
        var baseline = IdempotencyCredentialRules.Derive(Secret, "account1", "Testing", input);
        Assert.NotEqual(baseline,
            IdempotencyCredentialRules.Derive(Secret, "account2", "Testing", input));
        Assert.NotEqual(baseline,
            IdempotencyCredentialRules.Derive(Secret, "account1", "Production", input));
        Assert.NotEqual(baseline, IdempotencyCredentialRules.Derive(
            Secret + "-other", "account1", "Testing", input));
    }

    [Fact]
    public void DerivationRequiresAConfiguredSecret()
    {
        var input = IdempotencyCredentialRules.Parse(Request());
        Assert.Throws<InvalidOperationException>(() =>
            IdempotencyCredentialRules.Derive("short", "account1", "Testing", input));
    }

    [Fact]
    public void ParsesResourceBoundOperations()
    {
        var input = IdempotencyCredentialRules.Parse(
            Request("UPDATE_TRIP", "trip_1"));
        Assert.Equal(Intent, input.IntentId);
        Assert.Equal("UPDATE_TRIP", input.Operation);
        Assert.Equal("trip_1", input.ResourceId);
        Assert.Equal(Fingerprint, input.Fingerprint);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""[]""")]
    [InlineData("""{"intentId":"00000000-0000-0000-0000-000000000000","operation":"CREATE_PUBLICATION","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcd"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":"0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","resourceId":"route1","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_TRIP","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"UPDATE_TRIP","resourceId":"bad id","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_PUBLICATION","fingerprint":null}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"UNKNOWN","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","operation":"CREATE_BOOKING","resourceId":"trip1","fingerprint":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","extra":1}""")]
    public void RejectsInvalidIssuanceRequests(string json) =>
        Assert.Throws<ArgumentException>(() => IdempotencyCredentialRules.Parse(json));

    [Fact]
    public void AdmissionWindowIsTwentyFourHours() =>
        Assert.Equal(TimeSpan.FromHours(24), IdempotencyCredentialRules.Admission);
}
