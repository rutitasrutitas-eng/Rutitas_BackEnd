using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;

namespace Rutitas.Application.RecurringPublications;

// Isolated service for the four candidate operations. No DI or HTTP registration.
// Do not use as a connected writer until C08 and transactional authority are validated.
public sealed class PublicationService(IPublishedRouteRepository repository, IPublicationAuthority authority)
{
    private const long MaxVersion = 9007199254740991L;
    private static readonly ImmutableArray<string> Week = ["MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN"];
    private static readonly ImmutableArray<string> Editable = ["recurring", "days", "departureLocalTime",
        "defaultCapacity", "defaultPricePerSeat", "defaultOperationalDurationMinutes", "defaultWaitMinutes"];
    private static readonly Regex IdPattern = new(@"\A[A-Za-z0-9_-]{1,64}\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex CatalogPattern = new(@"\A[a-fA-F0-9]{24}\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex TimePattern = new(@"\A([01][0-9]|2[0-3]):[0-5][0-9]\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public async Task<PublicationPage> ListAsync(string actorId, string scope = "visible", int page = 1,
        int pageSize = 20, CancellationToken cancellationToken = default)
    {
        await RequireActorAsync(actorId, cancellationToken);
        if (scope is not ("visible" or "mine") || page < 1 || pageSize is < 1 or > 100)
            throw Invalid();
        var snapshot = await repository.SnapshotAsync(cancellationToken);
        var visible = new List<PublishedRoute>();
        foreach (var item in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (scope == "mine")
            {
                if (item.OwnerId == actorId) visible.Add(item);
            }
            else if (item.Status == "PUBLISHED" && await authority.CanViewAsync(actorId, item, cancellationToken))
                visible.Add(item);
        }
        var skip = (long)(page - 1) * pageSize;
        var items = ImmutableArray.CreateBuilder<PublicationView>();
        if (skip < visible.Count)
        {
            foreach (var x in visible.OrderBy(x => x.PublishedRouteId, StringComparer.Ordinal).Skip((int)skip).Take(pageSize))
            {
                var owner = scope == "mine";
                var editable = owner && x.Status == "PUBLISHED" && await authority.CanWriteAsync(actorId, x, cancellationToken);
                items.Add(ToView(x, owner, editable));
            }
        }
        return new(items.ToImmutable(), page, pageSize, visible.Count, (visible.Count + (long)pageSize - 1) / pageSize);
    }

    public async Task<PublicationView> GetAsync(string actorId, string id, CancellationToken cancellationToken = default)
    {
        await RequireActorAsync(actorId, cancellationToken);
        RequireId(id);
        var item = await repository.FindAsync(id, cancellationToken) ?? throw Missing();
        var owner = item.OwnerId == actorId;
        if (!owner && (item.Status != "PUBLISHED" || !await authority.CanViewAsync(actorId, item, cancellationToken)))
            throw Missing();
        return ToView(item, owner, owner && item.Status == "PUBLISHED" && await authority.CanWriteAsync(actorId, item, cancellationToken));
    }

    public async Task<PublicationView> CreateIsolatedAsync(string actorId, CreatePublication input,
        CancellationToken cancellationToken = default)
    {
        await RequireActorAsync(actorId, cancellationToken);
        var item = PrepareCreation(actorId, input);
        if (!await authority.CanWriteAsync(actorId, item, cancellationToken)) throw Forbidden();
        if (!await repository.TryInsertAsync(item, cancellationToken))
            throw new PublicationRuleException("TEMPORARILY_UNAVAILABLE", 503);
        return ToView(item, true, true);
    }

    // Build and validate the proposal before consulting the server-side write authority.
    public static PublishedRoute PrepareCreation(string actorId, CreatePublication input)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            throw new PublicationRuleException("UNAUTHENTICATED", 401);
        if (input is null || input.PickupPoints.IsDefaultOrEmpty || input.PickupPoints.Length > 20)
            throw Invalid();
        var pickup = ImmutableArray.CreateBuilder<PublicationPickupPoint>();
        var orders = new HashSet<int>();
        foreach (var point in input.PickupPoints)
        {
            if (point is null || point.Order is < 0 or > 19 || !orders.Add(point.Order)) throw Invalid();
            CheckLocation(point.Location);
            pickup.Add(new(Guid.NewGuid().ToString("N"), point.Location, point.Order));
        }
        var item = new PublishedRoute(Guid.NewGuid().ToString("N"), actorId, input.CatalogRouteId,
            input.Origin, input.Destination, input.Recurring, CanonicalDays(input.Days), input.DepartureLocalTime,
            input.TimeZoneId, input.DefaultCapacity, input.DefaultPricePerSeat,
            input.DefaultOperationalDurationMinutes, input.DefaultWaitMinutes,
            pickup.OrderBy(x => x.Order).ToImmutableArray(), "PUBLISHED", 1);
        Validate(item);
        return item;
    }

    public async Task<PublicationView> UpdateIsolatedAsync(string actorId, string id, UpdatePublication input,
        CancellationToken cancellationToken = default)
    {
        await RequireActorAsync(actorId, cancellationToken);
        RequireId(id);
        var current = await repository.FindAsync(id, cancellationToken) ?? throw Missing();
        var (changed, _) = PrepareUpdate(actorId, current, input);
        if (!await authority.CanWriteAsync(actorId, changed, cancellationToken)) throw Forbidden();
        if (!await repository.TryReplaceAsync(changed, actorId, input.ExpectedVersion, cancellationToken)) throw Conflict();
        return ToView(changed, true, true);
    }

    // Validate an owner edit against the revision it observed. The caller must still
    // recheck write authority and swap the exact expected revision atomically.
    public static (PublishedRoute Changed, bool Same) PrepareUpdate(string actorId, PublishedRoute current,
        UpdatePublication input)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (string.IsNullOrWhiteSpace(actorId) || input is null || input.ExpectedVersion is < 1 or > MaxVersion ||
            (input.Recurring is null && input.Days is null && input.DepartureLocalTime is null &&
             input.DefaultCapacity is null && input.DefaultPricePerSeat is null &&
             input.DefaultOperationalDurationMinutes is null && input.DefaultWaitMinutes is null)) throw Invalid();
        if (current.OwnerId != actorId) throw Missing();
        if (current.Status != "PUBLISHED") throw new PublicationRuleException("PUBLICATION_NOT_EDITABLE", 409);
        if (current.Version != input.ExpectedVersion) throw Conflict();
        var changed = current with
        {
            Recurring = input.Recurring ?? current.Recurring,
            Days = input.Days is { } days ? CanonicalDays(days) : current.Days,
            DepartureLocalTime = input.DepartureLocalTime ?? current.DepartureLocalTime,
            DefaultCapacity = input.DefaultCapacity ?? current.DefaultCapacity,
            DefaultPricePerSeat = input.DefaultPricePerSeat ?? current.DefaultPricePerSeat,
            DefaultOperationalDurationMinutes = input.DefaultOperationalDurationMinutes ?? current.DefaultOperationalDurationMinutes,
            DefaultWaitMinutes = input.DefaultWaitMinutes ?? current.DefaultWaitMinutes
        };
        Validate(changed);
        // Candidate no-op rule: no version change, but still compare-and-swap against the observed revision.
        bool same = current.Recurring == changed.Recurring && current.Days.SequenceEqual(changed.Days) &&
            current.DepartureLocalTime == changed.DepartureLocalTime && current.DefaultCapacity == changed.DefaultCapacity &&
            current.DefaultPricePerSeat == changed.DefaultPricePerSeat &&
            current.DefaultOperationalDurationMinutes == changed.DefaultOperationalDurationMinutes &&
            current.DefaultWaitMinutes == changed.DefaultWaitMinutes;
        if (!same && current.Version == MaxVersion) throw new PublicationRuleException("PUBLICATION_NOT_EDITABLE", 409);
        return (same ? current : changed with { Version = current.Version + 1 }, same);
    }

    private async Task RequireActorAsync(string actorId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actorId) || !await authority.IsActiveAsync(actorId, cancellationToken))
            throw new PublicationRuleException("UNAUTHENTICATED", 401);
    }

    private static void RequireId(string id)
    {
        if (id is null || !IdPattern.IsMatch(id)) throw Invalid();
    }

    private static ImmutableArray<string> CanonicalDays(ImmutableArray<string> days)
    {
        if (days.IsDefault || days.Length > 7 || days.Any(x => !Week.Contains(x)) || days.Distinct().Count() != days.Length)
            throw Invalid();
        return Week.Where(x => days.Contains(x)).ToImmutableArray();
    }

    private static void CheckLocation(PublicationLocation location)
    {
        if (location is null || string.IsNullOrWhiteSpace(location.Name) || location.Name.Length > 160 ||
            !double.IsFinite(location.Lat) || !double.IsFinite(location.Lng) || location.Lat is < -90 or > 90 ||
            location.Lng is < -180 or > 180) throw Invalid();
        // Coordinates are never accepted as verified solely by range. Authority must verify provenance.
    }

    private static void Validate(PublishedRoute item)
    {
        if (item.CatalogRouteId is not null && !CatalogPattern.IsMatch(item.CatalogRouteId)) throw Invalid();
        CheckLocation(item.Origin);
        CheckLocation(item.Destination);
        if (item.Recurring != !item.Days.IsEmpty || item.TimeZoneId != "America/Mexico_City" ||
            item.DepartureLocalTime is null || !TimePattern.IsMatch(item.DepartureLocalTime) ||
            item.DefaultCapacity is < 1 or > 4 || item.DefaultOperationalDurationMinutes is < 5 or > 240 ||
            item.DefaultWaitMinutes is < 0 or > 10 || item.DefaultPricePerSeat is null ||
            item.DefaultPricePerSeat.Currency != "MXN" || item.DefaultPricePerSeat.AmountMinor is < 0 or > 10000)
            throw Invalid();
    }

    public static PublicationView ToReadOnlyView(PublishedRoute publication, bool owner) =>
        ToView(publication, owner, false);

    // Owner projection that advertises the fields a connected writer may edit.
    public static PublicationView ToOwnerView(PublishedRoute publication, bool editable) =>
        ToView(publication, true, editable);

    private static PublicationView ToView(PublishedRoute x, bool owner, bool editable) => new(x.PublishedRouteId,
        x.CatalogRouteId, x.Origin, x.Destination, x.Recurring, x.Days, x.DepartureLocalTime, x.TimeZoneId,
        x.DefaultCapacity, x.Status, x.Version, x.DefaultPricePerSeat, x.DefaultOperationalDurationMinutes,
        x.DefaultWaitMinutes, x.PickupPoints, owner ? "OWNER" : "VISIBLE",
        owner ? (editable ? Editable : ImmutableArray<string>.Empty) : null);

    private static PublicationRuleException Invalid() => new("INVALID_REQUEST", 400);
    private static PublicationRuleException Missing() => new("NOT_FOUND", 404);
    private static PublicationRuleException Forbidden() => new("FORBIDDEN", 403);
    private static PublicationRuleException Conflict() => new("VERSION_CONFLICT", 409);
}
