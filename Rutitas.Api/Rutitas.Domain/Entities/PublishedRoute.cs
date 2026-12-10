using System.Collections.Immutable;

namespace Rutitas.Domain.Entities;

// Separate from the existing catalog Route and from future TripInstance.
public sealed record PublicationLocation(string Name, double Lat, double Lng);
public sealed record PublicationMoney(int AmountMinor, string Currency);
public sealed record PublicationPickupPoint(string PickupPointId, PublicationLocation Location, int Order);

public sealed record PublishedRoute(
    string PublishedRouteId,
    string OwnerId,
    string? CatalogRouteId,
    PublicationLocation Origin,
    PublicationLocation Destination,
    bool Recurring,
    ImmutableArray<string> Days,
    string DepartureLocalTime,
    string TimeZoneId,
    int DefaultCapacity,
    PublicationMoney DefaultPricePerSeat,
    int DefaultOperationalDurationMinutes,
    int DefaultWaitMinutes,
    ImmutableArray<PublicationPickupPoint> PickupPoints,
    string Status,
    long Version);
