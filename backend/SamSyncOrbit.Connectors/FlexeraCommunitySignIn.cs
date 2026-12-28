using SamSyncOrbit.Connectors.Adapters;

namespace SamSyncOrbit.Connectors;

/// <summary>The Flexera Community sign-in saved on the Admin console's "Support cases" connection.</summary>
public sealed record FlexeraCommunitySignIn(Guid ConnectionId, string Username, string Password)
{
    public override string ToString() => $"FlexeraCommunitySignIn {{ ConnectionId = {ConnectionId} }}";

    /// <summary>Both null: the connection has no sign-in yet (or there's no database).</summary>
    public static async Task<(FlexeraCommunitySignIn? SignIn, string? Error)> FindAsync(IServiceProvider services, Guid? connectionId, CancellationToken ct)
    {
        var admin = await AdminConnections.FindAsync(services, FlexeraCommunityConnectorAdapter.Platform, connectionId, ct);
        if (admin is null) return (null, null);
        if (!admin.Connection.IsEnabled) return (null, "The Flexera Community connection is switched off in the Admin console.");
        if (admin.Credentials is not { } saved) return (null, null);
        return string.IsNullOrWhiteSpace(saved.Username) || string.IsNullOrEmpty(saved.Password)
            ? (null, "The Flexera Community connection needs both a username and a password.")
            : (new FlexeraCommunitySignIn(admin.Connection.Id, saved.Username.Trim(), saved.Password), null);
    }
}
