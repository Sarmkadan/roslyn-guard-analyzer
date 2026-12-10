#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

public class WebhookHandlerTests
{
    private readonly RoslynGuardAnalyzer.Integration.HttpClientFactory _httpClientFactory = new();
    private const string TestUrl = "https://example.com/webhook";
    private const string TestEventType = "AnalysisCompleted";

    #region Constructor Tests

    [Fact] public void Constructor_WithNullHttpClientFactory_CreatesDefaultInstance() =>
        Assert.NotNull(new RoslynGuardAnalyzer.Integration.WebhookHandler(httpClientFactory: null));

    [Fact] public void Constructor_WithValidHttpClientFactory_InitializesInstance() =>
        Assert.NotNull(new RoslynGuardAnalyzer.Integration.WebhookHandler(new()));

    [Fact] public void Constructor_WithDefaultParameters_InitializesEmptyWebhookList()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler();
        Assert.Empty(handler.GetAllWebhooks());
        Assert.Equal(0, handler.WebhookCount);
    }

    #endregion

    #region RegisterWebhook Tests

    [Fact] public void RegisterWebhook_WithValidParameters_ReturnsNonEmptyId()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.NotEmpty(id);
        Assert.True(Guid.TryParse(id, out _));
    }

    [Fact] public void RegisterWebhook_WithValidParameters_AddsWebhookToCollection()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Equal(0, handler.WebhookCount);
        handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.Equal(1, handler.WebhookCount);
    }

    [Fact] public void RegisterWebhook_WithValidParameters_CreatesActiveWebhook()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType);
        var webhook = handler.GetAllWebhooks().First(w => w.Id == id);
        Assert.True(webhook.IsActive);
        Assert.Equal(TestUrl, webhook.Url);
        Assert.Equal(TestEventType, webhook.EventType);
    }

    [Fact] public void RegisterWebhook_WithCustomHeaders_AddsHeadersToWebhook()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var headers = new Dictionary<string, string> { { "Authorization", "Bearer token123" } };
        var id = handler.RegisterWebhook(TestUrl, TestEventType, headers);
        var webhook = handler.GetAllWebhooks().First(w => w.Id == id);
        Assert.Single(webhook.Headers);
        Assert.Equal("Bearer token123", webhook.Headers["Authorization"]);
    }

    [Fact] public void RegisterWebhook_WithNullHeaders_CreatesWebhookWithEmptyHeaders()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType, headers: null);
        var webhook = handler.GetAllWebhooks().First(w => w.Id == id);
        Assert.Empty(webhook.Headers);
    }

    [Theory, InlineData(null), InlineData(""), InlineData("   ")]
    public void RegisterWebhook_WithNullOrEmptyUrl_ThrowsArgumentException(string? url)
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Throws<ArgumentException>(() => handler.RegisterWebhook(url!, TestEventType));
    }

    [Theory, InlineData(null), InlineData(""), InlineData("   ")]
    public void RegisterWebhook_WithNullOrEmptyEventType_ThrowsArgumentException(string? eventType)
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Throws<ArgumentException>(() => handler.RegisterWebhook(TestUrl, eventType!));
    }

    #endregion

    #region UnregisterWebhook Tests

    [Fact] public void UnregisterWebhook_WithValidId_ReturnsTrueAndRemovesWebhook()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.True(handler.UnregisterWebhook(id));
        Assert.Empty(handler.GetAllWebhooks());
    }

    [Fact] public void UnregisterWebhook_WithInvalidId_ReturnsFalse()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.False(handler.UnregisterWebhook("invalid-id"));
        Assert.Single(handler.GetAllWebhooks());
    }

    [Fact] public void UnregisterWebhook_WithEmptyId_ThrowsArgumentException()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Throws<ArgumentException>(() => handler.UnregisterWebhook(string.Empty));
    }

    #endregion

    #region DeactivateWebhook Tests

    [Fact] public void DeactivateWebhook_WithValidId_DeactivatesWebhook()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.True(handler.DeactivateWebhook(id));
        Assert.False(handler.GetAllWebhooks().First(w => w.Id == id).IsActive);
    }

    [Fact] public void DeactivateWebhook_WithInvalidId_ReturnsFalse()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.False(handler.DeactivateWebhook("invalid-id"));
    }

    [Fact] public void DeactivateWebhook_WithEmptyId_ThrowsArgumentException()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Throws<ArgumentException>(() => handler.DeactivateWebhook(string.Empty));
    }

    #endregion

    #region GetWebhooksForEvent Tests

    [Fact] public void GetWebhooksForEvent_WithMatchingEventType_ReturnsActiveWebhooks()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        handler.RegisterWebhook("https://example.com/other", "OtherEvent");
        var webhooks = handler.GetWebhooksForEvent(TestEventType);
        Assert.Single(webhooks);
        Assert.Equal(TestEventType, webhooks[0].EventType);
    }

    [Fact] public void GetWebhooksForEvent_WithNonMatchingEventType_ReturnsEmptyList()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        Assert.Empty(handler.GetWebhooksForEvent("NonExistent"));
    }

    [Fact] public void GetWebhooksForEvent_WithDeactivatedWebhooks_ReturnsOnlyActive()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id1 = handler.RegisterWebhook(TestUrl, TestEventType);
        var id2 = handler.RegisterWebhook("https://example.com/webhook2", TestEventType);
        handler.DeactivateWebhook(id2);
        var webhooks = handler.GetWebhooksForEvent(TestEventType);
        Assert.Single(webhooks);
        Assert.Equal(id1, webhooks[0].Id);
    }

    #endregion

    #region GetAllWebhooks Tests

    [Fact] public void GetAllWebhooks_WithNoWebhooks_ReturnsEmptyList()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        Assert.Empty(handler.GetAllWebhooks());
    }

    [Fact] public void GetAllWebhooks_WithMultipleWebhooks_ReturnsAll()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        handler.RegisterWebhook("https://example.com/other", "OtherEvent");
        Assert.Equal(2, handler.WebhookCount);
    }

    #endregion

    #region GetAllWebhooks Snapshot Tests

    [Fact] public void GetAllWebhooks_ReturnedList_DoesNotChangeWhenWebhookIsRegistered()
    {
        // Arrange
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(TestUrl, TestEventType);
        var snapshot = handler.GetAllWebhooks();

        // Act
        handler.RegisterWebhook("https://example.com/other", "OtherEvent");

        // Assert
        Assert.Single(snapshot);
        Assert.Equal(2, handler.WebhookCount);
    }

    [Fact] public void GetAllWebhooks_ReturnedList_DoesNotChangeWhenWebhookIsUnregistered()
    {
        // Arrange
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var id = handler.RegisterWebhook(TestUrl, TestEventType);
        var snapshot = handler.GetAllWebhooks();

        // Act
        handler.UnregisterWebhook(id);

        // Assert
        Assert.Single(snapshot);
        Assert.Empty(handler.GetAllWebhooks());
    }

    #endregion

    #region ToIso8601String Tests

    [Fact] public void ToIso8601String_WithUtcDateTime_FormatsWithColonSeparators()
    {
        var dt = new DateTime(2026, 12, 10, 13, 45, 7, DateTimeKind.Utc);
        Assert.Equal("2026-12-10T13:45:07Z", RoslynGuardAnalyzer.Integration.DateTimeExtensions.ToIso8601String(dt));
    }

    [Fact] public void ToIso8601String_UnderCultureWithDotTimeSeparator_StillUsesColon()
    {
        // Arrange: a culture whose time separator is not ':' (fi-FI-style locales differ across ICU builds,
        // so the separator is set explicitly to keep the test independent of the installed culture data).
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.TimeSeparator = ".";
        var dt = new DateTime(2026, 12, 10, 13, 45, 7, DateTimeKind.Utc);
        var previous = CultureInfo.CurrentCulture;

        try
        {
            // Act
            CultureInfo.CurrentCulture = culture;
            var result = RoslynGuardAnalyzer.Integration.DateTimeExtensions.ToIso8601String(dt);

            // Assert
            Assert.Equal("2026-12-10T13:45:07Z", result);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    #endregion

    #region Delivery Tests

    [Fact] public async Task TriggerWebhooksAsync_WithUserHeaderNamedLikeSystemHeader_DeliversWithSystemValues()
    {
        // Arrange
        using var server = new LoopbackWebhookServer();
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        handler.RegisterWebhook(server.Url, TestEventType, new Dictionary<string, string>
        {
            { "X-Event-Type", "UserSupplied" },
            { "x-timestamp", "0" },
            { "X-Custom", "custom-value" }
        });
        var received = server.ReceiveOneAsync();

        // Act
        await handler.TriggerWebhooksAsync(TestEventType, "{}");
        var request = await received;

        // Assert
        Assert.Equal(new[] { TestEventType }, request.Headers.GetValues("X-Event-Type"));
        Assert.Equal(new[] { "custom-value" }, request.Headers.GetValues("X-Custom"));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", request.Headers.Get("X-Timestamp") ?? string.Empty);
        Assert.Equal("{}", request.Body);
    }

    #endregion

    #region Thread Safety Tests

    [Fact] public async Task RegisterWebhook_IsThreadSafe()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var tasks = Enumerable.Range(0, 10).Select(i => Task.Run(() =>
            handler.RegisterWebhook($"https://example.com/webhook{i}", TestEventType))).ToList();
        await Task.WhenAll(tasks);
        Assert.Equal(10, handler.WebhookCount);
    }

    [Fact] public async Task UnregisterWebhook_IsThreadSafe()
    {
        var handler = new RoslynGuardAnalyzer.Integration.WebhookHandler(_httpClientFactory);
        var ids = Enumerable.Range(0, 10).Select(_ => handler.RegisterWebhook(TestUrl, TestEventType)).ToList();
        var tasks = ids.Select(id => Task.Run(() => handler.UnregisterWebhook(id))).ToList();
        await Task.WhenAll(tasks);
        Assert.Equal(0, handler.WebhookCount);
    }

    #endregion

    private sealed record CapturedRequest(NameValueCollection Headers, string Body);

    /// <summary>
    /// Single-use HTTP endpoint bound to 127.0.0.1 on a free port; disposed at the end of each test.
    /// </summary>
    private sealed class LoopbackWebhookServer : IDisposable
    {
        private readonly HttpListener _listener = new();

        public string Url { get; }

        public LoopbackWebhookServer()
        {
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }

            Url = $"http://127.0.0.1:{port}/hook";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
        }

        /// <summary>
        /// Waits for one request, answers 200 and returns what was received.
        /// </summary>
        public async Task<CapturedRequest> ReceiveOneAsync()
        {
            var context = await _listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(15));
            using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding);
            var body = await reader.ReadToEndAsync();
            context.Response.StatusCode = 200;
            context.Response.Close();
            return new CapturedRequest(context.Request.Headers, body);
        }

        public void Dispose() => _listener.Close();
    }
}