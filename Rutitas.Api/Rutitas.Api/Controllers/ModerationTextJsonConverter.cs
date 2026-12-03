using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rutitas.Api.Controllers;

public sealed class ModerationTextJsonConverter
    : JsonConverter<ModerationTextDto>
{
    public override ModerationTextDto Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document =
            JsonDocument.ParseValue(ref reader);

        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw InvalidRequest();
        }

        string? context = null;
        string? text = null;

        var seenContext = false;
        var seenText = false;

        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind !=
                JsonValueKind.String)
            {
                throw InvalidRequest();
            }

            switch (property.Name)
            {
                case "context" when !seenContext:
                    seenContext = true;
                    context = property.Value.GetString();
                    break;

                case "text" when !seenText:
                    seenText = true;
                    text = property.Value.GetString();
                    break;

                default:
                    throw InvalidRequest();
            }
        }

        if (!seenContext || !seenText)
        {
            throw InvalidRequest();
        }

        return new ModerationTextDto
        {
            Context = context,
            Text = text
        };
    }

    public override void Write(
        Utf8JsonWriter writer,
        ModerationTextDto value,
        JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("context", value.Context);
        writer.WriteString("text", value.Text);
        writer.WriteEndObject();
    }

    private static JsonException InvalidRequest() =>
        new("Invalid moderation request.");
}
