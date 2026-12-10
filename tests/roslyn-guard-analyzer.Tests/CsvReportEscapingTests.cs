#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Formatters;
using RoslynGuardAnalyzer.Services;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Tests that CSV output from <see cref="ReportingService"/> and <see cref="CsvFormatter"/>
/// is RFC 4180 well-formed and neutralizes spreadsheet formula injection.
/// </summary>
public sealed class CsvReportEscapingTests
{
    [Fact]
    public void GenerateFormattedReport_FilePathWithQuoteAndComma_RoundTripsThroughCsvParser()
    {
        // Arrange
        const string filePath = "src/\"Odd, name\".cs";
        var service = new ReportingService();
        var result = CreateResult(new RuleViolation("RG001", "EmptyCatch", "Empty catch", filePath)
        {
            Severity = SeverityLevel.Error,
            LineNumber = 3,
            ColumnNumber = 5,
            Category = RuleCategory.CodeStructure
        });

        // Act
        var rows = ParseCsv(service.GenerateFormattedReport(result, "CSV"));

        // Assert
        rows.Should().HaveCount(2);
        rows[0].Should().HaveCount(8);
        rows[1].Should().HaveCount(8);
        rows[1][IndexOf(rows[0], "FilePath")].Should().Be(filePath);
    }

    [Fact]
    public async Task SaveReportAsync_FilePathWithQuoteAndComma_RoundTripsThroughCsvParser()
    {
        // Arrange
        const string filePath = "src/\"a\", b.cs";
        var report = new ViolationReport("Title", "Project")
        {
            Format = ReportFormat.Csv
        };
        var group = new ViolationGroup { Name = "Group" };
        group.Violations.Add(new RuleViolation("RG002", "Naming", "Bad name", filePath)
        {
            Severity = SeverityLevel.Warning,
            LineNumber = 1,
            Category = RuleCategory.NamingConvention
        });
        report.AddViolationGroup(group);
        var path = Path.Combine(Path.GetTempPath(), $"rga-csv-{Guid.NewGuid():N}.csv");

        try
        {
            // Act
            await new ReportingService().SaveReportAsync(report, path);
            var rows = ParseCsv(await File.ReadAllTextAsync(path));

            // Assert
            rows.Should().HaveCount(2);
            rows[1][IndexOf(rows[0], "FilePath")].Should().Be(filePath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void FormatViolations_FilePathWithQuoteAndComma_RoundTripsThroughCsvParser()
    {
        // Arrange
        const string filePath = "src/\"Odd, name\".cs";
        var formatter = new CsvFormatter();
        var violations = new List<RuleViolation>
        {
            new("RG003", "Async", "Missing await", filePath) { Severity = SeverityLevel.Info, LineNumber = 7, ColumnNumber = 1 }
        };

        // Act
        var rows = ParseCsv(formatter.FormatViolations(violations));

        // Assert
        rows.Should().HaveCount(2);
        rows[1][IndexOf(rows[0], "File")].Should().Be(filePath);
    }

    [Theory]
    [InlineData('=')]
    [InlineData('+')]
    [InlineData('-')]
    [InlineData('@')]
    public void GenerateFormattedReport_MessageStartingWithFormulaTrigger_IsNeutralized(char trigger)
    {
        // Arrange
        var message = $"{trigger}HYPERLINK(\"http://example.invalid\",\"x\")";
        var service = new ReportingService();
        var result = CreateResult(new RuleViolation("RG004", "Naming", message, "Foo.cs")
        {
            Severity = SeverityLevel.Warning,
            LineNumber = 1,
            Category = RuleCategory.NamingConvention
        });

        // Act
        var rows = ParseCsv(service.GenerateFormattedReport(result, "CSV"));

        // Assert
        rows[1][IndexOf(rows[0], "Message")].Should().Be("'" + message);
    }

    [Fact]
    public void FormatViolations_MessageStartingWithEquals_IsNeutralized()
    {
        // Arrange
        const string message = "=SUM(A1:A2)";
        var formatter = new CsvFormatter();
        var violations = new List<RuleViolation>
        {
            new("RG005", "Naming", message, "Foo.cs") { Severity = SeverityLevel.Error, LineNumber = 1, ColumnNumber = 1 }
        };

        // Act
        var rows = ParseCsv(formatter.FormatViolations(violations));

        // Assert
        rows[1][IndexOf(rows[0], "Message")].Should().Be("'" + message);
    }

    private static AnalysisResult CreateResult(RuleViolation violation)
    {
        var result = new AnalysisResult("SampleProject", "/src/SampleProject");
        result.AddViolation(violation);
        return result;
    }

    private static int IndexOf(IReadOnlyList<string> header, string name)
    {
        var index = header.ToList().IndexOf(name);
        return index >= 0 ? index : throw new KeyNotFoundException($"Column '{name}' not found in header.");
    }

    /// <summary>
    /// Minimal RFC 4180 parser: quoted fields may contain commas, CR/LF and doubled quotes.
    /// </summary>
    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i += 2;
                }
                else if (c == '"')
                {
                    inQuotes = false;
                    i++;
                }
                else
                {
                    field.Append(c);
                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                i++;
            }
            else if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
                i++;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;

                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = new List<string>();
                i++;
            }
            else
            {
                field.Append(c);
                i++;
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }
}
