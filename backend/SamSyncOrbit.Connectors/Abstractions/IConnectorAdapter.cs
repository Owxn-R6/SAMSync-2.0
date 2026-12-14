namespace SamSyncOrbit.Connectors.Abstractions;

public interface IConnectorAdapter
{
    string PlatformType { get; }

    Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default);

    Task<ConnectorPollResult> PollDatasetAsync(
        ConnectorConnectionContext ctx,
        ConnectorPollRequest request,
        CancellationToken ct = default);

    Task<ConnectorOutboundResult> PushOutboundAsync(
        ConnectorConnectionContext ctx,
        ConnectorOutboundRequest request,
        CancellationToken ct = default);
}

public interface IConnectorAdapterRegistry
{
    IConnectorAdapter? Resolve(string? platformType);
    IReadOnlyCollection<IConnectorAdapter> GetAll();
}

public sealed class ConnectorAdapterRegistry : IConnectorAdapterRegistry
{
    private readonly Dictionary<string, IConnectorAdapter> _adapters;

    public ConnectorAdapterRegistry(IEnumerable<IConnectorAdapter> adapters)
    {
        _adapters = new Dictionary<string, IConnectorAdapter>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in adapters)
        {
            _adapters[adapter.PlatformType] = adapter;
        }
    }

    public IConnectorAdapter? Resolve(string? platformType)
    {
        if (string.IsNullOrWhiteSpace(platformType))
        {
            return null;
        }

        return _adapters.TryGetValue(platformType.Trim(), out var adapter) ? adapter : null;
    }

    public IReadOnlyCollection<IConnectorAdapter> GetAll() => _adapters.Values;
}
