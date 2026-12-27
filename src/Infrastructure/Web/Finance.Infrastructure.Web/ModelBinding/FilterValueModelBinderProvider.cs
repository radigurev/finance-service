using Finance.GenericFiltering.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Web.ModelBinding;

/// <summary>Binds the value of a list filter from the query string as plain text.</summary>
internal sealed class FilterValueModelBinderProvider : IModelBinderProvider
{
    /// <inheritdoc />
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool isFilterValue = context.Metadata.ContainerType == typeof(FilterCriterion)
            && context.Metadata.PropertyName == nameof(FilterCriterion.Value);

        return isFilterValue
            ? new SimpleTypeModelBinder(typeof(string), context.Services.GetRequiredService<ILoggerFactory>())
            : null;
    }
}
