using System.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ISLAMU.AgentWorkflow.Commands;

/// <summary>Validates that the intent registry is one strict UTF-8 YAML document of bounded size.</summary>
public sealed class ValidateIntentsCommand : IGovernanceCommand
{
    private const int MaximumYamlBytes = 4 * 1024 * 1024;

    public string Name => "validate-intents";

    public string Usage => "validate-intents <intents.yaml>";

    public int Execute(CommandContext context, IReadOnlyList<string> arguments)
    {
        if (arguments is not [string path])
        {
            return context.UsageError(Usage);
        }

        try
        {
            using var stream = new FileStream(context.Resolve(path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaximumYamlBytes)
            {
                return Invalid(context, path, "file is empty or larger than 4 MiB");
            }

            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
            var yaml = new YamlStream();
            yaml.Load(reader);
            return yaml.Documents.Count == 1
                ? context.Report([], "intents_yaml_valid")
                : Invalid(context, path, "expected exactly one YAML document");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or YamlException or DecoderFallbackException)
        {
            return Invalid(context, path, exception.GetType().Name);
        }
    }

    private static int Invalid(CommandContext context, string path, string message) =>
        context.Report([new Finding("invalid_intents_yaml", path, message)], "intents_yaml_valid");
}
