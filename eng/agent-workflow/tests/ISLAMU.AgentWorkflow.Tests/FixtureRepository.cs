using System.Text;
using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow.Tests;

/// <summary>
/// A throwaway repository on disk. Tests write real files and run commands against it through
/// <see cref="Program.Run"/>, capturing stdout and stderr instead of touching the process console.
/// </summary>
internal sealed class FixtureRepository : IDisposable
{
    public FixtureRepository()
    {
        Root = Path.Combine(Path.GetTempPath(), $"agent-workflow-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string LastOut { get; private set; } = string.Empty;

    public string LastError { get; private set; } = string.Empty;

    public DateOnly Today { get; set; } = new(2026, 12, 4);

    public FixtureRepository Write(string repositoryPath, string content)
    {
        string fullPath = Path.Combine(Root, repositoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        return this;
    }

    public string Read(string repositoryPath) => File.ReadAllText(Path.Combine(Root, repositoryPath));

    public bool Exists(string repositoryPath) => File.Exists(Path.Combine(Root, repositoryPath));

    public int Run(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = Program.Run(arguments, new CommandContext(Root, output, error, Today));
        LastOut = output.ToString();
        LastError = error.ToString();
        return exitCode;
    }

    /// <summary>Seeds the minimal enforcement files every registry-aware command reads.</summary>
    public FixtureRepository WithEnforcementBaseline() =>
        Write("eng/enforcement/policy.json", """{ "required_workflow": ".github/workflows/_build-test.yml" }""")
            .Write("eng/enforcement/ci-gates.json", """
                {
                  "gates": [
                    { "id": "required-gate", "workflow": ".github/workflows/_build-test.yml", "required": true },
                    { "id": "optional-gate", "workflow": ".github/workflows/agent-context.yml", "required": true }
                  ]
                }
                """);

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}
