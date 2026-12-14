namespace SamSyncOrbit.Connectors.Security;

public interface IConnectorHttpClientFactory
{
    HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null);
}

public sealed class ValidatedSocketsHttpClientFactory(OutboundUrlValidator validator) : IConnectorHttpClientFactory
{
    public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
        => validator.CreateValidatedHttpClient(validatedUri, timeout);
}
