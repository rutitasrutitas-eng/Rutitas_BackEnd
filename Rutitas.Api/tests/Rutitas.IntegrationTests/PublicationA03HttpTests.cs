using System.Reflection;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Rutitas.Api.Controllers;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.IntegrationTests;

// TestServer only: no product Program, sockets, MongoDB, external identity or real data.
public sealed class PublicationA03HttpTests
{
    private const string Path = "/api/v1/published-routes";
    private const string Issuer = "rutitas-a03-lab";
    private const string Audience = "rutitas-a03-tests";
    private static readonly string[] VisibleFields = ["publishedRouteId", "catalogRouteId", "origin", "destination",
        "recurring", "days", "departureLocalTime", "timeZoneId", "defaultCapacity", "status", "version",
        "defaultPricePerSeat", "defaultOperationalDurationMinutes", "defaultWaitMinutes", "pickupPoints", "projection"];

    private sealed class Lab : IAsyncDisposable
    {
        private readonly SymmetricSecurityKey key = new(RandomNumberGenerator.GetBytes(32));
        private WebApplication app = null!;
        public readonly Store Repository = new();
        public HttpClient Client { get; private set; } = null!;
        private Lab() { }
        public static async Task<Lab> CreateAsync()
        {
            var lab = new Lab();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Testing",
                ApplicationName = typeof(PublicationA03HttpTests).Assembly.GetName().Name,
                Args = []
            });
            builder.WebHost.UseTestServer();
            var services = builder.Services;
            {
                services.AddSingleton<IPublishedRouteRepository>(lab.Repository);
                services.AddSingleton<IPublicationAuthority>(new Authority());
                services.AddSingleton<PublicationService>();
                services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true, IssuerSigningKey = lab.key,
                        ValidateIssuer = true, ValidIssuer = Issuer,
                        ValidateAudience = true, ValidAudience = Audience,
                        ValidateLifetime = true, RequireExpirationTime = true,
                        RequireSignedTokens = true, ClockSkew = TimeSpan.Zero,
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
                    };
                });
                services.AddAuthorization();
                services.AddControllers().ConfigureApplicationPartManager(parts =>
                {
                    parts.ApplicationParts.Clear();
                    parts.ApplicationParts.Add(new AssemblyPart(typeof(IsolatedPublicationsController).Assembly));
                    foreach (var provider in parts.FeatureProviders.OfType<ControllerFeatureProvider>().ToArray())
                        parts.FeatureProviders.Remove(provider);
                    parts.FeatureProviders.Add(new LabControllerFeature());
                });
            }
            lab.app = builder.Build();
            try
            {
                lab.app.UseRouting();
                lab.app.UseAuthentication();
                lab.app.UseAuthorization();
                lab.app.MapControllers();
                await lab.app.StartAsync();
                lab.Client = lab.app.GetTestClient();
                return lab;
            }
            catch
            {
                await lab.app.DisposeAsync();
                throw;
            }
        }
        public void Authenticate(string actor, string variant = "valid")
        {
            var now = DateTime.UtcNow;
            var signer = variant == "signature" ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) : key;
            var token = new JwtSecurityToken(variant == "issuer" ? "other-issuer" : Issuer,
                variant == "audience" ? "other-audience" : Audience,
                [new Claim("sub", actor)], now.AddMinutes(-5),
                variant == "expired" ? now.AddMinutes(-1) : now.AddMinutes(5),
                new SigningCredentials(signer, SecurityAlgorithms.HmacSha256));
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            try { await app.StopAsync(); }
            finally { await app.DisposeAsync(); }
        }
    }

    // Explicitly expose ONLY the existing NonController inside this test host.
    private sealed class LabControllerFeature : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) =>
            feature.Controllers.Add(typeof(IsolatedPublicationsController).GetTypeInfo());
    }
    private sealed class Authority : IPublicationAuthority
    {
        public Task<bool> IsActiveAsync(string actorId, CancellationToken ct) => Task.FromResult(actorId is "viewer" or "owner");
        public Task<bool> CanViewAsync(string actorId, PublishedRoute publication, CancellationToken ct) =>
            Task.FromResult(publication.PublishedRouteId != "hidden-route");
        public Task<bool> CanWriteAsync(string actorId, PublishedRoute proposed, CancellationToken ct) =>
            Task.FromResult(actorId == proposed.OwnerId);
    }
    private sealed class Store : IPublishedRouteRepository
    {
        private readonly PublishedRoute[] rows = [Row("a-route", "owner"), Row("b-route", "other"),
            Row("hidden-route", "other"), Row("inactive-route", "owner", "INACTIVE")];
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        private static PublishedRoute Row(string id, string owner, string status = "PUBLISHED") => new(
            id, owner, null, new("Synthetic A", 19, -99), new("Synthetic B", 20, -99), true, ["SUN"],
            "08:00", "America/Mexico_City", 4, new(1234, "MXN"), 60, 5,
            [new("pickup-a", new("Synthetic meeting", 19, -99), 0)], status, 1);
        public Task<IReadOnlyList<PublishedRoute>> SnapshotAsync(CancellationToken ct)
        { Reads++; return Task.FromResult<IReadOnlyList<PublishedRoute>>(rows); }
        public Task<PublishedRoute?> FindAsync(string id, CancellationToken ct)
        { Reads++; return Task.FromResult(rows.SingleOrDefault(x => x.PublishedRouteId == id)); }
        public Task<bool> TryInsertAsync(PublishedRoute item, CancellationToken ct)
        { Writes++; throw new InvalidOperationException("Writes forbidden in A03"); }
        public Task<bool> TryReplaceAsync(PublishedRoute item, string owner, long version, CancellationToken ct)
        { Writes++; throw new InvalidOperationException("Writes forbidden in A03"); }
    }

    private static void NoStore(HttpResponseMessage response) => Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    private static async Task<JsonDocument> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    private static void Projection(JsonElement item, bool owner)
    {
        var expected = owner ? VisibleFields.Append("editableFields") : VisibleFields.AsEnumerable();
        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            item.EnumerateObject().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(owner ? "OWNER" : "VISIBLE", item.GetProperty("projection").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("catalogRouteId").ValueKind);
        Assert.Equal(1234, item.GetProperty("defaultPricePerSeat").GetProperty("amountMinor").GetInt32());
    }
    private static async Task Problem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        NoStore(response);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = await Json(response);
        Assert.Equal((int)status, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(code, doc.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("traceId").GetString()));
    }
    [Fact] public async Task VisiblePageUsesContractShapeAndPagination()
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("viewer");
        using var response = await lab.Client.GetAsync(Path + "?page=2&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
        using var doc = await Json(response); var page = doc.RootElement;
        Assert.Equal(new[] { "items", "page", "pageSize", "total", "totalPages" },
            page.EnumerateObject().Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(2, page.GetProperty("total").GetInt32()); Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
        Assert.Equal(2, page.GetProperty("page").GetInt32());
        Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
        var item = Assert.Single(page.GetProperty("items").EnumerateArray()); Projection(item, false);
        Assert.Equal("b-route", item.GetProperty("publishedRouteId").GetString());
    }
    [Fact] public async Task MineIncludesInactiveAndIgnoresForgedActor()
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("owner");
        using var response = await lab.Client.GetAsync(Path + "?scope=mine&actorId=other");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
        using var doc = await Json(response);
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(new[] { "a-route", "inactive-route" }, items.Select(x => x.GetProperty("publishedRouteId").GetString()).ToArray());
        foreach (var item in items) Projection(item, true);
        Assert.Empty(items[1].GetProperty("editableFields").EnumerateArray());
    }
    [Theory]
    [InlineData("viewer", false)] [InlineData("owner", true)]
    public async Task DetailUsesCurrentActorProjection(string actor, bool owner)
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate(actor);
        using var response = await lab.Client.GetAsync(Path + "/a-route");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); NoStore(response);
        using var doc = await Json(response); Projection(doc.RootElement, owner);
    }
    [Theory]
    [InlineData("hidden-route")] [InlineData("inactive-route")] [InlineData("missing-route")]
    public async Task HiddenAndMissingHaveSameError(string id)
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("viewer");
        using var response = await lab.Client.GetAsync(Path + "/" + id);
        await Problem(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }
    [Theory]
    [InlineData("page=abc")] [InlineData("pageSize=101")] [InlineData("page=0")]
    [InlineData("scope=other")] [InlineData("page=1&page=2")]
    public async Task InvalidQueryRejectedBeforeRepository(string query)
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("viewer");
        using var response = await lab.Client.GetAsync(Path + "?" + query);
        await Problem(response, HttpStatusCode.BadRequest, "INVALID_REQUEST"); Assert.Equal(0, lab.Repository.Reads);
    }
    [Theory]
    [InlineData("none")] [InlineData("issuer")] [InlineData("audience")] [InlineData("signature")] [InlineData("expired")]
    public async Task InvalidJwtCannotAccessRepository(string variant)
    {
        await using var lab = await Lab.CreateAsync(); if (variant != "none") lab.Authenticate("viewer", variant);
        using var response = await lab.Client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode); Assert.Equal(0, lab.Repository.Reads);
    }
    [Fact] public async Task InactiveActorRejectedEvenWithValidJwt()
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("inactive");
        using var response = await lab.Client.GetAsync(Path);
        await Problem(response, HttpStatusCode.Unauthorized, "UNAUTHENTICATED"); Assert.Equal(0, lab.Repository.Reads);
    }
    [Theory] [InlineData("POST")] [InlineData("PATCH")]
    public async Task ConnectedWritesRemainBlocked(string method)
    {
        await using var lab = await Lab.CreateAsync(); lab.Authenticate("owner");
        using var request = new HttpRequestMessage(new HttpMethod(method), Path + (method == "PATCH" ? "/a-route" : ""));
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await lab.Client.SendAsync(request);
        await Problem(response, HttpStatusCode.ServiceUnavailable, "TEMPORARILY_UNAVAILABLE");
        Assert.Equal(0, lab.Repository.Writes); Assert.Equal(0, lab.Repository.Reads);
    }
}
