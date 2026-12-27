using Finance.Journal.API.Interfaces;
using Refit;
using Warehouse.Auth.Contracts;

namespace Finance.Journal.API.Http;

/// <summary>Logs in as the Journal service user and shares its access token between the gateway clients (SDD-INT-AUTH-001 §2.6).</summary>
public sealed class ServiceUserTokenCache
{
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(1);

    private readonly IAuthLoginClient _loginClient;
    private readonly LoginRequest _credentials;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private LoginResponse? _login;

    /// <summary>Creates a new <see cref="ServiceUserTokenCache"/> for the configured service user.</summary>
    public ServiceUserTokenCache(IAuthLoginClient loginClient, IConfiguration configuration)
    {
        _loginClient = loginClient;
        _credentials = new LoginRequest
        {
            Username = configuration["ServiceUser:Username"]!,
            Password = configuration["ServiceUser:Password"]!
        };
    }

    /// <summary>Returns the access token, logging in first when there is none or it is about to expire.</summary>
    /// <exception cref="InvalidOperationException">The auth-service refused the login.</exception>
    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_login is null || DateTime.UtcNow >= _login.ExpiresAt - RenewBefore)
            {
                _login = await _loginClient.LoginAsync(_credentials, cancellationToken).ConfigureAwait(false);
            }

            return _login.AccessToken;
        }
        catch (ApiException ex)
        {
            throw new InvalidOperationException(
                $"The login of the Journal service user failed with HTTP status {(int)ex.StatusCode}.",
                ex);
        }
        finally
        {
            _gate.Release();
        }
    }
}
