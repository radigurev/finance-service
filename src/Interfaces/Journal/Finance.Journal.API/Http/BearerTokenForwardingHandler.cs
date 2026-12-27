using System.Net.Http.Headers;
using Microsoft.Net.Http.Headers;

namespace Finance.Journal.API.Http;

/// <summary>
/// Adds the user's bearer token to outgoing gateway reads, or the service user's token when no user request is running.
/// </summary>
public sealed class BearerTokenForwardingHandler : DelegatingHandler
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ServiceUserTokenCache _serviceUserToken;

    /// <summary>Creates a new <see cref="BearerTokenForwardingHandler"/>.</summary>
    /// <param name="httpContextAccessor">The accessor for the ambient HTTP context carrying the inbound token.</param>
    /// <param name="serviceUserToken">The token of the service user, used outside a user request.</param>
    public BearerTokenForwardingHandler(
        IHttpContextAccessor httpContextAccessor,
        ServiceUserTokenCache serviceUserToken)
    {
        _httpContextAccessor = httpContextAccessor;
        _serviceUserToken = serviceUserToken;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_httpContextAccessor.HttpContext is null)
        {
            string token = await _serviceUserToken.GetTokenAsync(cancellationToken).ConfigureAwait(false);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else
        {
            ForwardInboundAuthorization(request);
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private void ForwardInboundAuthorization(HttpRequestMessage request)
    {
        if (request.Headers.Authorization is not null)
        {
            return;
        }

        string? inboundAuthorization = _httpContextAccessor.HttpContext?.Request
            .Headers[HeaderNames.Authorization];

        if (!string.IsNullOrWhiteSpace(inboundAuthorization)
            && AuthenticationHeaderValue.TryParse(inboundAuthorization, out AuthenticationHeaderValue? parsed))
        {
            request.Headers.Authorization = parsed;
        }
    }
}
