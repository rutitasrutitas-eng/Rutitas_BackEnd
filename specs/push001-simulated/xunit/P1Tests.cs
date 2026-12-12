using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Rutitas.PushInteropTests;

public class P1Tests
{
    private static readonly string[] Names =
    [
        "profile", "environment", "accountRef", "sessionRef", "installationId", "bindingRef",
        "generation", "destinationDigest", "keyDigest", "purpose", "idempotencyKey",
        "precondition", "challengeId", "nonce", "bodySha256", "expiresAtUtc"
    ];

    private static byte[] Read(string file) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));

    private static JsonElement Json(string file)
    {
        using var document = JsonDocument.Parse(Read(file));
        return document.RootElement.Clone();
    }

    private static string Hash(byte[] input) => Convert.ToHexStringLower(SHA256.HashData(input));

    private static byte[] Encode(string[] fields)
    {
        Assert.Equal(16, fields.Length);
        Assert.All(fields, field => Assert.True(field.Length > 0 && field.All(c => c is >= '!' and <= '~')));
        return Encoding.ASCII.GetBytes(string.Join("\n", fields));
    }

    private static string[] Candidate() => Json("vector.json").GetProperty("fields")
        .EnumerateArray().Select(f => f.GetProperty("value").GetString()!).ToArray();

    private static bool Verify(byte[] input)
    {
        using var key = ECDsa.Create();
        byte[] spki = Read("public.spki.der");
        key.ImportSubjectPublicKeyInfo(spki, out int consumed);
        Assert.Equal(spki.Length, consumed);
        Assert.Equal("1.2.840.10045.3.1.7", key.ExportParameters(false).Curve.Oid.Value);
        return key.VerifyData(input, Read("signature.der"), HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
    }

    [Fact]
    public void ReconstructsOriginalAndPinsContract()
    {
        var original = Json("original-referencia.json").GetProperty("fields").EnumerateArray()
            .Select(f => f.GetString()!).ToArray();
        byte[] bytes = Encode(original);
        Assert.Equal(442, bytes.Length);
        Assert.Equal(Read("original-transcript.bin"), bytes);
        Assert.Equal("9319634b96b6b4552d6f34b93cc398b61fefa4fb15ea2a6a6a19cc1dd178040b", Hash(bytes));
        Assert.Equal("4e743c4327c8042e700e6407f2f9e39fee636b0f4ff1585804eb425a860abdc3", Hash(Read("original-contrato.md")));
        var candidate = Candidate();
        Assert.Equal(new[] { 8 }, Enumerable.Range(0, 16).Where(i => original[i] != candidate[i]).ToArray());
    }

    [Fact]
    public void VerifiesCandidateSignatureAndInputDigests()
    {
        var fields = Candidate();
        Assert.Equal(Names, Json("vector.json").GetProperty("fields").EnumerateArray()
            .Select(f => f.GetProperty("name").GetString()).ToArray());
        byte[] bytes = Encode(fields);
        Assert.Equal(Read("transcript.bin"), bytes);
        Assert.Equal(442, bytes.Length);
        Assert.Equal("91638e128d963556b76dc9bfc4757106514d7bb367c084fcc28499fae24ffd83", Hash(bytes));
        Assert.Equal(fields[7], Hash(Encoding.UTF8.GetBytes(Json("body.json").GetProperty("fcmToken").GetString()!)));
        Assert.Equal(fields[8], Hash(Read("public.spki.der")));
        Assert.Equal(fields[14], Hash(Read("body.json")));
        Assert.True(Verify(bytes));
    }

    public static IEnumerable<object[]> FieldNames => Names.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(FieldNames))]
    public void RejectsSingleFieldChange(string fieldName)
    {
        int i = Array.IndexOf(Names, fieldName);
        var fields = Candidate();
        var field = Json("vector.json").GetProperty("fields")[i];
        Assert.Equal(fieldName, field.GetProperty("name").GetString());
        string changed = field.GetProperty("negativeValue").GetString()!;
        Assert.NotEqual(fields[i], changed);
        fields[i] = changed;
        Assert.False(Verify(Encode(fields)));
    }
}
