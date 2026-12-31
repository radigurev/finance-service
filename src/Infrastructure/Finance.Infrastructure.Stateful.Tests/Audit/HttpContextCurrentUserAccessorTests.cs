using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Moq;
using NUnit.Framework;

namespace Finance.Infrastructure.Stateful.Tests.Audit;

/// <summary>Checks the user name that every service writes into its audit entries (SDD-AUDIT-001 §2.3, SDD-INT-AUTH-001 §2.7).</summary>
[TestFixture]
[Category("SDD-AUDIT-001")]
[Category("SDD-INT-AUTH-001")]
public sealed class HttpContextCurrentUserAccessorTests
{
    [TestCase(typeof(Finance.Accounts.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Invoices.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Journal.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Nomenclature.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Payments.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Periods.API.Services.HttpContextCurrentUserAccessor))]
    public void GetUsername_LoginToken_ReturnsTheUserName(Type accessorType)
    {
        // Arrange
        Claim[] claims = [new Claim(ClaimTypes.NameIdentifier, "1"), new Claim("username", "admin")];
        DefaultHttpContext request = new() { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")) };

        // Act
        string? username = GetUsername(accessorType, request);

        // Assert
        Assert.That(username, Is.EqualTo("admin"));
    }

    [TestCase(typeof(Finance.Invoices.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Journal.API.Services.HttpContextCurrentUserAccessor))]
    [TestCase(typeof(Finance.Payments.API.Services.HttpContextCurrentUserAccessor))]
    public void GetUsername_WithoutRequest_ReturnsSystem(Type accessorType)
    {
        // Act
        string? username = GetUsername(accessorType, request: null);

        // Assert
        Assert.That(username, Is.EqualTo("system"));
    }

    /// <summary>Calls <c>GetUsername</c> on the accessor of one service; the six classes share no interface.</summary>
    private static string? GetUsername(Type accessorType, HttpContext? request)
    {
        Mock<IHttpContextAccessor> httpContextAccessor = new();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(request);
        object accessor = Activator.CreateInstance(accessorType, httpContextAccessor.Object)!;

        return (string?)accessorType.GetMethod("GetUsername")!.Invoke(accessor, null);
    }
}
