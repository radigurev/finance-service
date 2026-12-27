using Refit;
using Warehouse.Auth.Contracts;

namespace Finance.Journal.API.Interfaces;

/// <summary>Refit contract for the auth-service login consumed through the Finance Gateway (SDD-INT-AUTH-001 §2.6).</summary>
public interface IAuthLoginClient
{
    /// <summary>Exchanges a user name and password for an access token.</summary>
    [Post("/api/v1/auth/login")]
    Task<LoginResponse> LoginAsync([Body] LoginRequest request, CancellationToken cancellationToken);
}
