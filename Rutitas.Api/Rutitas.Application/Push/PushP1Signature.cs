using System.Security.Cryptography;
using System.Text;

namespace Rutitas.Application.Push;

public static class PushP1Signature
{
    public static byte[] Encode(IReadOnlyList<string> fields)
    {
        if (fields.Count != 16 || fields.Any(field =>
                string.IsNullOrEmpty(field) || field.Any(c => c is < '!' or > '~')))
            throw new ArgumentException("Invalid P1 transcript fields.", nameof(fields));

        return Encoding.ASCII.GetBytes(string.Join('\n', fields));
    }

    public static bool Verify(ReadOnlySpan<byte> transcript, ReadOnlySpan<byte> spki,
        ReadOnlySpan<byte> derSignature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out var consumed);
            return consumed == spki.Length &&
                   key.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7" &&
                   key.VerifyData(transcript, derSignature, HashAlgorithmName.SHA256,
                       DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
