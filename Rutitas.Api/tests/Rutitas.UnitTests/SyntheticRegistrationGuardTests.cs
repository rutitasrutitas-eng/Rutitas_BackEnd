using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Rutitas.Api.Controllers;
using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;
using Xunit;

namespace Rutitas.UnitTests;

public class SyntheticRegistrationGuardTests
{
    [Theory]
    [InlineData("Production", "lab@example.test")]
    [InlineData("Development", "LAB@EXAMPLE.TEST")]
    [InlineData("Staging", "lab@example.test")]
    [InlineData(null, "lab@example.test")]
    [InlineData("Testing", "lab@sub.example.test")]
    [InlineData("Production", "lab@sub.example.test")]
    [InlineData("Testing", "lab@example.test.")]
    public async Task DeniesReservedDomainBeforeRepository(string? environmentName, string email)
    {
        var repo = new Mock<IUserRepository>(MockBehavior.Strict);
        IHostEnvironment? environment = null;
        if (environmentName is not null)
        {
            var env = new Mock<IHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(environmentName);
            environment = env.Object;
        }
        var controller = new AuthController(repo.Object,
            new Mock<ITokenRevocationRepository>(MockBehavior.Strict).Object,
            new PasswordHasher<User>(), new ConfigurationBuilder().Build(),
            NullLogger<AuthController>.Instance, environment);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        var response = await controller.Register(new RegisterRequest(email,
            "SyntheticPassword123!", "Synthetic", null), CancellationToken.None);
        Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(response).StatusCode);
        repo.VerifyNoOtherCalls();
    }
}