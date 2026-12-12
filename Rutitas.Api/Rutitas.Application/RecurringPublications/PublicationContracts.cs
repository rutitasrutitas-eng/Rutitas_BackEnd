using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Rutitas.Domain.Entities;

namespace Rutitas.Application.RecurringPublications;

// These are service-boundary candidates, not HTTP model binding contracts yet.
public sealed record PublicationPickupInput(PublicationLocation Location, int Order);
public sealed record CreatePublication(
    string? CatalogRouteId, PublicationLocation Origin, PublicationLocation Destination,
    bool Recurring, ImmutableArray<string> Days, string DepartureLocalTime, string TimeZoneId,
    int DefaultCapacity, PublicationMoney DefaultPricePerSeat,
    int DefaultOperationalDurationMinutes, int DefaultWaitMinutes,
    ImmutableArray<PublicationPickupInput> PickupPoints);

// Null means absent at this isolated service boundary. The future HTTP adapter must
// reject explicit null, unknown properties and duplicate keys before mapping here.
public sealed record UpdatePublication(
    long ExpectedVersion, bool? Recurring = null, ImmutableArray<string>? Days = null,
    string? DepartureLocalTime = null, int? DefaultCapacity = null,
    PublicationMoney? DefaultPricePerSeat = null, int? DefaultOperationalDurationMinutes = null,
    int? DefaultWaitMinutes = null);

// Explicit projection: never serialize the domain entity (contains OwnerId).
public sealed record PublicationView(
    string PublishedRouteId, string? CatalogRouteId, PublicationLocation Origin,
    PublicationLocation Destination, bool Recurring, ImmutableArray<string> Days,
    string DepartureLocalTime, string TimeZoneId, int DefaultCapacity, string Status, long Version,
    PublicationMoney DefaultPricePerSeat, int DefaultOperationalDurationMinutes,
    int DefaultWaitMinutes, ImmutableArray<PublicationPickupPoint> PickupPoints, string Projection,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ImmutableArray<string>? EditableFields);

public sealed record PublicationPage(ImmutableArray<PublicationView> Items, int Page,
    int PageSize, long Total, long TotalPages);

public sealed class PublicationRuleException(string code, int status) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
