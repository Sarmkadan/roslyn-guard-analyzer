#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using FluentAssertions;
using NSubstitute;
using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Services;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Tests for method element extraction in <see cref="AnalysisService"/>, exercised through
/// <see cref="AnalysisService.AnalyzeFileAsync"/> on temporary C# files.
/// </summary>
public sealed class AnalysisServiceTests
{
    [Theory]
    [InlineData("public void Run() { }", "Run", "void")]
    [InlineData("public void Save(int id, string name) { }", "Save", "void")]
    [InlineData("public Task<T> Load<T>(int id) { return default!; }", "Load", "Task<T>")]
    [InlineData("public int Sum(int a, int b) => a + b;", "Sum", "int")]
    [InlineData("public Foo(int x) { }", "Foo", "")]
    public async Task AnalyzeFileAsync_MethodDeclaration_ExtractsNameAndReturnType(
        string declaration, string expectedName, string expectedReturnType)
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(declaration);

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var method = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Method);
            method.Name.Should().Be(expectedName);
            method.ReturnType.Should().Be(expectedReturnType);
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_AsyncMethodWithAttributeAndParameters_SetsNameAndIsAsync()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync("[Obsolete(\"use Fetch\")] public async Task<int> FetchAsync(string url, int retries) { return 0; }");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var method = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Method);
            method.Name.Should().Be("FetchAsync");
            method.IsAsync.Should().BeTrue();
            method.ReturnType.Should().Be("Task<int>");
        }
        finally
        {
            file.Dispose();
        }
    }

    private static AnalysisService CreateService()
    {
        var ruleEngine = Substitute.For<IRuleEngine>();
        ruleEngine.ExecuteAllRulesAsync(Arg.Any<List<CodeElement>>())
            .Returns(Task.FromResult(new List<RuleViolation>()));

        return new AnalysisService(ruleEngine, Substitute.For<IValidationService>());
    }

    /// <summary>
    /// Writes a C# file containing one public method declaration inside a class and returns a handle
    /// that deletes the temporary directory when disposed.
    /// </summary>
    private static async Task<TempSourceFile> WriteSourceFileAsync(string declaration)
    {
        var directory = Path.Combine(Path.GetTempPath(), "analysis-service-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var filePath = Path.Combine(directory, "Sample.cs");
        var source = "namespace Sample;\n\npublic class Repo\n{\n    " + declaration + "\n}\n";
        await File.WriteAllTextAsync(filePath, source);

        return new TempSourceFile(directory, filePath);
    }

    private sealed class TempSourceFile : IDisposable
    {
        private readonly string _directory;

        public TempSourceFile(string directory, string filePath)
        {
            _directory = directory;
            FilePath = filePath;
        }

        public string FilePath { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }
}
