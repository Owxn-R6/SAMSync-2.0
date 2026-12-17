namespace SamSyncOrbit.Connectors.Abstractions;

/// <summary>
/// An adapter that supports the OAuth authorization-code sign-in (auth mode OAuthAuthorizationCode):
/// an admin signs in once in the browser, and polls then run on the refresh token.
/// </summary>
public interface IOAuthAuthorizationCodeAdapter
{
    /// <summary>The platform's authorize page, relative to the connection's base URL.</summary>
    string AuthorizePath { get; }

    Task<OAuthCodeExchangeResult> ExchangeAuthorizationCodeAsync(
        ConnectorConnectionContext ctx,
        string code,
        string redirectUri,
        CancellationToken ct = default);
}
