#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace RoslynGuardAnalyzer.Integration;

/// <summary>
/// Manages webhook registrations and dispatches analysis results to external endpoints.
/// Useful for CI/CD pipeline integrations and notifications.
/// </summary>
public sealed class WebhookHandler
{
    private const string XEventTypeHeader = "X-Event-Type";
    private const string XTimestampHeader = "X-Timestamp";
    private const string JsonContentType = "application/json";

    public sealed class WebhookRegistration
    {
        public required string Id { get; init; }
        public required string Url { get; init; }
        public required string EventType { get; init; } // AnalysisCompleted, ViolationDetected, etc.
        public Dictionary<string, string> Headers { get; init; } = [];
        public bool IsActive { get; set; } = true;
        public DateTime RegisteredAt { get; init; } = DateTime.UtcNow;
    }

    private readonly List<WebhookRegistration> _webhooks = [];
    private readonly HttpClientFactory _httpClientFactory;
    private readonly object _lockObject = new();

    /// <summary>
    /// Parameterless constructor used by JSON deserialization. The optional-parameter
    /// constructor below is not usable by System.Text.Json because its parameter does
    /// not bind to any property.
    /// </summary>
    [System.Text.Json.Serialization.JsonConstructor]
    public WebhookHandler()
        : this(null)
    {
    }

    public WebhookHandler(HttpClientFactory? httpClientFactory = null)
    {
        _httpClientFactory = httpClientFactory ?? new HttpClientFactory();
    }

    /// <summary>
    /// Registers a new webhook for a specific event type.
    /// </summary>
    public string RegisterWebhook(string url, string eventType, Dictionary<string, string>? headers = null)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Webhook URL cannot be null or empty", nameof(url));

        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("Event type cannot be null or empty", nameof(eventType));

        lock (_lockObject)
        {
            var registration = new WebhookRegistration
            {
                Id = Guid.NewGuid().ToString(),
                Url = url,
                EventType = eventType,
                Headers = headers ?? new Dictionary<string, string>()
            };

            _webhooks.Add(registration);
            return registration.Id;
        }
    }

    /// <summary>
    /// Unregisters a webhook by ID.
    /// </summary>
    public bool UnregisterWebhook(string webhookId)
    {
        ArgumentException.ThrowIfNullOrEmpty(webhookId);
        lock (_lockObject)
        {
            var webhook = _webhooks.FirstOrDefault(w => w.Id == webhookId);
            return webhook is not null && _webhooks.Remove(webhook);
        }
    }

    /// <summary>
    /// Deactivates a webhook without removing it.
    /// </summary>
    public bool DeactivateWebhook(string webhookId)
    {
        ArgumentException.ThrowIfNullOrEmpty(webhookId);
        lock (_lockObject)
        {
            var webhook = _webhooks.FirstOrDefault(w => w.Id == webhookId);
            if (webhook is not null)
            {
                webhook.IsActive = false;
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Triggers webhooks for a specific event type with the given payload.
    /// </summary>
    public async Task TriggerWebhooksAsync(string eventType, string jsonPayload)
    {
        ArgumentException.ThrowIfNullOrEmpty(eventType);
        ArgumentException.ThrowIfNullOrEmpty(jsonPayload);
        List<WebhookRegistration> matchingWebhooks;

        lock (_lockObject)
        {
            matchingWebhooks = _webhooks
                .Where(w => w.IsActive && w.EventType == eventType)
                .ToList();
        }

        var tasks = matchingWebhooks.Select(webhook =>
            SendWebhookAsync(webhook, jsonPayload)
        ).ToList();

        await Task.WhenAll(tasks.Where(t => t is not null)!);
    }

    /// <summary>
    /// Sends a webhook request to a registered endpoint.
    /// </summary>
    private async Task SendWebhookAsync(WebhookRegistration webhook, string payload)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient(webhook.Url, $"webhook-{webhook.Id}");

            // Set explicit timeout of 10 seconds
            client.Timeout = TimeSpan.FromSeconds(10);

            // A request message cannot be sent twice, so each attempt (including retries) builds its own.
            using var response = await _httpClientFactory.ExecuteWithRetryAsync(client, async c =>
            {
                using var request = BuildWebhookRequest(webhook, payload);
                return await c.SendAsync(request);
            });

            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Webhook {webhook.Id} returned status {response.StatusCode}");
            }
        }
        catch (TaskCanceledException)
        {
            Console.Error.WriteLine($"Webhook {webhook.Id} timed out after 10s");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error sending webhook {webhook.Id}: {ex.Message}");
        }
    }

    /// <summary>
    /// Builds a new POST request for one delivery attempt. Custom headers go on the request;
    /// the X-Event-Type and X-Timestamp headers replace any user-supplied header with the same name.
    /// </summary>
    private static HttpRequestMessage BuildWebhookRequest(WebhookRegistration webhook, string payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, webhook.Url)
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, JsonContentType)
        };

        foreach (var header in webhook.Headers)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        request.Headers.Remove(XEventTypeHeader);
        request.Headers.TryAddWithoutValidation(XEventTypeHeader, webhook.EventType);
        request.Headers.Remove(XTimestampHeader);
        request.Headers.TryAddWithoutValidation(XTimestampHeader, DateTime.UtcNow.ToIso8601String());

        return request;
    }

    /// <summary>
    /// Gets a snapshot of all registered webhooks, including inactive ones.
    /// </summary>
    /// <returns>
    /// A copy taken under the lock. Later registrations or removals do not change it.
    /// </returns>
    public IReadOnlyList<WebhookRegistration> GetAllWebhooks()
    {
        lock (_lockObject)
        {
            return _webhooks.ToList().AsReadOnly();
        }
    }

    /// <summary>
    /// Gets active webhooks for a specific event type.
    /// </summary>
    public IReadOnlyList<WebhookRegistration> GetWebhooksForEvent(string eventType)
    {
        ArgumentException.ThrowIfNullOrEmpty(eventType);
        lock (_lockObject)
        {
            return _webhooks
                .Where(w => w.IsActive && w.EventType == eventType)
                .ToList()
                .AsReadOnly();
        }
    }

    /// <summary>
    /// Gets the count of registered webhooks.
    /// </summary>
    public int WebhookCount
    {
        get
        {
            lock (_lockObject)
            {
                return _webhooks.Count;
            }
        }
    }
}

internal static class DateTimeExtensions
{
    public static string ToIso8601String(this DateTime dt)
    {
        // ':' is the culture's time separator in custom formats, so the format must be culture-invariant.
        return dt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }
}
