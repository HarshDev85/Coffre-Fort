using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace Vault.Web;

public sealed class AnonymousAuthenticationStateProvider : AuthenticationStateProvider
{
    private static readonly Task<AuthenticationState> AnonymousState = Task.FromResult(
        new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => AnonymousState;
}