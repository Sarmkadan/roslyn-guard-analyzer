#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RoslynGuardAnalyzer.Integration;

/// <summary>
/// Factory for creating and configuring HTTP clients for external integrations.
/// Manages client lifecycle, timeouts, retry policies, and a circuit‑breaker.
/// </summary>
public sealed class HttpClientFactory : IDisposable
{
    private readonly ConcurrentDictionary<string, SocketsHttpHandler> _handlerCache = new();
    private readonly HttpClientFactoryOptions _options;

    // Circuit‑breaker state; guarded by _circuitLock because one factory is shared across parallel sends.
    private readonly object _circuitLock = new();
    private int _failureCount;
    private DateTime _circuitOpenUntil = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of <see cref="HttpClientFactory"/>.
    /// </summary>
    /// <param name="options">
    /// Optional configuration. If <c>null</c>, default options are used.
    /// </param>
    public HttpClientFactory(HttpClientFactoryOptions? options = null)
    {
        _options = options ?? new HttpClientFactoryOptions();
    }

    /// <summary>
    /// Creates or returns a cached <see cref="HttpClient"/> for a specific endpoint.
    /// </summary>
    /// <param name="baseUrl">The base URL for the client.</param>
    /// <param name="clientName">
    /// Optional name used as the cache key. If omitted, <paramref name="baseUrl"/> is used.
    /// </param>
    /// <returns>A configured <see cref="HttpClient"/> instance.</returns>
    /// <exception cref="ArgumentException">When <paramref name="baseUrl"/> is null or empty.</exception>
    public HttpClient CreateClient(string baseUrl, string? clientName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseUrl);

        var key = clientName ?? baseUrl;

        var handler = _handlerCache.GetOrAdd(key, _ => CreateHandler(baseUrl));

        var client = new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = new Uri(baseUrl),
            Timeout = _options.DefaultTimeout
        };

        // Set default headers
        client.DefaultRequestHeaders.Add("User-Agent", "RoslynGuardAnalyzer/1.0");
        client.DefaultRequestHeaders.Add("Accept", "application/json");

        return client;
    }

    /// <summary>
    /// Creates a <see cref="SocketsHttpHandler"/> configured for connection pooling and DNS refresh.
    /// </summary>
    /// <param name="baseUrl">The base URL for the handler.</param>
    /// <returns>A configured <see cref="SocketsHttpHandler"/> instance.</returns>
    private SocketsHttpHandler CreateHandler(string baseUrl)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = _options.PooledConnectionLifetime,
            PooledConnectionIdleTimeout = _options.PooledConnectionLifetime,
            MaxConnectionsPerServer = _options.MaxConnectionsPerServer,
            EnableMultipleHttp2Connections = true,
            UseProxy = true,
            UseCookies = false,
            ActivityHeadersPropagator = null
        };

        if (_options.EnableDnsRefresh)
        {
            // Enable DNS refresh by setting the connection lifetime
            // The handler will automatically refresh DNS when pooled connections expire
        }

        return handler;
    }

    /// <summary>
    /// Executes an HTTP request with automatic retry, exponential back‑off with jitter,
    /// and a circuit‑breaker that blocks calls after a configurable number of failures.
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">
    /// A delegate that performs the request and returns a <see cref="HttpResponseMessage"/>.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the back‑off delays between attempts. It does not interrupt an attempt already sent by <paramref name="request"/>.
    /// </param>
    /// <returns>
    /// The first non‑transient response, or the last transient response once retries are exhausted.
    /// Callers own the returned response and must dispose it.
    /// </returns>
    /// <exception cref="ArgumentNullException">When <paramref name="client"/> or <paramref name="request"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">When the circuit breaker is open.</exception>
    /// <exception cref="HttpRequestException">
    /// When the request fails after all retry attempts.
    /// </exception>
    public async Task<HttpResponseMessage> ExecuteWithRetryAsync(
        HttpClient client,
        Func<HttpClient, Task<HttpResponseMessage>> request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);

        if (IsCircuitOpen())
            throw new InvalidOperationException("Circuit breaker is open; requests are temporarily blocked.");

        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HttpResponseMessage response;
            try
            {
                response = await request(client).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransientException(ex) && !cancellationToken.IsCancellationRequested)
            {
                RecordFailure();

                // Exhausted retries or breaker tripped: rethrow the original exception unchanged.
                if (attempt >= _options.MaxRetries || IsCircuitOpen())
                    throw;

                await DelayWithJitterAsync(attempt, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!IsTransientFailure(response.StatusCode))
            {
                RecordSuccess();
                return response;
            }

            RecordFailure();

            // Retries exhausted or breaker tripped: hand the last transient response to the caller.
            if (attempt >= _options.MaxRetries || IsCircuitOpen())
                return response;

            response.Dispose();
            await DelayWithJitterAsync(attempt, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Retrieves a JSON payload from the specified <paramref name="path"/>.
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="path">The relative path to request.</param>
    /// <returns>The response body as a string.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="client"/> or <paramref name="path"/> is <c>null</c>.</exception>
    public async Task<string> GetJsonAsync(HttpClient client, string path)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var response = await ExecuteWithRetryAsync(client, c => c.GetAsync(path)).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a JSON payload to the specified <paramref name="path"/> and returns the response body.
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="path">The relative path to post to.</param>
    /// <param name="jsonContent">The JSON payload.</param>
    /// <returns>The response body as a string.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="client"/>, <paramref name="path"/>, or <paramref name="jsonContent"/> is <c>null</c>.
    /// </exception>
    public async Task<string> PostJsonAsync(HttpClient client, string path, string jsonContent)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(jsonContent);

        var content = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");
        var response = await ExecuteWithRetryAsync(client, c => c.PostAsync(path, content)).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Clears the client cache and disposes all cached <see cref="SocketsHttpHandler"/> instances.
    /// </summary>
    public void ClearCache()
    {
        foreach (var handler in _handlerCache.Values)
        {
            handler.Dispose();
        }

        _handlerCache.Clear();
    }

    /// <summary>
    /// Disposes the factory, clearing the handler cache.
    /// </summary>
    public void Dispose() => ClearCache();

    // -----------------------------------------------------------------
    // Helper methods
    // -----------------------------------------------------------------

    private static bool IsTransientFailure(HttpStatusCode statusCode) =>
        statusCode switch
        {
            >= HttpStatusCode.InternalServerError => true,
            HttpStatusCode.RequestTimeout => true,
            (HttpStatusCode)429 => true, // Too Many Requests
            _ => false
        };

    private static bool IsTransientException(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException;

    private bool IsCircuitOpen()
    {
        lock (_circuitLock)
        {
            return DateTime.UtcNow < _circuitOpenUntil;
        }
    }

    private void RecordSuccess()
    {
        lock (_circuitLock)
        {
            _failureCount = 0;
        }
    }

    private void RecordFailure()
    {
        lock (_circuitLock)
        {
            _failureCount++;

            if (_failureCount >= _options.CircuitBreakerFailureThreshold)
                _circuitOpenUntil = DateTime.UtcNow + _options.CircuitBreakerOpenDuration;
        }
    }

    private static async Task DelayWithJitterAsync(int attempt, CancellationToken cancellationToken)
    {
        // Exponential back‑off with jitter (0‑100 ms)
        var jitter = Random.Shared.NextDouble() * 100;
        var delayMs = Math.Pow(2, attempt) * 100 + jitter;
        await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
    }
}
