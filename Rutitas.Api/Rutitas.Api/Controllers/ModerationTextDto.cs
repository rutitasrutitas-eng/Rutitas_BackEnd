using System.Text.Json.Serialization;

namespace Rutitas.Api.Controllers;

[System.Text.Json.Serialization.JsonConverter(typeof(ModerationTextJsonConverter))]
public sealed class ModerationTextDto
{
    [JsonPropertyName("context")]
    public string? Context { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }
}

public sealed record ModerationResponseDto(
    [property: JsonPropertyName("moderationId")]
    Guid ModerationId,

    [property: JsonPropertyName("decision")]
    string Decision,

    [property: JsonPropertyName("policyVersion")]
    string PolicyVersion,

    [property: JsonPropertyName("evaluatedAtUtc")]
    DateTimeOffset EvaluatedAtUtc);
