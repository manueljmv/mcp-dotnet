using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using mcp_dotnet.Helpers;
using System.ComponentModel;

namespace mcp_dotnet.Tools;

[McpServerToolType]
public class DotNetBuildTool
{
    private readonly ILogger<DotNetBuildTool> _logger;
    private readonly DotNetBuildParser _parser;

    public DotNetBuildTool(ILogger<DotNetBuildTool> logger)
    {
        _logger = logger;
        _parser = new DotNetBuildParser();
    }

    [McpServerTool]
    [Description("Build a .NET project using 'dotnet build' and return results in TOON format")]
    public async Task<string> Build(
        [Description("Path to the project or solution file")] string? projectPath = null,
        [Description("Build configuration (Debug or Release)")] string? configuration = null,
        [Description("Target framework to build for")] string? framework = null,
        [Description("Output directory for build artifacts")] string? outputDir = null,
        [Description("Skip project restore before building")] bool noRestore = false,
        [Description("MSBuild verbosity level (quiet, minimal, normal, detailed, diagnostic)")] string? verbosity = null,
        [Description("Do not build project-to-project references")] bool noDependencies = false,
        [Description("Return only errors, no warnings or additional information")] bool errorsOnly = true,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Building project: {ProjectPath}", projectPath ?? "current directory");

        try
        {
            var result = await _parser.BuildAndParseAsync(
                projectPath,
                configuration,
                framework,
                outputDir,
                noRestore,
                verbosity,
                noDependencies,
                errorsOnly,
                cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error building project");
            throw;
        }
    }
}
