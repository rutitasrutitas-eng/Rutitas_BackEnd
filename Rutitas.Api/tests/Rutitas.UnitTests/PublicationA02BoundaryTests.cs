using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Moq;
using Rutitas.Api.Controllers;
using Rutitas.Application.Interfaces;
using Rutitas.Application.RecurringPublications;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class PublicationA02BoundaryTests
{
    private const string CreateJson = """
    {"catalogRouteId":null,"origin":{"name":"Synthetic A","lat":19,"lng":-99},
    "destination":{"name":"Synthetic B","lat":20,"lng":-99},"recurring":true,"days":["SUN"],
    "departureLocalTime":"08:30","timeZoneId":"America/Mexico_City","defaultCapacity":4,
    "defaultPricePerSeat":{"amountMinor":0,"currency":"MXN"},"defaultOperationalDurationMinutes":5,
    "defaultWaitMinutes":0,"pickupPoints":[{"location":{"name":"Synthetic pickup","lat":19,"lng":-99},"order":0}]}
    """;

    [Fact] public void StrictCreateAndPatchAcceptExpectedShape()
    {
        Assert.Null(PublicationJsonInput.ParseCreate(CreateJson).CatalogRouteId);
        Assert.Equal(2, PublicationJsonInput.ParseUpdate("{\"expectedVersion\":1,\"defaultCapacity\":2}").DefaultCapacity);
    }

    [Theory]
    [InlineData("{\"expectedVersion\":1}")]
    [InlineData("{\"expectedVersion\":1,\"defaultCapacity\":null}")]
    [InlineData("{\"expectedVersion\":1,\"defaultCapacity\":2,\"defaultCapacity\":3}")]
    [InlineData("{\"expectedVersion\":1,\"ownerId\":\"other\"}")]
    [InlineData("{\"expectedVersion\":1,\"defaultCapacity\":\"2\"}")]
    [InlineData("{\"defaultCapacity\":2}")]
    [InlineData("{\"expectedVersion\":1,\"days\":[null]}")]
    [InlineData("{\"ExpectedVersion\":1,\"defaultCapacity\":2}")]
    public void RejectsInvalidPatchShape(string json) =>
        Assert.Equal(400, Assert.Throws<PublicationRuleException>(() => PublicationJsonInput.ParseUpdate(json)).Status);

    [Fact] public void RejectsMissingCreateAndDuplicateNestedFields()
    {
        Assert.Throws<PublicationRuleException>(() => PublicationJsonInput.ParseCreate(CreateJson.Replace("\"catalogRouteId\":null,", "")));
        Assert.Throws<PublicationRuleException>(() => PublicationJsonInput.ParseCreate(CreateJson.Replace("\"lat\":19", "\"lat\":19,\"lat\":20")));
        Assert.Throws<PublicationRuleException>(() => PublicationJsonInput.ParseCreate(CreateJson.Replace("\"amountMinor\":0,", "")));
    }

    [Fact] public async Task NotDiscoveredAndWritesCannotCallRepository()
    {
        var feature = new ControllerFeature();
        var manager = new ApplicationPartManager();
        manager.ApplicationParts.Add(new AssemblyPart(typeof(IsolatedPublicationsController).Assembly));
        manager.FeatureProviders.Add(new ControllerFeatureProvider());
        manager.PopulateFeature(feature);
        Assert.DoesNotContain(feature.Controllers, x => x.AsType() == typeof(IsolatedPublicationsController));
        var repo = new Mock<IPublishedRouteRepository>(MockBehavior.Strict);
        var authority = new Mock<IPublicationAuthority>(MockBehavior.Strict);
        var c = new IsolatedPublicationsController(new PublicationService(repo.Object, authority.Object))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        Assert.Equal(503, Assert.IsType<ObjectResult>(c.CreateDisabled()).StatusCode);
        Assert.Equal(503, Assert.IsType<ObjectResult>(c.UpdateDisabled("id")).StatusCode);
        Assert.Equal(401, Assert.IsType<ObjectResult>(await c.List()).StatusCode);
        c.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "one"), new Claim("sub", "two") }, "test"));
        Assert.Equal(401, Assert.IsType<ObjectResult>(await c.Detail("id")).StatusCode);
        Assert.Equal("no-store", c.Response.Headers["Cache-Control"].ToString());
        repo.VerifyNoOtherCalls(); authority.VerifyNoOtherCalls();
    }

    [Fact] public async Task ReadUsesAuthenticatedSubjectAndNoStore()
    {
        var repo = new Mock<IPublishedRouteRepository>(MockBehavior.Strict);
        var authority = new Mock<IPublicationAuthority>(MockBehavior.Strict);
        authority.Setup(x => x.IsActiveAsync("actor", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        repo.Setup(x => x.SnapshotAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Rutitas.Domain.Entities.PublishedRoute>());
        var c = new IsolatedPublicationsController(new PublicationService(repo.Object, authority.Object))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        c.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "actor") }, "test"));
        var page = Assert.IsType<PublicationPage>(Assert.IsType<OkObjectResult>(await c.List()).Value);
        Assert.Empty(page.Items); Assert.Equal("no-store", c.Response.Headers["Cache-Control"].ToString());
    }
}
