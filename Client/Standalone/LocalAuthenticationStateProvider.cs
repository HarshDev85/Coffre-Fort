using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace Vault.Client.Standalone;

/// <summary>
/// Authentication state of a standalone application: a fixed local user, always signed in.
/// </summary>
/// <remarks>
/// <see cref="Lagoon.UI.Components.LgPage"/> requires an authenticated user and the Lagoon client
/// gets its user from the OIDC provider of the Lagoon server. Without server, this provider replaces it.
/// It also implements <see cref="IAccessTokenProvider"/> because the Lagoon authenticated
/// <see cref="HttpClient"/> asks for an access token on each request.
/// </remarks>
public class LocalAuthenticationStateProvider : AuthenticationStateProvider, IAccessTokenProvider
{

    #region constants

    /// <summary>
    /// The authentication type of the local user.
    /// </summary>
    private const string AUTHENTICATION_TYPE = "Local";

    /// <summary>
    /// The identifier of the local user.
    /// </summary>
    private const string USER_ID = "6f1d2c4e-1b7a-4e0b-9f3a-2d5c8e7a9b10";

    #endregion

    #region fields

    private readonly AuthenticationState _state = new(
        new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("sub", USER_ID),
                    new Claim("name", "local.user"),
                    new Claim("given_name", "Local user")
                ],
                AUTHENTICATION_TYPE,
                "name",
                "role")));

    #endregion

    #region methods

    /// <inheritdoc/>
    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        return Task.FromResult(_state);
    }

    /// <inheritdoc/>
    public ValueTask<AccessTokenResult> RequestAccessToken()
    {
        return ValueTask.FromResult(CreateTokenResult());
    }

    /// <inheritdoc/>
    public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options)
    {
        return ValueTask.FromResult(CreateTokenResult());
    }

    /// <summary>
    /// Build a token result: there is no API to call, the token is never checked.
    /// </summary>
    /// <returns>A successful token result.</returns>
    private static AccessTokenResult CreateTokenResult()
    {
        AccessToken token = new()
        {
            Value = "local",
            Expires = DateTimeOffset.MaxValue,
            GrantedScopes = []
        };
        return new AccessTokenResult(AccessTokenResultStatus.Success, token, null, null);
    }

    #endregion

}
