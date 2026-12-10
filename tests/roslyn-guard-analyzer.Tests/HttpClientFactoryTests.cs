using Xunit;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Net;
using System;

namespace RoslynGuardAnalyzer.Integration.Tests;
public class HttpClientFactoryTests
{
    [Fact]
    public async Task ExecuteWithRetryAsync_RepeatedServerErrors_OpensCircuitBreaker()
    {
        // Arrange
        using var factory = new HttpClientFactory(new HttpClientFactoryOptions
        {
            MaxRetries = 1,
            CircuitBreakerFailureThreshold = 2,
            CircuitBreakerOpenDuration = TimeSpan.FromMinutes(1)
        });
        using var client = new HttpClient();
        var responses = new Queue<HttpResponseMessage>(new[] { Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable) });
        var requestSent = false;

        // Act
        using var first = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            factory.ExecuteWithRetryAsync(client, _ =>
            {
                requestSent = true;
                return Next(responses);
            }));
        Assert.False(requestSent);
    }

    [Fact]
    public async Task ExecuteWithRetryAsync_SuccessAfterFailures_ResetsFailureCount()
    {
        // Arrange
        using var factory = new HttpClientFactory(new HttpClientFactoryOptions
        {
            MaxRetries = 0,
            CircuitBreakerFailureThreshold = 3,
            CircuitBreakerOpenDuration = TimeSpan.FromMinutes(1)
        });
        using var client = new HttpClient();
        var responses = new Queue<HttpResponseMessage>(new[]
        {
            Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.OK),
            Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.ServiceUnavailable)
        });

        // Act
        using var r1 = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));
        using var r2 = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));
        using var r3 = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));
        using var r4 = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));
        using var r5 = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));

        // Assert: the 200 reset the count, so the breaker never reached the threshold of 3 consecutive failures.
        Assert.Equal(HttpStatusCode.OK, r3.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r4.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r5.StatusCode);
    }

    [Fact]
    public async Task ExecuteWithRetryAsync_TransientResponses_DisposesIntermediateResponses()
    {
        // Arrange
        using var factory = new HttpClientFactory(new HttpClientFactoryOptions { MaxRetries = 2 });
        using var client = new HttpClient();
        var intermediate1 = new TrackingContent();
        var intermediate2 = new TrackingContent();
        var final = new TrackingContent();
        var responses = new Queue<HttpResponseMessage>(new[]
        {
            new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = intermediate1 },
            new HttpResponseMessage((HttpStatusCode)429) { Content = intermediate2 },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = final }
        });

        // Act
        using var response = await factory.ExecuteWithRetryAsync(client, _ => Next(responses));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(intermediate1.IsDisposed);
        Assert.True(intermediate2.IsDisposed);
        Assert.False(final.IsDisposed);
    }

    private static HttpResponseMessage Respond(HttpStatusCode statusCode) =>
        new(statusCode) { Content = new TrackingContent() };

    private static Task<HttpResponseMessage> Next(Queue<HttpResponseMessage> responses) =>
        Task.FromResult(responses.Dequeue());

    /// <summary>
    /// Test content that records whether its owning response has been disposed.
    /// </summary>
    private sealed class TrackingContent : HttpContent
    {
        public bool IsDisposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.CompletedTask;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
