#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using RoslynGuardAnalyzer.Cli;
using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Services;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Covers the command-line option paths in <see cref="Program"/>: format, rule filter, strict exit code,
/// and --create-baseline validation.
/// </summary>
public sealed class ProgramArgumentTests
{
    [Fact]
    public void ParseCliOptions_FormatFlag_SetsOutputFormat()
    {
        // Arrange & Act
        var options = Program.ParseCliOptions(["./src", "--format", "json"]);

        // Assert
        options.OutputFormat.Should().Be("json");
    }

    [Fact]
    public void ParseCliOptions_NoStrictFlag_DoesNotFailOnViolations()
    {
        // Arrange & Act
        var options = Program.ParseCliOptions(["./src"]);

        // Assert
        options.FailOnViolations.Should().BeFalse();
    }

    [Theory]
    [InlineData("--strict")]
    [InlineData("-s")]
    public void ParseCliOptions_StrictFlag_EnablesFailOnViolations(string flag)
    {
        // Arrange & Act
        var options = Program.ParseCliOptions(["./src", flag]);

        // Assert
        options.FailOnViolations.Should().BeTrue();
    }

    [Fact]
    public void ParseCliOptions_RulesFlag_SplitsRuleIds()
    {
        // Arrange & Act
        var options = Program.ParseCliOptions(["./src", "-r", "LYR001,NAM001"]);

        // Assert
        options.RuleFilter.Should().Equal("LYR001", "NAM001");
    }

    [Fact]
    public void ApplyRuleFilter_ListedRuleIds_KeepsOnlyMatchingViolationsCaseInsensitively()
    {
        // Arrange
        var result = CreateResult();

        // Act
        Program.ApplyRuleFilter(result, ["lyr001", " ASY001 "]);

        // Assert
        result.Violations.Select(v => v.RuleId).Should().BeEquivalentTo(["LYR001", "ASY001"]);
        result.ViolationCount.Should().Be(2);
    }

    [Fact]
    public void ApplyRuleFilter_ListedRuleIds_RebuildsSeveritySummary()
    {
        // Arrange
        var result = CreateResult();

        // Act
        Program.ApplyRuleFilter(result, ["NAM001"]);

        // Assert
        result.ViolationsBySeverity.Should().ContainKey("Warning").WhoseValue.Should().Be(1);
        result.ViolationsBySeverity.Should().NotContainKey("Error");
        result.ViolationsByCategory.Values.Sum().Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ,  ")]
    public void ApplyRuleFilter_NoUsableRuleIds_KeepsAllViolations(string ruleIdsText)
    {
        // Arrange
        var result = CreateResult();
        var ruleIds = ruleIdsText.Split(',');

        // Act
        Program.ApplyRuleFilter(result, ruleIds);

        // Assert
        result.ViolationCount.Should().Be(3);
    }

    [Theory]
    [InlineData("text", "ROSLYN GUARD ANALYZER")]
    [InlineData("csv", "Rule,Severity,Message")]
    [InlineData("html", "<html")]
    [InlineData("sarif", "2.1.0")]
    [InlineData("xml", "<?xml")]
    public void RenderReport_KnownFormat_ProducesThatFormat(string format, string expectedFragment)
    {
        // Arrange
        var result = CreateResult();

        // Act
        var output = Program.RenderReport(result, format, new ReportingService());

        // Assert
        output.Should().Contain(expectedFragment);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("JSON")]
    public void RenderReport_JsonFormat_ProducesParseableJson(string format)
    {
        // Arrange
        var result = CreateResult();

        // Act
        var output = Program.RenderReport(result, format, new ReportingService());

        // Assert
        var parse = () => JsonDocument.Parse(output);
        parse.Should().NotThrow();
    }

    [Fact]
    public void RenderReport_UnknownFormat_FallsBackToTextReport()
    {
        // Arrange
        var result = CreateResult();

        // Act
        var output = Program.RenderReport(result, "yaml", new ReportingService());

        // Assert
        output.Should().Contain("ROSLYN GUARD ANALYZER");
    }

    [Theory]
    [InlineData(0, false, ExitCode.Success)]
    [InlineData(3, false, ExitCode.Success)]
    [InlineData(0, true, ExitCode.Success)]
    [InlineData(3, true, ExitCode.ViolationsFound)]
    public void ResolveExitCode_ViolationsOnlyFailWhenStrict(int violationCount, bool strict, ExitCode expected)
    {
        // Arrange & Act
        var exitCode = Program.ResolveExitCode(violationCount, strict);

        // Assert
        exitCode.Should().Be(expected);
    }

    [Fact]
    public async Task Main_CreateBaselineWithoutOutput_ReturnsBadArguments()
    {
        // Arrange
        var args = new[] { "./src", "--create-baseline" };

        // Act
        var exitCode = await Program.Main(args);

        // Assert
        exitCode.Should().Be((int)ExitCode.BadArguments);
    }

    private static AnalysisResult CreateResult()
    {
        var result = new AnalysisResult("Sample", "/src/Sample");
        result.AddViolation(new RuleViolation("LYR001", "LayerDependency", "Layer breach", "Foo.cs")
        {
            Severity = SeverityLevel.Error,
            LineNumber = 3,
            Category = RuleCategory.LayerDependency
        });
        result.AddViolation(new RuleViolation("NAM001", "NamingConvention", "Bad name", "Bar.cs")
        {
            Severity = SeverityLevel.Warning,
            LineNumber = 5,
            Category = RuleCategory.NamingConvention
        });
        result.AddViolation(new RuleViolation("ASY001", "AsyncPattern", "Not async", "Bar.cs")
        {
            Severity = SeverityLevel.Warning,
            LineNumber = 9,
            Category = RuleCategory.AsyncPattern
        });
        return result;
    }
}
