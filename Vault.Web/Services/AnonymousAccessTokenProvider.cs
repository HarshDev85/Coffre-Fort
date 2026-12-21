using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace Vault.Web;

public sealed class AnonymousAccessTokenProvider : IAccessTokenProvider
{
    public ValueTask<AccessTokenResult> RequestAccessToken() => NoToken();

    public ValueTask<AccessTokenResult> RequestAccessToken(AccessTokenRequestOptions options) => NoToken();

    private static ValueTask<AccessTokenResult> NoToken() =>
        ValueTask.FromException<AccessTokenResult>(new InvalidOperationException("This local-only app does not issue access tokens."));
}