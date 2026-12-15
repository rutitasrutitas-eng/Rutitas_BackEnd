using Rutitas.Application.Push;
using Xunit;

namespace Rutitas.UnitTests.Push;

public sealed class SimulatedFcmTestingSenderTests
{
    private static readonly Guid Recipient = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
    private static readonly FcmTestingSettings Settings = new(
        "abcdef01-2345-6789-abcd-ef0123456789", "https://issuer.example.test/", "api://testing-audience",
        SimulatedFcmTestingSender.ClientId, SimulatedFcmTestingSender.PrincipalId);
    private static readonly SimulatedWifClaims Claims = new(
        Settings.TenantId, Settings.Issuer, Settings.Audience,
        Settings.ManagedIdentityClientId, Settings.ManagedIdentityPrincipalId);

    [Theory]
    [InlineData("disabled")]
    [InlineData("release-environment")]
    [InlineData("release-project")]
    [InlineData("missing-configuration")]
    [InlineData("unexpected-configured-identity")]
    [InlineData("empty-recipient")]
    public async Task RejectsBeforeResolvingIdentity(string scenario)
    {
        var provider = new FakeProvider(Claims);
        var transport = new RecordingTransport();
        var settings = Settings with { Enabled = scenario != "disabled" };
        if (scenario == "missing-configuration") settings = settings with { Audience = "" };
        if (scenario == "unexpected-configured-identity") settings = settings with { ManagedIdentityClientId = "other" };
        var sender = new SimulatedFcmTestingSender(settings, provider, transport);

        Assert.False(await sender.TryRecordAsync(
            scenario == "release-environment" ? "Production" : "Testing",
            scenario == "release-project" ? "rutitas-f0e06" : SimulatedFcmTestingSender.ProjectId,
            scenario == "empty-recipient" ? Guid.Empty : Recipient));
        Assert.Equal(0, provider.Calls);
        Assert.Empty(transport.Requests);
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("client")]
    [InlineData("principal")]
    [InlineData("missing")]
    public async Task RejectsUnexpectedIdentityClaims(string field)
    {
        var claims = field switch
        {
            "tenant" => Claims with { TenantId = "other" },
            "issuer" => Claims with { Issuer = "https://other.example.test/" },
            "audience" => Claims with { Audience = "api://different" },
            "client" => Claims with { ClientId = "other" },
            "principal" => Claims with { PrincipalId = "other" },
            _ => null
        };
        var transport = new RecordingTransport();
        var sender = new SimulatedFcmTestingSender(Settings with { Enabled = true }, new FakeProvider(claims), transport);

        Assert.False(await sender.TryRecordAsync("Testing", SimulatedFcmTestingSender.ProjectId, Recipient));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task RecordsOnlyTheSyntheticTestingRequest()
    {
        var provider = new FakeProvider(Claims);
        var transport = new RecordingTransport();
        var sender = new SimulatedFcmTestingSender(Settings with { Enabled = true }, provider, transport);

        Assert.True(await sender.TryRecordAsync("Testing", SimulatedFcmTestingSender.ProjectId, Recipient));
        Assert.Equal(SimulatedFcmTestingSender.ClientId, provider.ClientId);
        var request = Assert.Single(transport.Requests);
        Assert.Equal("https://fcm.googleapis.com/v1/projects/rutitas-testing/messages:send", request.Endpoint.AbsoluteUri);
        Assert.Equal(Recipient.ToString("D"), request.Recipient);
    }

    private sealed class FakeProvider(SimulatedWifClaims? claims) : ISimulatedFcmIdentityProvider
    {
        public int Calls { get; private set; }
        public string? ClientId { get; private set; }

        public Task<SimulatedWifClaims?> ResolveAsync(string managedIdentityClientId, CancellationToken cancellationToken)
        {
            Calls++;
            ClientId = managedIdentityClientId;
            return Task.FromResult(claims);
        }
    }

    private sealed class RecordingTransport : ISimulatedFcmTransport
    {
        public List<(Uri Endpoint, string Recipient)> Requests { get; } = [];

        public Task RecordAsync(Uri endpoint, string syntheticRecipientId, CancellationToken cancellationToken)
        {
            Requests.Add((endpoint, syntheticRecipientId));
            return Task.CompletedTask;
        }
    }
}
