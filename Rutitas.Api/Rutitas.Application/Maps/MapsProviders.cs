namespace Rutitas.Application.Maps;

public static class MapsProviders
{
    public const string Mock = "mock";

    public const string AzureMaps = "azure-maps";

    public static string Resolve(
        string? configured) =>
        configured?.Trim().ToLowerInvariant() switch
        {
            null or "" or "mock" => Mock,
            "azuremaps" or "azure-maps" or "azure maps" => AzureMaps,
            _ => throw new InvalidOperationException(
                "Unknown Maps provider.")
        };
}
