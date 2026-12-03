using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Security;

// Experimental candidate. Only the integration-test host registers this service.
// The existing API and recurrent writers are not switched to this path.
// Optional observation seam; only the dedicated test host supplies it.
public interface IIsolatedLogoutProbe
{
    void OnAttempt();
    Task BeforeCasAsync(CancellationToken ct);
}

public sealed class IsolatedTransactionalLogout
{
    private readonly IMongoDatabase database;
    private readonly IsolatedAuthorizationRevisionStore guard;
    private readonly IMongoCollection<RevokedToken> revoked;
    private readonly IOptionsMonitor<JwtBearerOptions> jwtOptions;
    private readonly IIsolatedLogoutProbe? probe;

    public IsolatedTransactionalLogout(IMongoDatabase database,
        IOptionsMonitor<JwtBearerOptions> jwtOptions, IWebHostEnvironment environment,
        IIsolatedLogoutProbe? probe = null)
    {
        if (!environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Testing host required.");
        this.database = database;
        this.jwtOptions = jwtOptions;
        this.probe = probe;
        guard = new IsolatedAuthorizationRevisionStore(database); // dedicated database/replica set/port checks
        revoked = database.GetCollection<RevokedToken>("revoked_tokens")
            .WithReadPreference(ReadPreference.Primary)
            .WithReadConcern(ReadConcern.Majority).WithWriteConcern(WriteConcern.WMajority);
    }

    internal sealed record Authority(string Subject, string Jti, long SessionVersion, DateTime ExpiresAtUtc);

    internal static Authority? ValidateAuthority(string rawToken, IOptionsMonitor<JwtBearerOptions> jwtOptions)
    {
        var parameters = jwtOptions.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters.Clone();
        if (!parameters.ValidateIssuer || !parameters.ValidateAudience || !parameters.ValidateLifetime ||
            !parameters.ValidateIssuerSigningKey || !parameters.RequireSignedTokens || !parameters.RequireExpirationTime ||
            parameters.ClockSkew != IsolatedAuthControls.ClockSkew)
            throw new InvalidOperationException("Unexpected JWT validation policy.");
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        try
        {
            var principal = handler.ValidateToken(rawToken, parameters, out var validated);
            if (validated is not JwtSecurityToken jwt || jwt.Header.Alg != SecurityAlgorithms.HmacSha256)
                return null;
            string? One(string name)
            {
                var claims = principal.FindAll(name).ToArray();
                return claims.Length == 1 ? claims[0].Value : null;
            }
            var subject = One(JwtRegisteredClaimNames.Sub);
            var jti = One(JwtRegisteredClaimNames.Jti);
            var sv = One("sessionVersion");
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(jti) ||
                !long.TryParse(sv, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
                return null;
            return new Authority(subject, jti, version, jwt.ValidTo);
        }
        catch (SecurityTokenException) { return null; }
        catch (ArgumentException) { return null; }
    }

    public async Task<bool> RevokeAsync(string rawToken, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var session = await database.Client.StartSessionAsync(cancellationToken: deadline.Token);
        // The driver retries the body for a transient transaction error and retries
        // the same commit for UnknownTransactionCommitResult. Do not catch or
        // transform MongoDB errors inside this callback. Never report success
        // until WithTransactionAsync returns after a confirmed commit.
        return await session.WithTransactionAsync(async (s, token) =>
        {
            probe?.OnAttempt();
            var authority = ValidateAuthority(rawToken, jwtOptions); // cryptographic/lifetime validation on EVERY body attempt
            if (authority is null) return false;
            var current = await guard.ReadAsync(s, authority.Subject, token);
            if (current.Status != "active" || current.SessionVersion != authority.SessionVersion)
                return false;
            if (await revoked.Find(s, x => x.Jti == authority.Jti).AnyAsync(token))
                return false; // already revoked; never extend/shorten or repeat CAS here

            // The CAS writes the same user row even for two different JTIs.
            // A concurrent authorization mutation must use this same guard.
            if (probe is not null) await probe.BeforeCasAsync(token);
            await guard.AcquireAsync(s, current, token);
            await revoked.InsertOneAsync(s, new RevokedToken
            {
                Jti = authority.Jti,
                ExpiresAt = IsolatedAuthControls.RetainThroughUtc(authority.ExpiresAtUtc),
                RevokedAt = DateTime.UtcNow
            }, cancellationToken: token);
            return true;
        }, new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority), deadline.Token);
    }
}