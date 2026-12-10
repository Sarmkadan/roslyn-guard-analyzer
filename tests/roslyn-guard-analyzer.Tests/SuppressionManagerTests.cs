#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Suppressions;
using Xunit;

/// <summary>
/// Tests for the <see cref="SuppressionManager"/> class.
/// </summary>
public sealed class SuppressionManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "suppression-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// Tests that a file name containing '..' inside a segment is accepted and saved.
    /// </summary>
    [Fact]
    public async Task SaveAsync_FileNameContainingDotDotInsideSegment_SavesFile()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        manager.AddSuppression(new SuppressionRecord
        {
            RuleId = "LYR001",
            TargetFile = "/src/LegacyRepository.cs",
            TargetElement = "LegacyRepository",
            Justification = "Known exception",
            Author = "tester",
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        });
        var path = Path.Combine(_root, "suppressions..json");

        // Act
        await manager.SaveAsync(path);

        // Assert
        File.Exists(path).Should().BeTrue();
    }

    /// <summary>
    /// Tests that a path with a standalone '..' segment is rejected with an <see cref="ArgumentException"/>.
    /// </summary>
    [Fact]
    public async Task SaveAsync_PathWithDotDotSegment_ThrowsArgumentException()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        var path = Path.Combine(_root, "nested", "..", "suppressions.json");

        // Act
        Func<Task> act = () => manager.SaveAsync(path);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>();
        File.Exists(Path.Combine(_root, "suppressions.json")).Should().BeFalse();
    }

    /// <summary>
    /// Tests that a cancelled token makes <see cref="SuppressionManager.SaveAsync"/> throw <see cref="OperationCanceledException"/>.
    /// </summary>
    [Fact]
    public async Task SaveAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = () => manager.SaveAsync(Path.Combine(_root, "suppressions.json"), cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    /// <summary>
    /// Tests that saving to a path whose parent directory cannot be created surfaces an <see cref="IOException"/>.
    /// </summary>
    [Fact]
    public async Task SaveAsync_UnwritablePath_ThrowsIOException()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        Directory.CreateDirectory(_root);
        var blocker = Path.Combine(_root, "blocker");
        File.WriteAllText(blocker, "not a directory");

        // Act
        Func<Task> act = () => manager.SaveAsync(Path.Combine(blocker, "suppressions.json"));

        // Assert
        await act.Should().ThrowAsync<IOException>();
    }

    /// <summary>
    /// Tests that a new suppression record is stored and matches a violation.
    /// </summary>
    [Fact]
    public void AddSuppression_NewRecord_IsStoredAndMatchesViolation()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        var violation = CreateViolation();
        var record = new SuppressionRecord
        {
            RuleId = violation.RuleId,
            TargetFile = violation.FilePath,
            TargetElement = "LegacyRepository",
            Justification = "Known exception",
            Author = "tester",
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        // Act
        manager.AddSuppression(record);

        // Assert
        manager.GetSuppressions().Should().ContainSingle();
        manager.IsSuppressed(violation).Should().BeTrue();
    }

    /// <summary>
    /// Tests that a violation is returned when filtering suppressed violations with an expired suppression.
    /// </summary>
    [Fact]
    public void FilterSuppressed_WithExpiredSuppression_ReturnsViolation()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        var violation = CreateViolation();
        manager.AddSuppression(new SuppressionRecord
        {
            RuleId = violation.RuleId,
            TargetFile = violation.FilePath,
            TargetElement = "LegacyRepository",
            Justification = "Expired",
            Author = "tester",
            CreatedAt = DateTime.UtcNow.AddDays(-10),
            ExpiresAt = DateTime.UtcNow.AddDays(-1),
            IsActive = true
        });

        // Act
        var remaining = manager.FilterSuppressed(new[] { violation });

        // Assert
        remaining.Should().ContainSingle();
    }

    /// <summary>
    /// Tests that a violation is hidden when filtering suppressed violations with an active suppression.
    /// </summary>
    [Fact]
    public void FilterSuppressed_ActiveSuppression_HidesViolation()
    {
        // Arrange
        var manager = new SuppressionManager(Substitute.For<ILogger<SuppressionManager>>());
        var violation = CreateViolation();
        manager.AddSuppression(new SuppressionRecord
        {
            RuleId = violation.RuleId,
            TargetFile = violation.FilePath,
            TargetElement = "LegacyRepository",
            Justification = "Approved suppression",
            Author = "tester",
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(2),
            IsActive = true
        });

        // Act
        var remaining = manager.FilterSuppressed(new[] { violation });

        // Assert
        remaining.Should().BeEmpty();
    }

    /// <summary>
    /// Creates a new <see cref="RuleViolation"/> instance for testing purposes.
    /// </summary>
    /// <returns>A new <see cref="RuleViolation"/> instance.</returns>
    private static RuleViolation CreateViolation()
    {
        var violation = new RuleViolation("LYR001", "Layer rule", "Violation", "/src/LegacyRepository.cs")
        {
            Severity = SeverityLevel.Error,
            LineNumber = 10,
            Category = RuleCategory.LayerDependency
        };
        violation.AddMetadata("ElementName", "LegacyRepository");
        return violation;
    }
}
