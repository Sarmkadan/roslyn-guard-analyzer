# GatedTrace

`GatedTrace` (in `RoslynGuardAnalyzer.Utilities`) is a static helper that writes opt-in structured trace records for named analyzer areas. Tracing is disabled unless the `RGA_TRACE` environment variable lists the area. `CodeFixService` uses it for fix registration and document-diff records under the `codefix` area.

## API

### Fields

- **`EnvironmentVariable`** (`const string`)  
  The name of the environment variable that selects enabled areas: `"RGA_TRACE"`.

### Methods

- **`bool IsEnabled(string area)`**  
  Returns `true` when `RGA_TRACE` contains `area` (matched case-insensitively, comma-separated), or contains `all` or `*`. The variable is read on each call. Throws `ArgumentException` when `area` is null, empty, or white-space.

- **`void Write(ILogger logger, string area, string messageTemplate, params object?[] args)`**  
  Logs `messageTemplate` at `LogLevel.Information` when `area` is enabled, and does nothing otherwise. The message is prefixed with `[trace:<area>] `, and the `EventId` is set to the area name. Throws `ArgumentNullException` when `logger` is null, and `ArgumentException` when `messageTemplate` is null, empty, or white-space.

## Example usage

```csharp
using RoslynGuardAnalyzer.Utilities;

if (GatedTrace.IsEnabled("codefix"))
{
    // Compute expensive trace values only when they will be written.
}

GatedTrace.Write(logger, "codefix", "Fix registered: {RuleId}", "RG-N001");
```

Set `RGA_TRACE=codefix` (or `RGA_TRACE=all`) in the environment to see the output. See the README section "Enabling CodeFix tracing" for details.
