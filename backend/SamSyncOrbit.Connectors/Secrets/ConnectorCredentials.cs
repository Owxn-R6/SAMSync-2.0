namespace SamSyncOrbit.Connectors.Secrets;

public sealed record ConnectorCredentials(
    string? ClientId = null,
    string? ClientSecret = null,
    string? ApiKey = null,
    string? Username = null,
    string? Password = null,
    string? BearerToken = null,
    string? TokenUrl = null,
    string? Scope = null,
    Dictionary<string, string>? CustomHeaders = null,
    // Set only by the OAuth authorization-code sign-in (auth mode OAuthAuthorizationCode), never typed by an admin.
    string? RefreshToken = null);

public sealed record ConnectorSecretMetadata(
    bool HasCredentials,
    string? ClientIdDisplay,
    string? SecretHint,
    DateTimeOffset? UpdatedAt);

public static class ConnectorSecretMetadataBuilder
{
    public static ConnectorSecretMetadata Build(ConnectorCredentials creds, DateTimeOffset? updatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(creds);

        var clientIdDisplay = FirstNonBlank(creds.ClientId, creds.Username);
        var primarySecret = FirstNonBlank(creds.ClientSecret, creds.ApiKey, creds.Password, creds.BearerToken);
        var secretHint = MaskSecret(primarySecret);

        var hasCredentials =
            clientIdDisplay is not null ||
            primarySecret is not null ||
            !string.IsNullOrWhiteSpace(creds.TokenUrl) ||
            !string.IsNullOrWhiteSpace(creds.RefreshToken) ||
            (creds.CustomHeaders is { Count: > 0 });

        return new ConnectorSecretMetadata(
            HasCredentials: hasCredentials,
            ClientIdDisplay: clientIdDisplay,
            SecretHint: secretHint,
            UpdatedAt: updatedAt);
    }

    public static string? MaskSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return null;
        }

        var trimmed = secret.Trim();
        return trimmed.Length >= 6
            ? $"••••{trimmed[^4..]}"
            : "••••••";
    }

    private static string? FirstNonBlank(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
