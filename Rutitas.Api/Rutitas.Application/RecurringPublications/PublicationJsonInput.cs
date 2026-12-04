using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rutitas.Application.RecurringPublications;

// Strict candidate request parser; intentionally not registered with the live MVC pipeline.
public static class PublicationJsonInput
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 16
    };

    public static CreatePublication ParseCreate(string json) => Parse<CreatePublication>(json, true);
    public static UpdatePublication ParseUpdate(string json) => Parse<UpdatePublication>(json, false);

    private static T Parse<T>(string json, bool create) where T : class
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > 65536) throw Invalid();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw Invalid();
            Check(doc.RootElement, create, true);
            if (!create && doc.RootElement.EnumerateObject().Count() < 2) throw Invalid();
            return doc.RootElement.Deserialize<T>(Options) ?? throw Invalid();
        }
        catch (JsonException) { throw Invalid(); }
    }

    private static void Check(JsonElement node, bool create, bool root = false)
    {
        if (node.ValueKind == JsonValueKind.Null) throw Invalid();
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Invalid();
                if (root && create && property.Name == "catalogRouteId" && property.Value.ValueKind == JsonValueKind.Null) continue;
                Check(property.Value, create);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var child in node.EnumerateArray()) Check(child, create);
    }
    private static PublicationRuleException Invalid() => new("INVALID_REQUEST", 400);
}
