namespace NServiceBus.Transport.RabbitMQ.ManagementApi;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

partial class ManagementClient : IDisposable
{
    readonly HttpClient httpClient;
    readonly string escapedVirtualHost;

    const int defaultManagementPort = 15672;
    const int defaultManagementTlsPort = 15671;

    bool disposed;

    public ManagementClient(ConnectionConfiguration connectionConfiguration, ManagementApiConfiguration? managementApiConfiguration = null, bool disableRemoteCertificateValidation = false)
    {
        ArgumentNullException.ThrowIfNull(connectionConfiguration);

        UriBuilder uriBuilder;

        if (managementApiConfiguration?.Url is not null)
        {
            var uri = managementApiConfiguration.Url;

            if (!uri.EndsWith('/'))
            {
                uri += "/";
            }

            uriBuilder = new UriBuilder(uri)
            {
                UserName = managementApiConfiguration.UserName ?? connectionConfiguration.UserName,
                Password = managementApiConfiguration.Password ?? connectionConfiguration.Password
            };

            if (uriBuilder.Scheme is not ("http" or "https"))
            {
                throw new NotSupportedException($"URL scheme '{uriBuilder.Scheme}' is not supported for the RabbitMQ management API URL. Valid schemes are 'http' and 'https'.");
            }
        }
        else
        {
            uriBuilder = new UriBuilder
            {
                Scheme = connectionConfiguration.UseTls ? "https" : "http",
                Host = connectionConfiguration.Host,
                Port = connectionConfiguration.UseTls ? defaultManagementTlsPort : defaultManagementPort,
                UserName = managementApiConfiguration?.UserName ?? connectionConfiguration.UserName,
                Password = managementApiConfiguration?.Password ?? connectionConfiguration.Password
            };
        }

        escapedVirtualHost = Uri.EscapeDataString(connectionConfiguration.VirtualHost);

        var handler = new SocketsHttpHandler
        {
            Credentials = new NetworkCredential(uriBuilder.UserName, uriBuilder.Password),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PreAuthenticate = true
        };

        if (disableRemoteCertificateValidation)
        {
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            };
        }

        httpClient = new HttpClient(handler) { BaseAddress = uriBuilder.Uri };
    }

    public async Task CreatePolicy(string name, Policy policy, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(policy);

        var escapedPolicyName = Uri.EscapeDataString(name);
        await Put($"api/policies/{escapedVirtualHost}/{escapedPolicyName}", policy, cancellationToken).ConfigureAwait(false);
    }

    // For ServiceControl licensing component
    public async Task<List<Binding>> GetBindingsForExchange(string exchangeName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exchangeName);

        var escapedExchangeName = Uri.EscapeDataString(exchangeName);
        var response = await Get($"api/exchanges/{escapedVirtualHost}/{escapedExchangeName}/bindings/destination", ManagementJsonContext.Default.ListBinding, cancellationToken).ConfigureAwait(false);

        return response;
    }

    // For ServiceControl licensing component
    public async Task<List<Binding>> GetBindingsForQueue(string queueName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);

        var escapedQueueName = Uri.EscapeDataString(queueName);
        var response = await Get($"api/queues/{escapedVirtualHost}/{escapedQueueName}/bindings", ManagementJsonContext.Default.ListBinding, cancellationToken).ConfigureAwait(false);

        return response;
    }

    public async Task<List<FeatureFlag>> GetFeatureFlags(CancellationToken cancellationToken = default) => await Get("api/feature-flags", ManagementJsonContext.Default.ListFeatureFlag, cancellationToken).ConfigureAwait(false);

    public async Task<Overview> GetOverview(CancellationToken cancellationToken = default) => await Get("api/overview", ManagementJsonContext.Default.Overview, cancellationToken).ConfigureAwait(false);

    public async Task<Queue> GetQueue(string queueName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);

        var escapedQueueName = Uri.EscapeDataString(queueName);
        var response = await Get($"api/queues/{escapedVirtualHost}/{escapedQueueName}", ManagementJsonContext.Default.Queue, cancellationToken).ConfigureAwait(false);

        return response;
    }

    // For ServiceControl licensing component
    public async Task<(List<Queue> Queues, bool MorePages)> GetQueues(int page, int pageSize = 500, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 500);

        var response = await Get($"api/queues/{escapedVirtualHost}/?page={page}&page_size={pageSize}", ManagementJsonContext.Default.GetQueuesResult, cancellationToken).ConfigureAwait(false);

        return (response.Items, response.Page < response.PageCount);
    }

    async Task<T> Get<T>(string requestUri, JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken)
    {
        if (requestUri.StartsWith('/'))
        {
            throw new InvalidOperationException("An invalid request URI was provided. The request URI cannot be a root-relative URI.");
        }

        var response = await httpClient.GetFromJsonAsync(requestUri, jsonTypeInfo, cancellationToken).ConfigureAwait(false);

        return response ?? throw new HttpRequestException("RabbitMQ management API returned success but deserializing the response body returned null.");
    }

    async Task Put(string requestUri, Policy value, CancellationToken cancellationToken)
    {
        if (requestUri.StartsWith('/'))
        {
            throw new InvalidOperationException("An invalid request URI was provided. The request URI cannot be a root-relative URI.");
        }

        using var response = await httpClient.PutAsJsonAsync(requestUri, value, ManagementJsonContext.Default.Policy, cancellationToken).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposed)
        {
            if (disposing)
            {
                httpClient.Dispose();
            }

            disposed = true;
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(List<Binding>))]
    [JsonSerializable(typeof(List<FeatureFlag>))]
    [JsonSerializable(typeof(Overview))]
    [JsonSerializable(typeof(Queue))]
    [JsonSerializable(typeof(GetQueuesResult))]
    [JsonSerializable(typeof(Policy))]
    partial class ManagementJsonContext : JsonSerializerContext;
}
