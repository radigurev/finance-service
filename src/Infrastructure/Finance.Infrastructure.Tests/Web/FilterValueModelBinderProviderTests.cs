using System.Globalization;
using Finance.GenericFiltering.Models;
using Finance.Infrastructure.Web.ErrorMapping;
using Finance.Infrastructure.Web.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Finance.Infrastructure.Tests.Web;

/// <summary>
/// Unit test for FilterValueModelBinderProvider: a filter value in the query string reaches the request
/// (SDD-INFRA-005 §2.1).
/// </summary>
[TestFixture]
[Category("SDD-INFRA-005")]
public sealed class FilterValueModelBinderProviderTests
{
    /// <summary>MVC's own query-string binding keeps the filter value as the text that was sent.</summary>
    [TestCase("Code", "503")]
    [TestCase("fiscalYear", "2026")]
    public async Task BindQueryString_FilterWithValue_KeepsTheValue(string field, string value)
    {
        // Arrange
        ServiceCollection services = new();
        services.AddLogging();
        services.AddFinanceServiceDefaults(new ConfigurationBuilder().Build(), "finance-test-api");
        services.AddControllers();
        await using ServiceProvider provider = services.BuildServiceProvider();

        DefaultHttpContext httpContext = new() { RequestServices = provider };
        httpContext.Request.QueryString = new QueryString(
            $"?Filters[0].Field={field}&Filters[0].Operator=eq&Filters[0].Value={value}");
        TestableApiController controller = new(new DefaultErrorCodeToStatusMap())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
        QueryStringValueProvider queryString = new(
            BindingSource.Query, httpContext.Request.Query, CultureInfo.InvariantCulture);
        FilterRequest request = new();

        // Act
        bool isValid = await controller.TryUpdateModelAsync(request, string.Empty, queryString);

        // Assert
        Assert.That(isValid, Is.True);
        Assert.That(request.Filters, Has.Count.EqualTo(1));
        Assert.That(request.Filters[0].Value, Is.EqualTo(value));
    }
}
