using System.Text;
using Rutitas.Application.RecurringIdempotency;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringCanonicalC0802Tests
{
    public static IEnumerable<object?[]> Vectors()
    {
        yield return new object?[] { "create-publication", "CREATE_PUBLICATION", null, "{\"catalogRouteId\":null,\"origin\":{\"name\":\"Origen sint\u00e9tico\",\"lat\":19.500,\"lng\":-99.0},\"destination\":{\"name\":\"Destino sint\u00e9tico\",\"lat\":20,\"lng\":-99},\"recurring\":true,\"days\":[\"SUN\"],\"departureLocalTime\":\"08:00\",\"timeZoneId\":\"America/Mexico_City\",\"defaultCapacity\":4,\"defaultPricePerSeat\":{\"amountMinor\":1000,\"currency\":\"MXN\"},\"defaultOperationalDurationMinutes\":60,\"defaultWaitMinutes\":5,\"pickupPoints\":[{\"location\":{\"name\":\"Punto sint\u00e9tico\",\"lat\":19.5,\"lng\":-99},\"order\":0}]}", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CREATE_PUBLICATION\",\"path\":\"/api/v1/published-routes\",\"payload\":{\"catalogRouteId\":null,\"days\":[\"SUN\"],\"defaultCapacity\":4,\"defaultOperationalDurationMinutes\":60,\"defaultPricePerSeat\":{\"amountMinor\":1000,\"currency\":\"MXN\"},\"defaultWaitMinutes\":5,\"departureLocalTime\":\"08:00\",\"destination\":{\"lat\":20,\"lng\":-99,\"name\":\"Destino sint\u00e9tico\"},\"origin\":{\"lat\":19.5,\"lng\":-99,\"name\":\"Origen sint\u00e9tico\"},\"pickupPoints\":[{\"location\":{\"lat\":19.5,\"lng\":-99,\"name\":\"Punto sint\u00e9tico\"},\"order\":0}],\"recurring\":true,\"timeZoneId\":\"America/Mexico_City\"},\"resourceId\":null}", "47357426041d21aec416a73eb36b03b3f0687d3fb3a556f26e1a2bcd6a568750" };
        yield return new object?[] { "update-publication", "UPDATE_PUBLICATION", "pub-1", "{\"expectedVersion\":1,\"defaultCapacity\":4}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"defaultCapacity\":4,\"expectedVersion\":1},\"resourceId\":\"pub-1\"}", "434c42624307de546c8120f711e32d46a8d0e8454118a2e095f412b6e04d9bf2" };
        yield return new object?[] { "create-trip", "CREATE_TRIP", "pub-1", "{\"departureLocalDate\":\"2026-12-03\"}", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CREATE_TRIP\",\"path\":\"/api/v1/published-routes/pub-1/trips\",\"payload\":{\"departureLocalDate\":\"2026-12-03\"},\"resourceId\":\"pub-1\"}", "a8d109877e149dee378bd2e621f988036ac089d96940b48c55d4d0bbe479ed33" };
        yield return new object?[] { "update-trip", "UPDATE_TRIP", "trip-1", "{\"expectedVersion\":2,\"capacity\":3}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_TRIP\",\"path\":\"/api/v1/trips/trip-1\",\"payload\":{\"capacity\":3,\"expectedVersion\":2},\"resourceId\":\"trip-1\"}", "1ae08afa6cdb983c67cf81298547ae1d0bb0816d62beadbd87e0f0977402f175" };
        yield return new object?[] { "create-booking", "CREATE_BOOKING", "trip-1", "{\"seats\":2,\"pickupPointId\":\"pickup-1\",\"acceptedConditionsVersion\":4}", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CREATE_BOOKING\",\"path\":\"/api/v1/trips/trip-1/bookings\",\"payload\":{\"acceptedConditionsVersion\":4,\"pickupPointId\":\"pickup-1\",\"seats\":2},\"resourceId\":\"trip-1\"}", "e0162256b28b188e7f47b70c7fa4858597b18a9e1722e4ce3ba0231c4b14a951" };
        yield return new object?[] { "cancel-booking", "CANCEL_BOOKING", "booking-1", null, "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CANCEL_BOOKING\",\"path\":\"/api/v1/bookings/booking-1/cancel\",\"payload\":null,\"resourceId\":\"booking-1\"}", "5bd96e98a243924092d14fdb04a5141807f04d5e56338c11e7b88147374fcf0c" };
        yield return new object?[] { "cancel-trip", "CANCEL_TRIP", "trip-1", "{\"expectedVersion\":2,\"reasonCode\":\"OTHER\"}", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CANCEL_TRIP\",\"path\":\"/api/v1/trips/trip-1/cancel\",\"payload\":{\"expectedVersion\":2,\"reasonCode\":\"OTHER\"},\"resourceId\":\"trip-1\"}", "2ceb52004c070741dc1c6ec64c6942312392c6399c4ad0179b3427edbfe2e563" };
        yield return new object?[] { "reorder-booking", "CREATE_BOOKING", "trip-1", " { \"acceptedConditionsVersion\":4e0, \"pickupPointId\":\"pickup-1\", \"seats\":2.00 } ", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CREATE_BOOKING\",\"path\":\"/api/v1/trips/trip-1/bookings\",\"payload\":{\"acceptedConditionsVersion\":4,\"pickupPointId\":\"pickup-1\",\"seats\":2},\"resourceId\":\"trip-1\"}", "e0162256b28b188e7f47b70c7fa4858597b18a9e1722e4ce3ba0231c4b14a951" };
        yield return new object?[] { "numeric-exact", "UPDATE_PUBLICATION", "pub-1", "{\"a\":-0.00,\"b\":1e-3,\"c\":1200.0,\"d\":-1.20e2,\"e\":9007199254740991}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"a\":0,\"b\":0.001,\"c\":1200,\"d\":-120,\"e\":9007199254740991},\"resourceId\":\"pub-1\"}", "b6914d575c49633406a46881dc1547669e7f9658bba3dd2ea4eca4a258ac1321" };
        yield return new object?[] { "unicode-control", "UPDATE_PUBLICATION", "pub-1", "{\"x\":\"\\u00e9\\n\\t\\u0000\\\"\\\\\\uD83D\\uDE80\"}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"x\":\"\u00e9\\u000a\\u0009\\u0000\\\"\\\\\ud83d\ude80\"},\"resourceId\":\"pub-1\"}", "4f28bb9dc9a0c82dd9fb8d9052c3896e57ec2609fe590eee6ff311bc58c288db" };
        yield return new object?[] { "unicode-order", "UPDATE_PUBLICATION", "pub-1", "{\"\\uE000\":1,\"\\uD83D\\uDE80\":2,\"A\":3}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"A\":3,\"\ud83d\ude80\":2,\"\ue000\":1},\"resourceId\":\"pub-1\"}", "12387ef263bdc9304fe4d2afa6f07ca72bf67a84e822bfc73cd60f841b8c30bc" };
        yield return new object?[] { "null-present", "UPDATE_PUBLICATION", "pub-1", "{\"x\":null}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"x\":null},\"resourceId\":\"pub-1\"}", "6ffa0a8aec671754bb54a1aa5fb843f976b4710aa605c07c807daf0465a7cb74" };
        yield return new object?[] { "null-absent", "UPDATE_PUBLICATION", "pub-1", "{}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{},\"resourceId\":\"pub-1\"}", "d38011f5b572061d98fa529da729f76f81ab1219a9d1aeb80a65c850540f86ce" };
        yield return new object?[] { "array-order-a", "UPDATE_PUBLICATION", "pub-1", "{\"days\":[\"MON\",\"SUN\"]}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"days\":[\"MON\",\"SUN\"]},\"resourceId\":\"pub-1\"}", "7ba975f68386145f094dda0dd9b437b6f0dd35257172ca26d71d00a29c1eea16" };
        yield return new object?[] { "array-order-b", "UPDATE_PUBLICATION", "pub-1", "{\"days\":[\"SUN\",\"MON\"]}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"days\":[\"SUN\",\"MON\"]},\"resourceId\":\"pub-1\"}", "7db8d1c9c7e2e5858d44ade18dafc9b4410f254d211a86de3d1c1e6eb68e0bc3" };
        yield return new object?[] { "different-resource", "CREATE_BOOKING", "trip-2", "{\"seats\":2,\"pickupPointId\":\"pickup-1\",\"acceptedConditionsVersion\":4}", "{\"contract\":\"0.3\",\"method\":\"POST\",\"operation\":\"CREATE_BOOKING\",\"path\":\"/api/v1/trips/trip-2/bookings\",\"payload\":{\"acceptedConditionsVersion\":4,\"pickupPointId\":\"pickup-1\",\"seats\":2},\"resourceId\":\"trip-2\"}", "c09502e7632a9899527a7aae644f62b2ffa18c416511dec4b2370a60f9375155" };
        yield return new object?[] { "unicode-composed", "UPDATE_PUBLICATION", "pub-1", "{\"x\":\"\u00e9\"}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"x\":\"\u00e9\"},\"resourceId\":\"pub-1\"}", "dd53e0108938e7219d3e99d164d0aa88a8fa702f4acf2a22d0f75e07aaed5024" };
        yield return new object?[] { "unicode-decomposed", "UPDATE_PUBLICATION", "pub-1", "{\"x\":\"e\u0301\"}", "{\"contract\":\"0.3\",\"method\":\"PATCH\",\"operation\":\"UPDATE_PUBLICATION\",\"path\":\"/api/v1/published-routes/pub-1\",\"payload\":{\"x\":\"e\u0301\"},\"resourceId\":\"pub-1\"}", "1d07e4f80459aaa46f26169e2743ddb81a7beacb6ad9d8b2428ccb88e48da601" };
    }
    public static IEnumerable<object?[]> Invalid()
    {
        yield return new object?[] { "duplicate", "UPDATE_PUBLICATION", "pub-1", "{\"a\":1,\"a\":2}" };
        yield return new object?[] { "escaped-duplicate", "UPDATE_PUBLICATION", "pub-1", "{\"a\":1,\"\\u0061\":2}" };
        yield return new object?[] { "nested-duplicate", "UPDATE_PUBLICATION", "pub-1", "{\"a\":{\"x\":1,\"x\":2}}" };
        yield return new object?[] { "array-root", "UPDATE_PUBLICATION", "pub-1", "[]" };
        yield return new object?[] { "trailing", "UPDATE_PUBLICATION", "pub-1", "{}{}" };
        yield return new object?[] { "trailing-comma", "UPDATE_PUBLICATION", "pub-1", "{\"a\":1,}" };
        yield return new object?[] { "comment", "UPDATE_PUBLICATION", "pub-1", "{/*x*/}" };
        yield return new object?[] { "unpaired", "UPDATE_PUBLICATION", "pub-1", "{\"a\":\"\\uD800\"}" };
        yield return new object?[] { "exponent", "UPDATE_PUBLICATION", "pub-1", "{\"a\":1e129}" };
        yield return new object?[] { "too-many-digits", "UPDATE_PUBLICATION", "pub-1", "{\"a\":999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999}" };
        yield return new object?[] { "body-on-cancel", "CANCEL_BOOKING", "booking-1", "{}" };
        yield return new object?[] { "missing-body", "CREATE_PUBLICATION", null, null };
        yield return new object?[] { "bad-resource", "CREATE_BOOKING", "trip/1", "{}" };
        yield return new object?[] { "missing-resource", "UPDATE_TRIP", null, "{}" };
        yield return new object?[] { "unexpected-resource", "CREATE_PUBLICATION", "pub-1", "{}" };
        yield return new object?[] { "unknown-op", "OTHER", "pub-1", "{}" };
    }
    [Theory]
    [MemberData(nameof(Vectors))]
    public void MatchesSharedVector(string id, string op, string? resource, string? body, string canonical, string hash)
    {
        var raw = body is null ? null : Encoding.UTF8.GetBytes(body);
        Assert.Equal(canonical, CandidateCommandFingerprint.CanonicalCommand(op, resource, raw));
        Assert.Equal(hash, CandidateCommandFingerprint.Compute(op, resource, raw));
        Assert.NotEmpty(id);
    }
    [Theory]
    [MemberData(nameof(Invalid))]
    public void RejectsInvalidVector(string id, string op, string? resource, string? body)
    {
        Assert.NotEmpty(id);
        Assert.ThrowsAny<ArgumentException>(() => CandidateCommandFingerprint.Compute(op, resource, body is null ? null : Encoding.UTF8.GetBytes(body)));
    }
    [Fact]
    public void RejectsInvalidUtf8AndBom()
    {
        Assert.ThrowsAny<ArgumentException>(() => CandidateCommandFingerprint.Compute("UPDATE_TRIP", "trip-1", new byte[] {0x7b,0xff,0x7d}));
        Assert.ThrowsAny<ArgumentException>(() => CandidateCommandFingerprint.Compute("UPDATE_TRIP", "trip-1", new byte[] {0xef,0xbb,0xbf,0x7b,0x7d}));
    }
    [Fact]
    public void RejectsOversizedOrDeepBody()
    {
        Assert.ThrowsAny<ArgumentException>(() => CandidateCommandFingerprint.Compute("UPDATE_TRIP", "trip-1", new byte[65537]));
        string nested = "{\"a\":" + new string('[', 33) + "0" + new string(']', 33) + "}";
        Assert.ThrowsAny<ArgumentException>(() => CandidateCommandFingerprint.Compute("UPDATE_TRIP", "trip-1", Encoding.UTF8.GetBytes(nested)));
    }
    [Fact]
    public void FingerprintBindsPayloadAndResourceToCredential()
    {
        var body = Encoding.UTF8.GetBytes("{\"seats\":1}");
        var hash = CandidateCommandFingerprint.Compute("CREATE_BOOKING", "trip-1", body);
        var binding = new CommandBinding("actor", "testing", "CREATE_BOOKING", "trip-1", hash);
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var token = CandidateKeyRules.SignCandidate(binding, "test-kid", key, now);
        var missing = new OperationEvidence(EvidenceState.Missing);
        var changed = binding with { Fingerprint = CandidateCommandFingerprint.Compute("CREATE_BOOKING", "trip-1", Encoding.UTF8.GetBytes("{\"seats\":2}")) };
        Assert.Equal(KeyDecision.BindingMismatch, CandidateKeyRules.Evaluate(token, changed, now, _ => key, missing));
        Assert.Equal(KeyDecision.AdmitCandidate, CandidateKeyRules.Evaluate(token, binding, now, _ => key, missing));
        Assert.Equal(KeyDecision.ResultUnknown, CandidateKeyRules.Evaluate(token, binding, now.AddDays(31), _ => key, missing));
    }
}
