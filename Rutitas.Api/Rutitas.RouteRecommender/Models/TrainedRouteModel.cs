using System.Reflection;
using System.Text.Json;

namespace Rutitas.RouteRecommender.Models;

/// <summary>Logistic regression fitted offline on synthetic labeled examples.</summary>
public sealed class TrainedRouteModel
{
    public const string Version = "synthetic-logreg-v1";
    private static readonly string[] ExpectedFeatures =
        ["originCloseness", "destinationCloseness", "timeCloseness", "directionSimilarity", "seatCushion"];
    private readonly double[] _weights;

    private TrainedRouteModel(double intercept, double[] weights)
    {
        Intercept = intercept;
        _weights = weights;
    }

    public double Intercept { get; }
    public IReadOnlyList<double> Weights => Array.AsReadOnly(_weights);

    public static TrainedRouteModel LoadBundled()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            "Rutitas.RouteRecommender.trained-model.json")
            ?? throw new InvalidOperationException("Bundled trained model was not found.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    public static TrainedRouteModel FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("algorithmVersion").GetString() != Version)
            throw new ArgumentException("Unsupported model version.", nameof(json));
        var names = root.GetProperty("features").EnumerateArray().Select(x => x.GetString()).ToArray();
        if (!names.SequenceEqual(ExpectedFeatures))
            throw new ArgumentException("Model feature schema does not match.", nameof(json));
        double intercept = root.GetProperty("intercept").GetDouble();
        double[] weights = root.GetProperty("weights").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        if (!double.IsFinite(intercept) || weights.Length != ExpectedFeatures.Length || weights.Any(x => !double.IsFinite(x)))
            throw new ArgumentException("Model coefficients must be finite.", nameof(json));
        return new TrainedRouteModel(intercept, weights);
    }

    /// <summary>Probability-like synthetic acceptance score. Not calibrated on real users.</summary>
    public double Predict(double originCloseness, double destinationCloseness,
        double timeCloseness, double directionSimilarity, double seatCushion)
    {
        double[] features = [originCloseness, destinationCloseness, timeCloseness, directionSimilarity, seatCushion];
        if (features.Any(x => !double.IsFinite(x) || x is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(originCloseness), "Model features must be within [0, 1].");
        double linear = Intercept;
        for (int i = 0; i < features.Length; i++) linear += _weights[i] * features[i];
        return linear >= 0 ? 1 / (1 + Math.Exp(-linear)) : Math.Exp(linear) / (1 + Math.Exp(linear));
    }
}
