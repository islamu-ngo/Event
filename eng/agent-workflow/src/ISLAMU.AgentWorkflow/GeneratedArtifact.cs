using ISLAMU.AgentWorkflow.Commands;

namespace ISLAMU.AgentWorkflow;

/// <summary>
/// Writes a generated governance artifact, or in check mode proves the committed file already equals the rendered
/// bytes. Output is UTF-8 without BOM with LF endings, so the same input renders identically on every platform.
/// </summary>
public static class GeneratedArtifact
{
    public const string CheckFlag = "--check";

    public static int WriteOrCheck(CommandContext context, string repositoryPath, string content, bool check, string regenerateCommand)
    {
        string normalized = content.ReplaceLineEndings("\n");
        string fullPath = context.Resolve(repositoryPath);
        if (check)
        {
            string? committed = File.Exists(fullPath) ? File.ReadAllText(fullPath, CommandContext.Utf8NoBom) : null;
            return string.Equals(committed, normalized, StringComparison.Ordinal)
                ? context.Report([], $"generated_current: {repositoryPath}")
                : context.Report([new Finding("generated_stale", repositoryPath,
                    $"generated file is missing or was edited by hand; edit its source and run: {regenerateCommand}")], string.Empty);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, normalized, CommandContext.Utf8NoBom);
        context.Out.WriteLine($"generated: {repositoryPath}");
        return ExitCodes.Success;
    }

    /// <summary>The standard header every generated Markdown view starts with.</summary>
    public static string MarkdownHeader(string docType, string owner, string source, string regenerateCommand, string title) =>
        $"""
        ---
        doc_type: {docType}
        owner: {owner}
        source_of_truth: {source}
        generated: true
        ---

        <!-- GENERATED FILE. Do not edit. Source: {source}. Regenerate: {regenerateCommand} -->

        # {title}

        """;

    /// <summary>Escapes a value for a single Markdown table cell.</summary>
    public static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
}
