using Rutitas.Application.Maps;
using Rutitas.Infrastructure.Maps;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class MapsMockTests
{
    private readonly MockMapsProvider _provider =
        new(TimeProvider.System);

    private static readonly Coordinate A =
        new(20m, -99m);

    private static readonly Coordinate B =
        new(20.01m, -99.01m);

    private static readonly Coordinate C =
        new(20.02m, -99.02m);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("A")]
    [InlineData("a\nb")]
    public void InvalidSearchText_IsRejected(string text)
    {
        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateSearch(
                new SearchQuery(text)));
    }

    [Fact]
    public void SearchLength_IsBounded()
    {
        MapsValidator.ValidateSearch(
            new SearchQuery(new string('a', 160)));

        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateSearch(
                new SearchQuery(new string('a', 161))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    public void InvalidLimit_IsRejected(int limit)
    {
        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateSearch(
                new SearchQuery("MOCK", limit)));
    }

    [Theory]
    [InlineData("mx")]
    [InlineData("MEX")]
    [InlineData("M1")]
    [InlineData("")]
    public void InvalidCountry_IsRejected(string country)
    {
        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateCountry(country));
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -181)]
    public void InvalidCoordinate_IsRejected(
        int latitude, int longitude)
    {
        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateCoordinate(
                new Coordinate(latitude, longitude)));
    }

    [Theory]
    [InlineData(90, 180)]
    [InlineData(-90, -180)]
    [InlineData(0, 0)]
    public void BoundaryCoordinates_AreAccepted(
        int latitude, int longitude)
    {
        MapsValidator.ValidateCoordinate(
            new Coordinate(latitude, longitude));
    }

    [Fact]
    public void GeocodeLength_IsBounded()
    {
        MapsValidator.ValidateGeocode(
            new string('a', 200), "MX");

        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateGeocode(
                new string('a', 201), "MX"));
    }

    [Theory]
    [InlineData("cycling")]
    [InlineData("DRIVING")]
    [InlineData("")]
    public void InvalidTravelMode_IsRejected(string mode)
    {
        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateDirections(
                new DirectionsQuery(A, B, mode)));
    }

    [Fact]
    public void WaypointLimit_IsEnforced()
    {
        MapsValidator.ValidateDirections(
            new DirectionsQuery(
                A, C, "driving",
                Enumerable.Repeat(B, 8).ToArray()));

        Assert.Throws<ArgumentException>(() =>
            MapsValidator.ValidateDirections(
                new DirectionsQuery(
                    A, C, "driving",
                    Enumerable.Repeat(B, 9).ToArray())));
    }

    [Fact]
    public async Task Search_ReturnsSyntheticPlaces()
    {
        var result = await _provider.SearchAsync(
            new SearchQuery("MOCK"),
            CancellationToken.None);

        Assert.Equal(3, result.Count);

        Assert.All(result, place =>
        {
            Assert.StartsWith("MOCK - ", place.Label);
            Assert.Equal("mock", place.ResultType);
            Assert.Equal("MX", place.CountryCode);
        });
    }

    [Fact]
    public async Task Search_RespectsLimitAndProximity()
    {
        var result = await _provider.SearchAsync(
            new SearchQuery("MOCK", 1, "MX", C),
            CancellationToken.None);

        Assert.Equal(
            "mock-003",
            Assert.Single(result).ProviderId);
    }

    [Fact]
    public async Task UnknownSearch_ReturnsEmpty()
    {
        var result = await _provider.SearchAsync(
            new SearchQuery("SYNTHETIC-NOT-FOUND"),
            CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task OtherCountry_ReturnsEmpty()
    {
        var result = await _provider.SearchAsync(
            new SearchQuery("MOCK", 5, "CA"),
            CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task Geocode_ReturnsKnownFixture()
    {
        var result = await _provider.GeocodeAsync(
            "Direccion sintetica A",
            "MX",
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(A, result.Position);
    }

    [Fact]
    public async Task UnknownGeocode_ReturnsNull()
    {
        var result = await _provider.GeocodeAsync(
            "SYNTHETIC-NOT-FOUND",
            "MX",
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Reverse_ReturnsKnownFixture()
    {
        var result =
            await _provider.ReverseGeocodeAsync(
                B, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("mock-002", result.ProviderId);
    }

    [Fact]
    public async Task ReverseOutsideFixtures_ReturnsNull()
    {
        Assert.Null(
            await _provider.ReverseGeocodeAsync(
                new Coordinate(0m, 0m),
                CancellationToken.None));
    }

    [Fact]
    public async Task Directions_IsDeterministic()
    {
        var query = new DirectionsQuery(
            A, C, "driving", new[] { B });

        var first = await _provider.DirectionsAsync(
            query, CancellationToken.None);

        var second = await _provider.DirectionsAsync(
            query, CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);

        Assert.Equal("mock", first.Provider);

        Assert.Equal(
            first.DistanceMeters,
            second.DistanceMeters);

        Assert.Equal(
            first.DurationSeconds,
            second.DurationSeconds);

        Assert.True(first.DistanceMeters > 0);
        Assert.True(first.DurationSeconds > 0);

        Assert.Equal("LineString", first.Geometry.Type);

        Assert.Equal(
            3, first.Geometry.Coordinates.Length);

        Assert.Equal(
            new[] { A.Longitude, A.Latitude },
            first.Geometry.Coordinates[0]);

        Assert.Equal(
            new[] { B.Longitude, B.Latitude },
            first.Geometry.Coordinates[1]);

        Assert.Equal(
            new[] { C.Longitude, C.Latitude },
            first.Geometry.Coordinates[2]);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(
                first.Geometry.Coordinates[i],
                second.Geometry.Coordinates[i]);
        }
    }

    [Fact]
    public async Task Walking_IsSlowerThanDriving()
    {
        var walking = await _provider.DirectionsAsync(
            new DirectionsQuery(A, C, "walking"),
            CancellationToken.None);

        var driving = await _provider.DirectionsAsync(
            new DirectionsQuery(A, C, "driving"),
            CancellationToken.None);

        Assert.NotNull(walking);
        Assert.NotNull(driving);

        Assert.Equal(
            walking.DistanceMeters,
            driving.DistanceMeters);

        Assert.True(
            walking.DurationSeconds >
            driving.DurationSeconds);
    }

    [Fact]
    public async Task StationaryRoute_ReturnsNull()
    {
        Assert.Null(
            await _provider.DirectionsAsync(
                new DirectionsQuery(A, A, "driving"),
                CancellationToken.None));
    }

    [Fact]
    public async Task Provider_PropagatesCancellation()
    {
        using var source =
            new CancellationTokenSource();

        source.Cancel();

        var token = source.Token;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await _provider.SearchAsync(
                new SearchQuery("MOCK"), token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await _provider.GeocodeAsync(
                "MOCK - Punto A", "MX", token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await _provider.ReverseGeocodeAsync(
                A, token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await _provider.DirectionsAsync(
                new DirectionsQuery(A, C, "driving"),
                token));
    }
}
