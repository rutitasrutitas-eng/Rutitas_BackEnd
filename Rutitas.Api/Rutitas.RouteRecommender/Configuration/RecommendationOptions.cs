namespace Rutitas.RouteRecommender.Configuration;

/// <summary>Immutable ranking thresholds and weights. Distances are straight-line kilometers.</summary>
public sealed record RecommendationOptions
{
    public double MaxPickupDistanceKm { get; init; } = 3;
    public double MaxDropoffDistanceKm { get; init; } = 3;
    public double MaxDepartureDifferenceMinutes { get; init; } = 120;
    public double OriginWeight { get; init; } = .30;
    public double DestinationWeight { get; init; } = .30;
    public double TimeWeight { get; init; } = .20;
    public double RouteWeight { get; init; } = .15;
    public double SeatsWeight { get; init; } = .05;
    public int MaxCandidates { get; init; } = 1000;
    public int MaxStopsPerTrip { get; init; } = 32;
    public int MaxResults { get; init; } = 50;

    internal void Validate()
    {
        if (!Positive(MaxPickupDistanceKm) || !Positive(MaxDropoffDistanceKm) ||
            !Positive(MaxDepartureDifferenceMinutes) || MaxCandidates is < 1 or > 10000 ||
            MaxStopsPerTrip is < 0 or > 128 || MaxResults is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(RecommendationOptions), "Invalid recommendation limits.");
        double[] weights = [OriginWeight, DestinationWeight, TimeWeight, RouteWeight, SeatsWeight];
        if (weights.Any(w => !double.IsFinite(w) || w < 0) || Math.Abs(weights.Sum() - 1) > 1e-9)
            throw new ArgumentException("Weights must be nonnegative and sum to 1.", nameof(RecommendationOptions));
    }

    private static bool Positive(double value) => double.IsFinite(value) && value > 0;
}
