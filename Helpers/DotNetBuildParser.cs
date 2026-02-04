using System.Diagnostics;
using System.Text.RegularExpressions;
using mcp_dotnet.Models;
using ToonFormat;

namespace mcp_dotnet.Helpers;

public class DotNetBuildParser
{
    public async Task<string> BuildAndParseAsync(
        string? projectPath = null,
        string? configuration = null,
        string? framework = null,
        string? outputDir = null,
        bool noRestore = false,
        string? verbosity = null,
        bool noDependencies = false,
        bool errorsOnly = false,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        var args = BuildArguments(
            projectPath, configuration, framework, outputDir,
            noRestore, verbosity, noDependencies);

        var (stdout, stderr, exitCode) = await RunDotnetBuildAsync(args, cancellationToken);

        stopwatch.Stop();

        var result = ParseBuildOutput(stdout, stderr, projectPath, exitCode, stopwatch.Elapsed.TotalSeconds);

        return SerializeToToon(result, errorsOnly);
    }

    private static string BuildArguments(
        string? projectPath,
        string? configuration,
        string? framework,
        string? outputDir,
        bool noRestore,
        string? verbosity,
        bool noDependencies)
    {
        var args = new List<string>();

        if (!string.IsNullOrEmpty(projectPath))
        {
            args.Add(projectPath);
        }

        if (!string.IsNullOrEmpty(configuration))
        {
            args.Add($"--configuration {configuration}");
        }

        if (!string.IsNullOrEmpty(framework))
        {
            args.Add($"--framework {framework}");
        }

        if (!string.IsNullOrEmpty(outputDir))
        {
            args.Add($"--output {outputDir}");
        }

        if (noRestore)
        {
            args.Add("--no-restore");
        }

        if (!string.IsNullOrEmpty(verbosity))
        {
            args.Add($"--verbosity {verbosity}");
        }

        if (noDependencies)
        {
            args.Add("--no-dependencies");
        }

        return string.Join(" ", args);
    }

    private static async Task<(string stdout, string stderr, int exitCode)> RunDotnetBuildAsync(
        string arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"build {arguments}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        if (process == null)
        {
            throw new InvalidOperationException("Failed to start dotnet build process");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await Task.WhenAll(stdoutTask, stderrTask);

        await process.WaitForExitAsync(cancellationToken);

        return (await stdoutTask, await stderrTask, process.ExitCode);
    }

    private static BuildResult ParseBuildOutput(
        string stdout,
        string stderr,
        string? projectPath,
        int exitCode,
        double duration)
    {
        var result = new BuildResult
        {
            Success = exitCode == 0,
            DurationSeconds = duration
        };

        if (!string.IsNullOrEmpty(projectPath))
        {
            result.Project = Path.GetFileName(projectPath);
        }

        var baseDirectory = GetBaseDirectory(projectPath);

        ParseOutputLines(stdout, result, baseDirectory);
        ParseOutputLines(stderr, result, baseDirectory, appendToResult: true);

        ExtractStats(stdout, result);

        return result;
    }

    private static string GetBaseDirectory(string? projectPath)
    {
        if (string.IsNullOrEmpty(projectPath))
        {
            return Directory.GetCurrentDirectory();
        }

        var fullPath = Path.GetFullPath(projectPath);
        if (File.Exists(fullPath))
        {
            return Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
        }

        return fullPath;
    }

    private static void ParseOutputLines(string output, BuildResult result, string baseDirectory, bool appendToResult = false)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var errorMessages = appendToResult
            ? result.Errors.ToDictionary(e => e.Code, e => e)
            : new Dictionary<string, BuildError>();
        var warningMessages = appendToResult
            ? result.Warnings.ToDictionary(w => w.Code, w => w)
            : new Dictionary<string, BuildWarning>();

        foreach (var line in lines)
        {
            ParseErrorLine(line, errorMessages, baseDirectory);
            ParseWarningLine(line, warningMessages, baseDirectory);
        }

        result.Errors = errorMessages.Values.ToList();
        result.Warnings = warningMessages.Values.ToList();
    }

    private static void ParseErrorLine(string line, Dictionary<string, BuildError> errors, string baseDirectory)
    {
        var match = Regex.Match(line, @"^([^:]+)\((\d+),\d+\): error (CS\d+): (.+?)(?:\s*\[.*?\])?$");
        if (!match.Success)
        {
            match = Regex.Match(line, @"^([^:]+):\s*error (CS\d+): (.+?)(?:\s*\[.*?\])?$");
        }

        if (!match.Success) return;

        var filePath = match.Groups[1].Value.Trim();
        var errorLineStr = match.Groups[2].Success ? match.Groups[2].Value : "0";
        var errorCode = match.Groups[3].Value;
        var errorMessage = match.Groups[4].Value.Trim();

        var relativePath = MakeRelativePath(baseDirectory, filePath);

        if (!errors.TryGetValue(errorCode, out var error))
        {
            error = new BuildError
            {
                Code = errorCode,
                Count = 0,
                Files = new Dictionary<string, List<int>>(),
                FullMessage = errorMessage
            };
            errors[errorCode] = error;
        }

        if (!error.Files.TryGetValue(relativePath, out var lines))
        {
            lines = new List<int>();
            error.Files[relativePath] = lines;
        }

        var errorLine = int.Parse(errorLineStr);
        if (!lines.Contains(errorLine))
        {
            lines.Add(errorLine);
            lines.Sort();
            error.Count++;
        }
    }

    private static void ParseWarningLine(string line, Dictionary<string, BuildWarning> warnings, string baseDirectory)
    {
        var match = Regex.Match(line, @"^([^:]+)\((\d+),\d+\): warning (CS\d+): (.+?)(?:\s*\[.*?\])?$");
        if (!match.Success)
        {
            match = Regex.Match(line, @"^([^:]+):\s*warning (CS\d+): (.+?)(?:\s*\[.*?\])?$");
        }

        if (!match.Success) return;

        var filePath = match.Groups[1].Value.Trim();
        var warningLineStr = match.Groups[2].Success ? match.Groups[2].Value : "0";
        var warningCode = match.Groups[3].Value;
        var warningMessage = match.Groups[4].Value.Trim();

        var relativePath = MakeRelativePath(baseDirectory, filePath);

        if (!warnings.TryGetValue(warningCode, out var warning))
        {
            warning = new BuildWarning
            {
                Code = warningCode,
                Count = 0,
                Files = new Dictionary<string, List<int>>(),
                FullMessage = warningMessage
            };
            warnings[warningCode] = warning;
        }

        if (!warning.Files.TryGetValue(relativePath, out var lines))
        {
            lines = new List<int>();
            warning.Files[relativePath] = lines;
        }

        var warningLine = int.Parse(warningLineStr);
        if (!lines.Contains(warningLine))
        {
            lines.Add(warningLine);
            lines.Sort();
            warning.Count++;
        }
    }

    private static void ExtractStats(string output, BuildResult result)
    {
        var filesMatch = Regex.Match(output, @"(\d+)\s*Error\(s\)");
        var errorsMatch = Regex.Match(output, @"(\d+)\s*Error\(s\)");
        var warningsMatch = Regex.Match(output, @"(\d+)\s*Warning\(s\)");

        var configurationMatch = Regex.Match(output, @"Build (STARTED|FAILED|SUCCEEDED)\s*--\s*(\S+)");

        if (configurationMatch.Success)
        {
            result.Configuration = configurationMatch.Groups[2].Value;
        }

        var fileCountMatch = Regex.Match(output, @"(\d+)\s+File\(s\)");
        if (fileCountMatch.Success && int.TryParse(fileCountMatch.Groups[1].Value, out var fileCount))
        {
            result.CompileStats = new CompileStats
            {
                Files = fileCount,
                Errors = result.Errors.Sum(e => e.Count),
                Warnings = result.Warnings.Sum(w => w.Count)
            };
        }
    }

    private static string FormatFiles(Dictionary<string, List<int>> files)
    {
        var formattedFiles = new List<string>();
        foreach (var (file, lines) in files.OrderBy(x => x.Key))
        {
            formattedFiles.Add($"{file}:{string.Join(",", lines)}");
        }
        return string.Join(";", formattedFiles);
    }

    private static string MakeRelativePath(string fromPath, string toPath)
    {
        if (string.IsNullOrEmpty(toPath)) return string.Empty;

        try
        {
            var fromUri = new Uri(fromPath.EndsWith(Path.DirectorySeparatorChar) ? fromPath : fromPath + Path.DirectorySeparatorChar);
            var toUri = new Uri(toPath);

            if (fromUri.Scheme != toUri.Scheme) return toPath;

            var relativeUri = fromUri.MakeRelativeUri(toUri);
            var relativePath = Uri.UnescapeDataString(relativeUri.ToString());

            return relativePath.Replace('/', Path.DirectorySeparatorChar);
        }
        catch
        {
            return toPath;
        }
    }

    private static string SerializeToToon(BuildResult result, bool errorsOnly)
    {
        var options = new EncodeOptions
        {
            Delimiter = '\t',
            Indent = 2
        };

        if (errorsOnly)
        {
            var errorsOnlyResult = new
            {
                buildResult = new
                {
                    success = result.Success,
                    errors = result.Errors.Select(e => new
                    {
                        code = e.Code,
                        count = e.Count,
                        files = FormatFiles(e.Files),
                        message = e.FullMessage
                    }).ToList()
                }
            };

            return Toon.Encode(errorsOnlyResult, options);
        }

        var fullResult = new
        {
            buildResult = new
            {
                success = result.Success,
                configuration = result.Configuration,
                errors = result.Errors.Select(e => new
                {
                    code = e.Code,
                    count = e.Count,
                    files = FormatFiles(e.Files),
                    message = e.FullMessage
                }).ToList(),
                warnings = result.Warnings.Select(w => new
                {
                    code = w.Code,
                    count = w.Count,
                    files = FormatFiles(w.Files),
                    message = w.FullMessage
                }).ToList(),
                compileStats = result.CompileStats != null ? new
                {
                    files = result.CompileStats.Files,
                    errors = result.CompileStats.Errors,
                    warnings = result.CompileStats.Warnings
                } : null
            }
        };

        return Toon.Encode(fullResult, options);
    }
}
