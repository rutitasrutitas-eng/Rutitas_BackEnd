using Rutitas.RouteRecommender.Algorithms;
using Rutitas.RouteRecommender.Configuration;
using Rutitas.RouteRecommender.Models;

namespace Rutitas.RouteRecommender.Services;

/// <summary>Rule-based eligibility with optional offline-trained synthetic ranking.</summary>
public sealed class RouteRecommendationService : IRouteRecommendationService
{
    public const string Version = "content-rules-v1";
    private readonly RecommendationOptions _options;
    private readonly TrainedRouteModel? _model;

    public RouteRecommendationService(RecommendationOptions? options = null, TrainedRouteModel? model = null)
    {
        _options = options ?? new RecommendationOptions();
        _options.Validate();
        _model = model;
    }

    public RecommendationResponse Recommend(RecommendationRequest request, IReadOnlyCollection<TripCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(candidates);
        GeoDistance.Validate(request.Origin);
        GeoDistance.Validate(request.Destination);
        if (request.DesiredDeparture == default)
            throw new ArgumentException("DesiredDeparture must be specified with a UTC offset.", nameof(request));
        if (request.RequiredSeats is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(request), "RequiredSeats must be from 1 to 20.");
        if (GeoDistance.HaversineKm(request.Origin, request.Destination) < .05)
            throw new ArgumentException("Origin and destination must be at least 50 meters apart.", nameof(request));
        if (candidates.Count > _options.MaxCandidates)
            throw new ArgumentOutOfRangeException(nameof(candidates), "Too many candidates.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<TripRecommendation>();
        foreach (var trip in candidates)
        {
            ValidateCandidate(trip);
            if (!ids.Add(trip.TripId))
                throw new ArgumentException("TripId values must be unique.", nameof(candidates));
            if (trip.Status != TripStatus.Scheduled || trip.AvailableSeats < request.RequiredSeats)
                continue;

            var points = new List<GeoPoint> { trip.Origin };
            var times = new List<DateTimeOffset?> { trip.Departure };
            if (trip.Stops is not null)
                foreach (var stop in trip.Stops)
                {
                    points.Add(stop.Location);
                    times.Add(stop.Departure);
                }
            points.Add(trip.Destination);
            times.Add(null);

            TripRecommendation? best = null;
            for (int pickupIndex = 0; pickupIndex < points.Count - 1; pickupIndex++)
            {
                if (times[pickupIndex] is not DateTimeOffset pickupTime) continue;
                double pickupKm = GeoDistance.HaversineKm(request.Origin, points[pickupIndex]);
                if (pickupKm > _options.MaxPickupDistanceKm) continue;
                double timeMinutes = Math.Abs((pickupTime - request.DesiredDeparture).TotalMinutes);
                if (timeMinutes > _options.MaxDepartureDifferenceMinutes) continue;

                for (int dropoffIndex = pickupIndex + 1; dropoffIndex < points.Count; dropoffIndex++)
                {
                    double dropoffKm = GeoDistance.HaversineKm(request.Destination, points[dropoffIndex]);
                    if (dropoffKm > _options.MaxDropoffDistanceKm) continue;
                    double direction = DirectionSimilarity(request.Origin, request.Destination,
                        points[pickupIndex], points[dropoffIndex]);
                    if (direction <= 0) continue;

                    double originCloseness = 1 - pickupKm / _options.MaxPickupDistanceKm;
                    double destinationCloseness = 1 - dropoffKm / _options.MaxDropoffDistanceKm;
                    double timeCloseness = 1 - timeMinutes / _options.MaxDepartureDifferenceMinutes;
                    double seatCushion = Math.Min(1, (double)trip.AvailableSeats / (request.RequiredSeats + 3));
                    double score = _model is null
                        ? 100 * (_options.OriginWeight * originCloseness +
                            _options.DestinationWeight * destinationCloseness +
                            _options.TimeWeight * timeCloseness +
                            _options.RouteWeight * direction +
                            _options.SeatsWeight * seatCushion)
                        : 100 * _model.Predict(originCloseness, destinationCloseness,
                            timeCloseness, direction, seatCushion);
                    // Keep full precision for pair selection; round only the public response.
                    var reasons = new List<string> { "route_order_compatible", "scheduled_trip", "seats_available" };
                    if (pickupKm <= 1) reasons.Add("pickup_within_1_km");
                    if (dropoffKm <= 1) reasons.Add("dropoff_within_1_km");
                    if (timeMinutes <= 15) reasons.Add("departure_within_15_min");
                    if (_model is not null) reasons.Add("synthetic_model_rank");
                    var candidate = new TripRecommendation(trip.TripId, score, pickupKm, dropoffKm,
                        timeMinutes, trip.AvailableSeats, reasons.ToArray(), _model is null ? Version : TrainedRouteModel.Version);
                    if (best is null || Compare(candidate, best) < 0) best = candidate;
                }
            }
            if (best is not null) results.Add(best);
        }

        var ordered = results.OrderBy(x => x, Comparer<TripRecommendation>.Create(Compare))
            .Take(_options.MaxResults)
            .Select(x => x with
            {
                Score = Round(x.Score),
                PickupDistanceKm = Round(x.PickupDistanceKm),
                DropoffDistanceKm = Round(x.DropoffDistanceKm),
                DepartureDifferenceMinutes = Round(x.DepartureDifferenceMinutes)
            }).ToArray();
        return new RecommendationResponse(ordered, _model is null ? Version : TrainedRouteModel.Version);
    }

    private void ValidateCandidate(TripCandidate? trip)
    {
        if (trip is null) throw new ArgumentException("Null trip candidate.", nameof(trip));
        if (string.IsNullOrWhiteSpace(trip.TripId) || trip.TripId.Length > 128)
            throw new ArgumentException("TripId must contain 1 to 128 characters.", nameof(trip));
        GeoDistance.Validate(trip.Origin);
        GeoDistance.Validate(trip.Destination);
        if (trip.Departure == default)
            throw new ArgumentException("Trip departure must be specified with a UTC offset.", nameof(trip));
        if (trip.AvailableSeats is < 0 or > 20 || !Enum.IsDefined(trip.Status))
            throw new ArgumentException("Invalid seat count or trip status.", nameof(trip));
        if (trip.Stops?.Count > _options.MaxStopsPerTrip)
            throw new ArgumentException("Too many trip stops.", nameof(trip));
        var prior = trip.Departure;
        if (trip.Stops is not null)
            foreach (var stop in trip.Stops)
            {
                if (stop is null) throw new ArgumentException("Null trip stop.", nameof(trip));
                GeoDistance.Validate(stop.Location);
                if (stop.Departure is { } time)
                {
                    if (time == default) throw new ArgumentException("Invalid stop departure.", nameof(trip));
                    if (time < prior) throw new ArgumentException("Stop departure times must be chronological.", nameof(trip));
                    prior = time;
                }
            }
    }

    private static int Compare(TripRecommendation a, TripRecommendation b)
    {
        int result = b.Score.CompareTo(a.Score);
        if (result != 0) return result;
        result = a.PickupDistanceKm.CompareTo(b.PickupDistanceKm);
        if (result != 0) return result;
        result = a.DropoffDistanceKm.CompareTo(b.DropoffDistanceKm);
        if (result != 0) return result;
        result = a.DepartureDifferenceMinutes.CompareTo(b.DepartureDifferenceMinutes);
        return result != 0 ? result : StringComparer.Ordinal.Compare(a.TripId, b.TripId);
    }

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    // Cosine of the two initial great-circle bearings. Negative values imply opposite direction.
    private static double DirectionSimilarity(GeoPoint requestedFrom, GeoPoint requestedTo,
        GeoPoint tripFrom, GeoPoint tripTo)
    {
        if (GeoDistance.HaversineKm(tripFrom, tripTo) < .05) return 0;
        double angle = InitialBearing(requestedFrom, requestedTo) - InitialBearing(tripFrom, tripTo);
        return Math.Max(0, Math.Cos(angle));
    }

    private static double InitialBearing(GeoPoint from, GeoPoint to)
    {
        double lat1 = from.Latitude * Math.PI / 180;
        double lat2 = to.Latitude * Math.PI / 180;
        double lon = (to.Longitude - from.Longitude) * Math.PI / 180;
        return Math.Atan2(Math.Sin(lon) * Math.Cos(lat2),
            Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(lon));
    }
}
