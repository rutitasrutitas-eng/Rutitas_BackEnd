namespace Rutitas.Application.Push;

public sealed record FcmTestingSettings(
    string TenantId, string Issuer, string Audience, string ManagedIdentityClientId,
    string ManagedIdentityPrincipalId, bool Enabled = false);

public sealed record SimulatedWifClaims(
    string TenantId, string Issuer, string Audience, string ClientId, string PrincipalId);

public interface ISimulatedFcmIdentityProvider
{
    Task<SimulatedWifClaims?> ResolveAsync(string managedIdentityClientId, CancellationToken cancellationToken);
}

public interface ISimulatedFcmTransport
{
    Task RecordAsync(Uri endpoint, string syntheticRecipientId, CancellationToken cancellationToken);
}

public sealed class SimulatedFcmTestingSender(
    FcmTestingSettings settings, ISimulatedFcmIdentityProvider identity, ISimulatedFcmTransport transport)
{
    public const string ProjectId = "rutitas-testing";
    public const string ClientId = "f4ebe1f4-b5e3-468b-998d-7da5750d608f";
    public const string PrincipalId = "eacc80e3-4906-4d18-9cf1-92a2e5acf9cd";
    private static readonly Uri Endpoint = new("https://fcm.googleapis.com/v1/projects/rutitas-testing/messages:send");

    public async Task<bool> TryRecordAsync(string environment, string projectId, Guid syntheticRecipient,
        CancellationToken cancellationToken = default)
    {
        if (!settings.Enabled || environment != "Testing" || projectId != ProjectId ||
            syntheticRecipient == Guid.Empty || !Guid.TryParseExact(settings.TenantId, "D", out var tenant) ||
            tenant == Guid.Empty || !Uri.TryCreate(settings.Issuer, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(settings.Audience) ||
            settings.ManagedIdentityClientId != ClientId || settings.ManagedIdentityPrincipalId != PrincipalId)
            return false;

        var claims = await identity.ResolveAsync(ClientId, cancellationToken);
        if (claims is null || claims.TenantId != settings.TenantId || claims.Issuer != settings.Issuer ||
            claims.Audience != settings.Audience || claims.ClientId != ClientId || claims.PrincipalId != PrincipalId)
            return false;

        await transport.RecordAsync(Endpoint, syntheticRecipient.ToString("D"), cancellationToken);
        return true;
    }
}
