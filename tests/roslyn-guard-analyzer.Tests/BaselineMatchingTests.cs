#nullable enable

using System;
using System.Collections.Generic;

using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Services;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Matching behaviour of <see cref="BaselineViolation.Matches"/>, <see cref="Baseline.Contains"/>
/// and <see cref="BaselineService.FilterNewViolations"/> across line moves, rule, path, message and expiration changes.
/// </summary>
public sealed class BaselineMatchingTests
{
    private const string RuleId = "LYR001";
    private const string FilePath = "src/Services/Known.cs";

    #region Line tolerance

    [Fact]
    public void Matches_SameViolationMovedByFiveLines_ReturnsTrue()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var moved = CreateViolation(RuleId, FilePath, lineNumber: 15, message: "Layer dependency violation");

        // Act
        var result = baseline.Matches(moved);

        // Assert
        result.Should().BeTrue("a violation moved by 5 lines is within the line tolerance and must stay baselined");
    }

    [Fact(Skip = "Bug: Matches() documents a 5-line tolerance, but when the content hash matches it returns true for any line distance (the Math.Abs check at BaselineViolation.cs:232 has an identical return true in both branches).")]
    public void Matches_SameViolationMovedBySixLines_ReturnsFalse()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var moved = CreateViolation(RuleId, FilePath, lineNumber: 16, message: "Layer dependency violation");

        // Act
        var result = baseline.Matches(moved);

        // Assert
        result.Should().BeFalse("a violation moved by 6 lines is outside the documented 5-line tolerance");
    }

    #endregion

    #region Rule and path identity

    [Fact]
    public void Matches_SameLocationWithDifferentRuleId_ReturnsFalse()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var otherRule = CreateViolation("NAM001", FilePath, lineNumber: 10, message: "Layer dependency violation");

        // Act
        var result = baseline.Matches(otherRule);

        // Assert
        result.Should().BeFalse("a different rule at the same location is a different violation");
    }

    [Fact]
    public void Matches_PathDiffersOnlyBySeparator_ReturnsTrue()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var contentHash = BaselineViolation.ComputeContentHash(original);
        var baseline = new BaselineViolation(RuleId, "src\\Services\\Known.cs", 10, contentHash);
        var backslashed = CreateViolation(RuleId, "src\\Services\\Known.cs", lineNumber: 10, message: "Layer dependency violation");

        // Act
        var fromForwardSlashBaseline = baseline.Matches(original);
        var fromBackslashBaseline = BaselineViolation.FromRuleViolation(original).Matches(backslashed);

        // Assert
        fromForwardSlashBaseline.Should().BeTrue("PathNormalizer treats '\\' and '/' as the same separator");
        fromBackslashBaseline.Should().BeTrue("PathNormalizer treats '\\' and '/' as the same separator");
    }

    [Fact]
    public void Matches_PathDiffersOnlyByCase_ReturnsTrue()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var upperCased = CreateViolation(RuleId, "SRC/SERVICES/KNOWN.CS", lineNumber: 10, message: "Layer dependency violation");

        // Act
        var result = baseline.Matches(upperCased);

        // Assert
        result.Should().BeTrue("PathNormalizer's default mode is case-insensitive");
    }

    #endregion

    #region Message changes

    [Fact]
    public void Matches_MessageChangedAtSameLocation_MatchesViaLegacyLineFallback()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var reworded = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation in Services");

        // Act
        var result = baseline.Matches(reworded);

        // Assert
        // The content hash differs, so the match comes from the exact RuleId/path/line fallback
        // (kept for baselines without a hash). Pinned here so a change to that fallback is visible.
        result.Should().BeTrue("the exact RuleId/path/line fallback still applies when the message changes");
    }

    [Fact]
    public void Matches_MessageChangedAndLineMoved_ReturnsFalse()
    {
        // Arrange
        var original = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Layer dependency violation");
        var baseline = BaselineViolation.FromRuleViolation(original);
        var reworded = CreateViolation(RuleId, FilePath, lineNumber: 12, message: "Layer dependency violation in Services");

        // Act
        var result = baseline.Matches(reworded);

        // Assert
        result.Should().BeFalse("with a changed hash and a different line, neither the hash nor the fallback applies");
    }

    #endregion

    #region FilterNewViolations with expiration

    [Fact]
    public void FilterNewViolations_WithExpiration_ReportsViolationWhoseBaselineEntryExpired()
    {
        // Arrange
        var service = new BaselineService(Substitute.For<ILogger<BaselineService>>());
        var expired = CreateViolation(RuleId, "src/Old.cs", lineNumber: 10, message: "Old violation");
        var fresh = CreateViolation(RuleId, "src/Fresh.cs", lineNumber: 10, message: "Fresh violation");

        var baseline = new Baseline("Proj");
        var expiredEntry = BaselineViolation.FromRuleViolation(expired);
        expiredEntry.CreatedAt = DateTime.UtcNow.AddDays(-30);
        var freshEntry = BaselineViolation.FromRuleViolation(fresh);
        freshEntry.CreatedAt = DateTime.UtcNow.AddDays(-1);
        baseline.AddViolation(expiredEntry);
        baseline.AddViolation(freshEntry);

        var violations = new List<RuleViolation> { expired, fresh };

        // Act
        var filtered = service.FilterNewViolations(violations, baseline, TimeSpan.FromDays(7));

        // Assert
        filtered.Should().ContainSingle().Which.Should().BeSameAs(expired,
            "an entry older than the expiration window no longer suppresses its violation");
        baseline.ViolationCount.Should().Be(1, "RemoveExpired drops the stale entry from the baseline");
    }

    [Fact]
    public void FilterNewViolations_WithDefaultExpiration_KeepsOldEntries()
    {
        // Arrange
        var service = new BaselineService(Substitute.For<ILogger<BaselineService>>());
        var old = CreateViolation(RuleId, FilePath, lineNumber: 10, message: "Old violation");

        var baseline = new Baseline("Proj");
        var oldEntry = BaselineViolation.FromRuleViolation(old);
        oldEntry.CreatedAt = DateTime.UtcNow.AddDays(-365);
        baseline.AddViolation(oldEntry);

        // Act
        var filtered = service.FilterNewViolations(new List<RuleViolation> { old }, baseline);

        // Assert
        filtered.Should().BeEmpty("default expiration means no expiry, so the old entry still suppresses the violation");
        baseline.ViolationCount.Should().Be(1);
    }

    #endregion

    private static RuleViolation CreateViolation(string ruleId, string filePath, int lineNumber, string message)
    {
        return new RuleViolation(ruleId, "Rule " + ruleId, message, filePath)
        {
            LineNumber = lineNumber,
            CodeSnippet = "var x = 1;"
        };
    }
}
