using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rutitas.Application.RecurringIdempotency;

// Candidate encoding only. Validate the operation-specific DTO and authorization first.
// No issuer, credential, persistent claim or product registration is provided here.
public static class CandidateCommandFingerprint
{
    private const int MaxBody = 65536;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Regex IdPattern = new(@"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex NumberPattern = new(@"\A(-?)(0|[1-9][0-9]*)(?:\.([0-9]+))?(?:[eE]([+-]?[0-9]+))?\z", RegexOptions.CultureInvariant);

    public static string CanonicalCommand(string operation, string? resourceId, byte[]? body)
    {
        if (operation == "CREATE_PUBLICATION" ? resourceId is not null : resourceId is null || !IdPattern.IsMatch(resourceId))
            throw new ArgumentException("Invalid resource binding.");
        var (method, path) = operation switch
        {
            "CREATE_PUBLICATION" => ("POST", "/api/v1/published-routes"),
            "UPDATE_PUBLICATION" => ("PATCH", $"/api/v1/published-routes/{resourceId}"),
            "CREATE_TRIP" => ("POST", $"/api/v1/published-routes/{resourceId}/trips"),
            "UPDATE_TRIP" => ("PATCH", $"/api/v1/trips/{resourceId}"),
            "CREATE_BOOKING" => ("POST", $"/api/v1/trips/{resourceId}/bookings"),
            "CANCEL_BOOKING" => ("POST", $"/api/v1/bookings/{resourceId}/cancel"),
            "CANCEL_TRIP" => ("POST", $"/api/v1/trips/{resourceId}/cancel"),
            _ => throw new ArgumentException("Unknown operation.")
        };
        var output = new StringBuilder();
        output.Append("{\"contract\":\"0.3\",\"method\":"); Quote(output, method);
        output.Append(",\"operation\":"); Quote(output, operation);
        output.Append(",\"path\":"); Quote(output, path);
        output.Append(",\"payload\":");
        if (operation == "CANCEL_BOOKING")
        {
            if (body is not null) throw new ArgumentException("Bodyless command required.");
            output.Append("null");
        }
        else
        {
            if (body is null || body.Length is < 1 or > MaxBody) throw new ArgumentException("Invalid body length.");
            // Validate UTF-8 before JSON parsing; reject BOM explicitly.
            if (body.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) throw new ArgumentException("BOM not accepted.");
            StrictUtf8.GetCharCount(body);
            try
            {
                using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Object required.");
                Write(output, doc.RootElement);
            }
            catch (JsonException) { throw new ArgumentException("Invalid JSON."); }
            catch (InvalidOperationException) { throw new ArgumentException("Invalid JSON string."); }
        }
        output.Append(",\"resourceId\":");
        if (resourceId is null) output.Append("null"); else Quote(output, resourceId);
        output.Append('}');
        if (StrictUtf8.GetByteCount(output.ToString()) > 262144) throw new ArgumentException("Canonical output too large.");
        return output.ToString();
    }

    public static string Compute(string operation, string? resourceId, byte[]? body) =>
        Convert.ToHexString(SHA256.HashData(StrictUtf8.GetBytes(CanonicalCommand(operation, resourceId, body)))).ToLowerInvariant();

    private static void Write(StringBuilder output, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var props = value.EnumerateObject().ToArray();
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in props)
                    if (!names.Add(p.Name)) throw new ArgumentException("Duplicate JSON field.");
                output.Append('{');
                bool first = true;
                foreach (var p in props.OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first) output.Append(',');
                    first = false; Quote(output, p.Name); output.Append(':'); Write(output, p.Value);
                }
                output.Append('}'); break;
            case JsonValueKind.Array:
                output.Append('['); bool next = false;
                foreach (var item in value.EnumerateArray())
                {
                    if (next) output.Append(','); next = true; Write(output, item);
                }
                output.Append(']'); break;
            case JsonValueKind.String: Quote(output, value.GetString()!); break;
            case JsonValueKind.Number: output.Append(Number(value.GetRawText())); break;
            case JsonValueKind.True: output.Append("true"); break;
            case JsonValueKind.False: output.Append("false"); break;
            case JsonValueKind.Null: output.Append("null"); break;
            default: throw new ArgumentException("Invalid JSON type.");
        }
    }

    private static void Quote(StringBuilder output, string value)
    {
        StrictUtf8.GetByteCount(value); // Reject unpaired UTF-16 surrogate values.
        output.Append('"');
        foreach (char c in value)
        {
            if (c == '"' || c == '\\') { output.Append('\\'); output.Append(c); }
            else if (c < 0x20) { output.Append("\\u"); output.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); }
            else output.Append(c);
        }
        output.Append('"');
    }

    private static string Number(string raw)
    {
        var m = NumberPattern.Match(raw);
        if (!m.Success || raw.Length > 260) throw new ArgumentException("Invalid number.");
        string integer = m.Groups[2].Value, fraction = m.Groups[3].Value;
        int exp = 0;
        if (m.Groups[4].Success && (!int.TryParse(m.Groups[4].Value, NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out exp) || exp is < -128 or > 128)) throw new ArgumentException("Number exponent out of bounds.");
        if (integer.Length + fraction.Length > 128) throw new ArgumentException("Number digits out of bounds.");
        string digits = (integer + fraction).TrimStart('0');
        if (digits.Length == 0) return "0";
        int scale = fraction.Length - exp;
        while (digits.EndsWith('0')) { digits = digits[..^1]; scale--; }
        string result = scale <= 0 ? digits + new string('0', -scale)
            : scale >= digits.Length ? "0." + new string('0', scale - digits.Length) + digits
            : digits.Insert(digits.Length - scale, ".");
        return m.Groups[1].Value + result;
    }
}
