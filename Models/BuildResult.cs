namespace mcp_dotnet.Models;

public class BuildResult
{
    public bool Success { get; set; }
    public double DurationSeconds { get; set; }
    public string? Project { get; set; }
    public string? Configuration { get; set; }
    public List<BuildError> Errors { get; set; } = new();
    public List<BuildWarning> Warnings { get; set; } = new();
    public CompileStats? CompileStats { get; set; }
}

public class BuildError
{
    public string Code { get; set; } = string.Empty;
    public int Count { get; set; }
    public Dictionary<string, List<int>> Files { get; set; } = new();
    public string? FullMessage { get; set; }
}

public class BuildWarning
{
    public string Code { get; set; } = string.Empty;
    public int Count { get; set; }
    public Dictionary<string, List<int>> Files { get; set; } = new();
    public string? FullMessage { get; set; }
}

public class CompileStats
{
    public int Files { get; set; }
    public int Errors { get; set; }
    public int Warnings { get; set; }
}
