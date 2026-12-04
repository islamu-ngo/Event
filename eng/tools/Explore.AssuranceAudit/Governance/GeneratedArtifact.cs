namespace Explore.AssuranceAudit.Governance;

/// <summary>Shared shape of generated governance Markdown views.</summary>
public static class GeneratedArtifact
{
    /// <summary>The one command that regenerates every governance view and twin.</summary>
    public const string RegenerateCommand = "dotnet run eng/tools/render-governance.cs";

    /// <summary>The standard header every generated Markdown view starts with.</summary>
    public static string MarkdownHeader(string docType, string owner, string source, string title) =>
        $"""
        ---
        doc_type: {docType}
        owner: {owner}
        source_of_truth: {source}
        generated: true
        ---

        <!-- GENERATED FILE. Do not edit. Source: {source}. Regenerate: {RegenerateCommand} -->

        # {title}

        """;

    /// <summary>Escapes a value for a single Markdown table cell.</summary>
    public static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
}
