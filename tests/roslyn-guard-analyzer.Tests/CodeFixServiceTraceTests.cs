#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using RoslynGuardAnalyzer.CodeFixes;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Utilities;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Serializes tests that mutate the process-wide <c>RGA_TRACE</c> environment variable.
/// </summary>
[CollectionDefinition("RGA_TRACE environment", DisableParallelization = true)]
public sealed class RgaTraceEnvironmentCollection
{
}

/// <summary>
/// Provides tests for the gated trace output emitted by <see cref="CodeFixService"/>.
/// </summary>
[Collection("RGA_TRACE environment")]
public sealed class CodeFixServiceTraceTests
{
    private const string TracePrefix = "[trace:codefix]";

    /// <summary>
    /// Tests that enabling <c>RGA_TRACE=codefix</c> logs fix registration with the equivalence key and fix identifiers.
    /// </summary>
    [Fact]
    public async Task GetFixesAsync_TraceEnabled_LogsFixRegistrationWithEquivalenceKey()
    {
        // Arrange
        using var env = new TraceEnvironment("codefix");
        var logger = new ListLogger<CodeFixService>();
        var service = new CodeFixService(logger);
        var violations = new[]
        {
            new RuleViolation("RG-N001", "Interface naming", "Interface should start with 'I'", "Test.cs")
            {
                LineNumber = 3,
                CodeSnippet = "interface MyInterface"
            }
        };

        // Act
        var fixes = await service.GetFixesAsync(violations);

        // Assert
        fixes.Should().ContainSingle();
        var trace = logger.TraceMessages;
        trace.Should().ContainSingle(m => m.StartsWith(TracePrefix + " Fix registered:", StringComparison.Ordinal));
        var line = trace.Single();
        line.Should().Contain("EquivalenceKey=RG-N001");
        line.Should().Contain($"ViolationId={violations[0].Id}");
        line.Should().Contain($"FixId={fixes[0].Id}");
        line.Should().Contain("Title=Prefix interface 'MyInterface' with 'I'");
    }

    /// <summary>
    /// Tests that applying a fix logs the resulting document diff size (changed lines and character delta).
    /// </summary>
    [Fact]
    public async Task ApplyFixesAsync_TraceEnabled_LogsDocumentDiffSize()
    {
        // Arrange
        using var env = new TraceEnvironment("codefix");
        var dir = CreateTempDirectory();
        try
        {
            var filePath = Path.Combine(dir, "Test.cs");
            await File.WriteAllTextAsync(filePath, "namespace N;\ninterface MyInterface\n{\n}\n");

            var logger = new ListLogger<CodeFixService>();
            var service = new CodeFixService(logger);
            var fixes = await service.GetFixesAsync(new[]
            {
                new RuleViolation("RG-N001", "Interface naming", "Interface should start with 'I'", filePath)
                {
                    LineNumber = 2,
                    CodeSnippet = "interface MyInterface"
                }
            });

            // Act
            var result = await service.ApplyFixesAsync(fixes);

            // Assert
            result.IsSuccess.Should().BeTrue();
            logger.TraceMessages.Should().ContainSingle(m =>
                m.StartsWith(TracePrefix + " Document diff:", StringComparison.Ordinal)
                && m.Contains("EquivalenceKeys=RG-N001")
                && m.Contains("FixCount=1")
                && m.Contains("ChangedLines=1")
                && m.Contains("CharDelta=1")
                && m.Contains("DryRun=False"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Tests that a dry run reports the diff as a dry run and does not modify the file on disk.
    /// </summary>
    [Fact]
    public async Task ApplyFixesAsync_TraceEnabledDryRun_LogsDiffWithoutWriting()
    {
        // Arrange
        using var env = new TraceEnvironment("codefix");
        var dir = CreateTempDirectory();
        try
        {
            var filePath = Path.Combine(dir, "Test.cs");
            const string original = "interface MyInterface\n";
            await File.WriteAllTextAsync(filePath, original);

            var logger = new ListLogger<CodeFixService>();
            var service = new CodeFixService(logger);
            var fixes = await service.GetFixesAsync(new[]
            {
                new RuleViolation("RG-N001", "Interface naming", "Interface should start with 'I'", filePath)
                {
                    LineNumber = 1,
                    CodeSnippet = "interface MyInterface"
                }
            });

            // Act
            await service.ApplyFixesAsync(fixes, dryRun: true);

            // Assert
            logger.TraceMessages.Should().ContainSingle(m => m.Contains("DryRun=True") && m.Contains("ChangedLines=1"));
            (await File.ReadAllTextAsync(filePath)).Should().Be(original);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Tests that no trace records are emitted when <c>RGA_TRACE</c> is not set.
    /// </summary>
    [Fact]
    public async Task GetFixesAsync_TraceDisabled_EmitsNoTraceRecords()
    {
        // Arrange
        using var env = new TraceEnvironment(null);
        var logger = new ListLogger<CodeFixService>();
        var service = new CodeFixService(logger);
        var violations = new[]
        {
            new RuleViolation("RG-N001", "Interface naming", "Interface should start with 'I'", "Test.cs")
            {
                LineNumber = 1,
                CodeSnippet = "interface MyInterface"
            }
        };

        // Act
        var fixes = await service.GetFixesAsync(violations);

        // Assert
        fixes.Should().ContainSingle();
        logger.TraceMessages.Should().BeEmpty();
    }

    /// <summary>
    /// Tests that <see cref="GatedTrace.IsEnabled"/> matches listed areas case-insensitively and honours <c>all</c>.
    /// </summary>
    [Theory]
    [InlineData(null, "codefix", false)]
    [InlineData("", "codefix", false)]
    [InlineData("codefix", "codefix", true)]
    [InlineData("CodeFix", "codefix", true)]
    [InlineData("baseline, codefix", "codefix", true)]
    [InlineData("baseline", "codefix", false)]
    [InlineData("all", "codefix", true)]
    [InlineData("*", "codefix", true)]
    public void GatedTraceIsEnabled_ParsesEnvironmentValue(string? setting, string area, bool expected)
    {
        // Arrange
        using var env = new TraceEnvironment(setting);

        // Act
        var enabled = GatedTrace.IsEnabled(area);

        // Assert
        enabled.Should().Be(expected);
    }

    private static string CreateTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rga-trace-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Sets <c>RGA_TRACE</c> for the lifetime of the scope and restores the previous value on dispose.</summary>
    private sealed class TraceEnvironment : IDisposable
    {
        private readonly string? _previous;

        public TraceEnvironment(string? value)
        {
            _previous = Environment.GetEnvironmentVariable(GatedTrace.EnvironmentVariable);
            Environment.SetEnvironmentVariable(GatedTrace.EnvironmentVariable, value);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(GatedTrace.EnvironmentVariable, _previous);
        }
    }

    /// <summary>In-memory <see cref="ILogger{T}"/> that records formatted messages for assertions.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        /// <summary>Gets the formatted messages emitted at <see cref="LogLevel.Information"/> whose text starts with the trace prefix.</summary>
        public IReadOnlyList<string> TraceMessages =>
            _entries
                .Where(e => e.Level == LogLevel.Information && e.Message.StartsWith(TracePrefix, StringComparison.Ordinal))
                .Select(e => e.Message)
                .ToList();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
