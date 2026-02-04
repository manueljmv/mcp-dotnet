# MCP .NET Build Server

A Model Context Protocol (MCP) server for building .NET projects using `dotnet build` with TOON-formatted output optimized for LLM consumption.

## Features

- Build .NET projects and solutions via MCP protocol
- Compact TOON format output optimized for LLM token efficiency
- Automatic error deduplication and aggregation
- Relative file paths for concise output
- Tabular format for multiple errors in same file
- Support for all `dotnet build` parameters

## Installation

### Requirements

- .NET 9.0 or later
- NuGet packages:
  - `ModelContextProtocol` 0.2.0-preview.1
  - `Microsoft.Extensions.Hosting` 9.0.0
  - `Microsoft.Extensions.Http` 9.0.0
  - `System.Text.Json` 10.0.1
  - `Toon.DotNet` 1.6.1

### Build

```bash
dotnet build
```

### Run as MCP Server

```bash
dotnet run
```

The server uses stdio transport for MCP communication.

## Tool: `Build`

Builds a .NET project or solution and returns results in TOON format.

### Parameters

| Parameter | Type | Default | Description |
|-----------|------|----------|-------------|
| `projectPath` | string? | null | Path to the project or solution file. If null, uses current directory. |
| `configuration` | string? | null | Build configuration (e.g., "Debug", "Release") |
| `framework` | string? | null | Target framework to build for |
| `outputDir` | string? | null | Output directory for build artifacts |
| `noRestore` | bool | false | Skip project restore before building |
| `verbosity` | string? | null | MSBuild verbosity level: quiet, minimal, normal, detailed, diagnostic |
| `noDependencies` | bool | false | Do not build project-to-project references |
| **`errorsOnly`** | bool | **true** | Return only errors, no warnings or additional information |

## Output Format

### Error-Only Mode (default)

Returns a compact result with only error information:

```toon
buildResult:
  success: false
  errors[1	]{code,count,files,message}:
    CS0246	2	"Member.cs:4,7;Program.cs:3,4;Utils.cs:4,7,10"	The type or namespace name 'UndefinedType' could not be found (are you missing a using directive or an assembly reference?)
```

### Full Mode (`errorsOnly=false`)

Includes errors, warnings, and compile statistics:

```toon
buildResult:
  success: false
  configuration: Release
  errors[1	]{code,count,files,message}:
    CS0246	2	"Member.cs:4,7;Program.cs:3,4"	The type or namespace name 'UndefinedType' could not be found (are you missing a using directive or an assembly reference?)
  warnings[2	]{code,count,files,message}:
    CS0167	3	"Utils.cs:5,10,15"	The private field 'unusedField' is never used
    CS0219	1	"Member.cs:20"	The variable 'x' is assigned but its value is never used
  compileStats:
    files: 15
    errors: 2
    warnings: 3
```

## File Format Specification

The `files` field uses a compact format for grouping errors by file:

```
<filename>:<line1>,<line2>,<line3>;<filename2>:<line1>,<line2>
```

- `:` separates filename from line numbers
- `,` separates line numbers for the same file
- `;` separates different files

### Example

```
"Member.cs:4,7,23;Program.cs:3,10;Utils.cs:5,8,12"
```

This represents:
- `Member.cs`: lines 4, 7, 23
- `Program.cs`: lines 3, 10
- `Utils.cs`: lines 5, 8, 12

## Project Structure

```
mcp-dotnet/
├── Models/
│   └── BuildResult.cs          # Data models for build results
├── Helpers/
│   └── DotNetBuildParser.cs    # Parser and TOON serializer
├── Tools/
│   └── DotNetBuildTool.cs      # MCP tool implementation
├── Program.cs                   # Server initialization
└── mcp-dotnet.csproj           # Project configuration
```

## Usage Examples

### Build current directory (errors only - default)

```json
{
  "name": "build",
  "arguments": {}
}
```

### Build specific project with full output

```json
{
  "name": "build",
  "arguments": {
    "projectPath": "/path/to/project.csproj",
    "configuration": "Release",
    "errorsOnly": false
  }
}
```

### Build with custom verbosity

```json
{
  "name": "build",
  "arguments": {
    "projectPath": "/path/to/solution.sln",
    "verbosity": "detailed"
  }
}
```

## TOON Format Benefits

TOON (Token-Oriented Object Notation) provides:

- **~60% fewer tokens** compared to JSON for uniform data structures
- **Tabular format** for arrays of objects with identical fields
- **Human-readable** syntax similar to YAML but more compact
- **LLM-optimized** with explicit array lengths and field headers

## Error Deduplication

The server automatically deduplicates error messages:

1. **Same error, different locations**: Groups by error code, shows message once
2. **Same error, same file, multiple lines**: Aggregates line numbers per file
3. **Relative paths**: All paths are relative to project root

Example of deduplication:

```
Before: Program.cs:3,Program.cs:5,Member.cs:4,Member.cs:7
After:  "Member.cs:4,7;Program.cs:3,5"
```

## License

MIT License
