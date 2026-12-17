using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

// A cache hit skips only compilation. Discovery and execution never consume old results.
internal sealed class VerificationBuildPlan(Selection selection, VerificationInputs inputs)
{
    private string Output => Path.GetDirectoryName(selection.Binary)!;
    private string Cache => Path.Combine(".omo", "evidence", "release-" + selection.Assembly + ".sha256");

    internal static string Key(string directory, string profile) =>
        VerificationInputs.Digest(profile + "\0" + VerificationInputs.HashFiles(VerificationInputs.Tree(directory, buildInputs: false)));

    private string Closure(string evaluation)
    {
        string project = Path.GetDirectoryName(selection.Project)!;
        string assets = Path.Combine(project, "obj", "project.assets.json");
        string[] required = [selection.Binary, Path.ChangeExtension(selection.Binary, ".deps.json"),
            Path.ChangeExtension(selection.Binary, ".runtimeconfig.json"), assets];
        if (required.Any(path => !File.Exists(path))) throw new InvalidDataException();
        return Key(Output, JsonSerializer.Serialize(inputs) + evaluation);
    }

    private bool CanReuse(string evaluation)
    {
        try
        {
            var file = new FileInfo(Cache);
            return file.Exists && file.LinkTarget == null && file.Length == 130 &&
                File.ReadAllText(Cache) == evaluation + "\n" + Closure(evaluation) + "\n";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Remember(string evaluation)
    {
        string digest = Closure(evaluation);
        VerificationCommand.Publish(Path.GetDirectoryName(Cache)!, Path.GetFileName(Cache),
            evaluation + "\n" + digest, replace: true);
    }

    internal static bool Matches(string? receipt, string evaluation) =>
        evaluation.Length == 64 && (receipt == "compiled:" + evaluation || receipt == "reused:" + evaluation);

    internal static bool IsCopied(JsonElement item) =>
        item.TryGetProperty("CopyToOutputDirectory", out var copy) &&
        copy.GetString() is not (null or "" or "Never");

    internal bool OutputsMatch(string? receipt, bool reevaluate = false)
    {
        var file = new FileInfo(Cache);
        if (!file.Exists || file.LinkTarget != null || file.Length != 130) return false;
        string? evaluation = reevaluate ? Evaluate() : File.ReadLines(Cache).FirstOrDefault();
        return evaluation is not null && Matches(receipt, evaluation) && CanReuse(evaluation);
    }

    internal string Prepare(VerificationRecovery journal, int step)
    {
        string[] build = ["build", selection.Project, "--configuration", "Release", "-m:1", "-nr:false",
            "--verbosity", "quiet", "-p:RestoreLockedMode=true", "--no-incremental",
            "-p:RestoreSources=" + Path.GetFullPath("vendor/secretkit/feed")];
        var attempt = journal.Begin(step, ["evaluate-or-build", .. build[..^1], "-p:RestoreSources=<local>"]);
        string evaluation = Evaluate(attempt, out string before);
        bool reuse = CanReuse(evaluation);
        int exit = reuse ? 0 : VerificationCommand.Execute("dotnet", build);
        string verdict = exit != 0 ? "build-failed" : inputs != VerificationInputs.Capture() ? "drift" : "passed";
        if (!reuse && verdict == "passed")
        {
            evaluation = Evaluate(null, out string after);
            if (before != after || inputs != VerificationInputs.Capture()) verdict = "drift";
            else Remember(evaluation);
        }
        string action = reuse ? "reused" : "compiled";
        attempt.Complete(verdict, exit, verdict == "passed" ? VerificationInputs.HashFile(selection.Binary) : "",
            action + ":" + evaluation);
        Console.WriteLine($"{selection.Assembly}: {action} ({verdict})");
        return verdict;
    }

    // Evaluate the graph for this configuration, including linked items and imported
    // build logic. Do not retain evaluated XML, paths or arbitrary MSBuild properties.
    private string Evaluate() => Evaluate(null, out _);

    private string Evaluate(VerificationRecovery.Attempt? witness, out string sourceDigest)
    {
        var projects = new Queue<string>();
        projects.Enqueue(Path.GetFullPath(selection.Project));
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.Ordinal);
        var sourceFiles = new HashSet<string>(StringComparer.Ordinal);
        var evaluations = new SortedSet<string>(StringComparer.Ordinal);
        while (projects.TryDequeue(out var project))
        {
            if (!visited.Add(project)) continue;
            if (visited.Count > 16 || !project.StartsWith(Environment.CurrentDirectory + "/", StringComparison.Ordinal)
                || !project.EndsWith(".csproj", StringComparison.Ordinal)) throw new InvalidDataException();
            files.Add(project);
            string directory = Path.GetDirectoryName(project)!;
            string assets = Path.Combine(directory, "obj", "project.assets.json");
            if (File.Exists(assets))
            {
                files.Add(assets);
                AddPackages(assets, files);
            }
            byte[] items = Inspect(project, witness, "-getItem:Compile,EmbeddedResource,ProjectReference,AdditionalFiles,Analyzer,EditorConfigFiles,AssemblyAttribute,None,Content",
                "-getProperty:DefineConstants,LangVersion,Nullable,Optimize,DebugType,PlatformTarget,TargetFramework,RunAnalyzers,RunAnalyzersDuringBuild,EnableNETAnalyzers,AnalysisMode,NoWarn,WarningsAsErrors,TreatWarningsAsErrors,MSBuildVersion,NETCoreSdkVersion,UseSharedCompilation,BuildInParallel");
            witness = null;
            string imports = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Inspect(project, null, "-preprocess")));
            using var json = JsonDocument.Parse(items);
            evaluations.Add(project + "|" + imports + "|" + Metadata(json.RootElement));
            foreach (var group in json.RootElement.GetProperty("Items").EnumerateObject())
                foreach (var item in group.Value.EnumerateArray())
                {
                    if (group.NameEquals("AssemblyAttribute")) continue;
                    bool runtime = group.NameEquals("Content") || group.NameEquals("None");
                    if (runtime && !IsCopied(item)) continue;
                    string path = item.GetProperty("FullPath").GetString() ?? throw new InvalidDataException();
                    if (runtime)
                    {
                        if (!path.StartsWith(Environment.CurrentDirectory + "/", StringComparison.Ordinal) ||
                            Path.GetExtension(path) is not (".json" or ".txt" or ".csv" or ".xml") ||
                            Path.GetFileName(path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) ||
                            path.Contains("/secrets/", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException();
                        sourceFiles.Add(path);
                    }
                    else if (group.NameEquals("ProjectReference")) projects.Enqueue(path);
                    else if (Path.GetExtension(path) is ".cs" or ".resx" or ".dll" or ".editorconfig" or ".globalconfig"
                        || path == Path.GetFullPath("schemas/moderation-capabilities.json"))
                    {
                        if (group.NameEquals("Analyzer")) files.Add(path);
                        else sourceFiles.Add(path);
                    }
                    else throw new InvalidDataException();
                }
        }
        sourceDigest = VerificationInputs.HashFiles(sourceFiles);
        return VerificationInputs.Digest(string.Join('\n', evaluations) + sourceDigest + VerificationInputs.HashFiles(files));
    }

    private static string Metadata(JsonElement evaluation)
    {
        // Reading a source file can change AccessedTime. Bind content and meaningful
        // metadata, never incidental filesystem timestamps.
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("properties");
            evaluation.GetProperty("Properties").WriteTo(writer);
            foreach (var group in evaluation.GetProperty("Items").EnumerateObject())
            {
                writer.WriteStartArray(group.Name);
                foreach (var item in group.Value.EnumerateArray())
                {
                    if ((group.NameEquals("Content") || group.NameEquals("None")) && !IsCopied(item)) continue;
                    writer.WriteStartObject();
                    foreach (var entry in item.EnumerateObject())
                        if (entry.Name is not ("AccessedTime" or "CreatedTime" or "ModifiedTime")) entry.WriteTo(writer);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(buffer.ToArray()));
    }

    private static void AddPackages(string assets, HashSet<string> files)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(assets));
        var root = document.RootElement;
        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(p => p.Name).ToArray();
        foreach (var library in root.GetProperty("targets").GetProperty("net10.0").EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            string package = root.GetProperty("libraries").GetProperty(library.Name).GetProperty("path").GetString()
                ?? throw new InvalidDataException();
            foreach (var group in library.Value.EnumerateObject())
            {
                if (group.Name is not ("compile" or "runtime" or "resource" or "runtimeTargets" or "build" or "native")) continue;
                foreach (var asset in group.Value.EnumerateObject())
                {
                    if (asset.Name.EndsWith("_._", StringComparison.Ordinal)) continue;
                    if (Path.IsPathRooted(package) || Path.IsPathRooted(asset.Name) ||
                        package.Contains("..", StringComparison.Ordinal) || asset.Name.Contains("..", StringComparison.Ordinal))
                        throw new InvalidDataException();
                    string path = folders.Select(folder => Path.Combine(folder, package, asset.Name))
                        .FirstOrDefault(File.Exists) ?? throw new InvalidDataException();
                    files.Add(path);
                }
            }
        }
    }

    private static byte[] Inspect(string project, VerificationRecovery.Attempt? witness, params string[] query)
    {
        using var buffer = new MemoryStream();
        if (VerificationCommand.Execute("dotnet", ["msbuild", project, "-nologo", "-m:1", "-nr:false",
            "-property:Configuration=Release", "-property:TargetFramework=net10.0",
            "-p:RestoreLockedMode=true", "-p:RestoreSources=" + Path.GetFullPath("vendor/secretkit/feed"), .. query], buffer, witness) != 0)
            throw new InvalidDataException();
        return buffer.ToArray();
    }
}
