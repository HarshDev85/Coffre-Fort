using System.Net;
using System.Text;
using System.Web;

namespace Vault.Client.Standalone;

/// <summary>
/// Answers in the browser the requests that the Lagoon client sends to its server for its own needs.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>api/-/configuration</c>: downloaded at startup; the client stops when it can't load it.
/// The server returns the <c>App</c> section of its settings plus a calculated <c>Lagoon</c> section,
/// whose <c>RemotePublicUrl</c> must equal the base address of the page. Here, the <c>App</c> section comes
/// from <c>wwwroot/appsettings.json</c> (loaded by Blazor itself), so only the <c>Lagoon</c> section is returned.</item>
/// <item><c>ping/204</c>: checks the session when the user comes back to the application (without
/// Service Worker) or after a failed request; any answer but "204 No Content" means that the session is lost.</item>
/// </list>
/// </remarks>
public class LocalServerRoutesHandler : DelegatingHandler
{

    #region constants

    /// <summary>
    /// The configuration route of the Lagoon server.
    /// </summary>
    private const string CONFIGURATION_ROUTE = "api/-/configuration";

    /// <summary>
    /// The route used by the Lagoon client to check the connection to the server.
    /// </summary>
    private const string PING_ROUTE = "ping/204";

    #endregion

    #region methods

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri?.GetLeftPart(UriPartial.Path) ?? string.Empty;
        if (path.EndsWith(CONFIGURATION_ROUTE, StringComparison.OrdinalIgnoreCase))
        {
            // The public URL is the page base address: the request URL without the route
            string publicUrl = path[..^CONFIGURATION_ROUTE.Length];
            string json = $"{{\"Lagoon\":{{\"RemotePublicUrl\":{HttpUtility.JavaScriptStringEncode(publicUrl, true)}}}}}";
            return Task.FromResult(CreateResponse(request, HttpStatusCode.OK, new StringContent(json, Encoding.UTF8, "application/json")));
        }
        if (path.EndsWith(PING_ROUTE, StringComparison.OrdinalIgnoreCase))
        {
            // The local user is always signed in
            return Task.FromResult(CreateResponse(request, HttpStatusCode.NoContent, null));
        }
        return base.SendAsync(request, cancellationToken);
    }

    /// <summary>
    /// Create a response answered locally.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="statusCode">The status code of the response.</param>
    /// <param name="content">The content of the response, if any.</param>
    /// <returns>The response.</returns>
    private static HttpResponseMessage CreateResponse(HttpRequestMessage request, HttpStatusCode statusCode, HttpContent? content)
    {
        HttpResponseMessage response = new(statusCode) { RequestMessage = request };
        if (content is not null)
        {
            response.Content = content;
        }
        return response;
    }

    #endregion

}
