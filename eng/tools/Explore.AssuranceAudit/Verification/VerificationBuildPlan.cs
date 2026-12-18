using System.Text.Json;

namespace Explore.AssuranceAudit.Verification;

// A cache hit skips only compilation. Discovery and execution never consume old results.
internal sealed class BuildReceipt(string binary, string assets, string cache, string profile)
{
    private string Closure(string evaluation)
    {
        string[] required = [binary, Path.ChangeExtension(binary, ".deps.json"),
            Path.ChangeExtension(binary, ".runtimeconfig.json"), assets];
        if (required.Any(path => !File.Exists(path))) throw new InvalidDataException();
        var outputs = VerificationInputs.Tree(Path.GetDirectoryName(binary)!, buildInputs: false);
        return VerificationInputs.Digest(profile + evaluation + "\0" + VerificationInputs.HashFiles(outputs));
    }

    internal bool CanReuse(string evaluation)
    {
        try
        {
            var file = new FileInfo(cache);
            return file.Exists && file.LinkTarget == null && file.Length == 130 &&
                File.ReadAllText(cache) == evaluation + "\n" + Closure(evaluation) + "\n";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal bool TryRemember(string before, string after)
    {
        if (before != after || before.Length != 64) return false;
        VerificationCommand.Publish(Path.GetDirectoryName(cache)!, Path.GetFileName(cache),
            before + "\n" + Closure(before), replace: true);
        return true;
    }

    internal bool Confirms(string? receipt, string? evaluation)
    {
        var file = new FileInfo(cache);
        if (!file.Exists || file.LinkTarget != null || file.Length != 130) return false;
        evaluation ??= File.ReadLines(cache).FirstOrDefault();
        return evaluation is { Length: 64 } && (receipt == "compiled:" + evaluation || receipt == "reused:" + evaluation)
            && CanReuse(evaluation);
    }
}

internal sealed class VerificationBuildPlan(Selection selection, VerificationInputs inputs)
{
    private readonly BuildReceipt _receipt = new(selection.Binary,
        Path.Combine(Path.GetDirectoryName(selection.Project)!, "obj", "project.assets.json"),
        Path.Combine(".omo", "evidence", "release-" + selection.Assembly + ".sha256"), JsonSerializer.Serialize(inputs));

    internal static bool IsCopied(JsonElement item) =>
        item.TryGetProperty("CopyToOutputDirectory", out var copy) &&
        copy.GetString() is not (null or "" or "Never");

    internal bool OutputsMatch(string? receipt, bool reevaluate = false) =>
        _receipt.Confirms(receipt, reevaluate ? Evaluate() : null);

    internal string Prepare(VerificationRecovery journal, int step)
    {
        string[] common = [selection.Project, "-p:Configuration=Release", "-m:1", "-nr:false",
            "--verbosity", "quiet", "-p:RestoreLockedMode=true",
            "-p:RestoreSources=" + Path.GetFullPath("vendor/secretkit/feed")];
        var attempt = journal.Begin(step, ["restore-evaluate-or-build", .. common[..^1], "-p:RestoreSources=<local>",
            "--no-restore", "--no-incremental"]);
        int exit = VerificationCommand.Execute("dotnet", ["restore", .. common], attempt: attempt);
        if (exit != 0)
        {
            attempt.Complete("build-failed", exit, "");
            return "build-failed";
        }
        string evaluation = Evaluate();
        bool reuse = _receipt.CanReuse(evaluation);
        if (!reuse)
            exit = VerificationCommand.Execute("dotnet", ["build", .. common, "--no-restore", "--no-incremental"]);
        string verdict = exit == 0 ? Settle(evaluation, reuse) : "build-failed";
        string action = reuse ? "reused" : "compiled";
        attempt.Complete(verdict, exit, verdict == "passed" ? VerificationInputs.HashFile(selection.Binary) : "",
            action + ":" + evaluation);
        Console.WriteLine($"{selection.Assembly}: {action} ({verdict})");
        return verdict;
    }

    private string Settle(string evaluation, bool reuse)
    {
        string after = reuse ? evaluation : Evaluate();
        if (inputs != VerificationInputs.Capture()) return "drift";
        return reuse || _receipt.TryRemember(evaluation, after) ? "passed" : "drift";
    }

    // Evaluate the graph for this configuration, including linked items and imported
    // build logic. Do not retain evaluated XML, paths or arbitrary MSBuild properties.
    private string Evaluate()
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
            byte[] items = Inspect(project, "-getItem:Compile,EmbeddedResource,ProjectReference,AdditionalFiles,Analyzer,EditorConfigFiles,AssemblyAttribute,None,Content",
                "-getProperty:DefineConstants,LangVersion,Nullable,Optimize,DebugType,PlatformTarget,TargetFramework,RunAnalyzers,RunAnalyzersDuringBuild,EnableNETAnalyzers,AnalysisMode,NoWarn,WarningsAsErrors,TreatWarningsAsErrors,MSBuildVersion,NETCoreSdkVersion,UseSharedCompilation,BuildInParallel");
            string imports = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Inspect(project, "-preprocess")));
            using var json = JsonDocument.Parse(items);
            evaluations.Add(project + "|" + imports + "|" + Metadata(json.RootElement));
            CollectItems(json.RootElement.GetProperty("Items"), projects, files, sourceFiles);
        }
        string sourceDigest = VerificationInputs.HashFiles(sourceFiles);
        return VerificationInputs.Digest(string.Join('\n', evaluations) + sourceDigest + VerificationInputs.HashFiles(files));
    }

    private static void CollectItems(JsonElement items, Queue<string> projects,
        HashSet<string> files, HashSet<string> sourceFiles)
    {
        foreach (var group in items.EnumerateObject())
        {
            if (group.NameEquals("AssemblyAttribute")) continue;
            foreach (var item in group.Value.EnumerateArray().Where(item => IsTracked(group, item)))
            {
                string path = item.GetProperty("FullPath").GetString() ?? throw new InvalidDataException();
                if (group.NameEquals("ProjectReference")) projects.Enqueue(path);
                else AddFile(group.Name, path, files, sourceFiles);
            }
        }
    }

    private static bool IsTracked(JsonProperty group, JsonElement item) =>
        group.Name is not ("Content" or "None") || IsCopied(item);

    private static void AddFile(string kind, string path, HashSet<string> files, HashSet<string> sourceFiles)
    {
        if (kind is "Content" or "None")
        {
            if (!path.StartsWith(Environment.CurrentDirectory + "/", StringComparison.Ordinal) ||
                Path.GetExtension(path) is not (".json" or ".txt" or ".csv" or ".xml") ||
                Path.GetFileName(path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/secrets/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
        }
        else if (Path.GetExtension(path) is not (".cs" or ".resx" or ".dll" or ".editorconfig" or ".globalconfig")
            && path != Path.GetFullPath("schemas/moderation-capabilities.json")) throw new InvalidDataException();
        (kind == "Analyzer" ? files : sourceFiles).Add(path);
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
                foreach (var item in group.Value.EnumerateArray().Where(item => IsTracked(group, item)))
                {
                    writer.WriteStartObject();
                    foreach (var entry in item.EnumerateObject().Where(entry =>
                        entry.Name is not ("AccessedTime" or "CreatedTime" or "ModifiedTime"))) entry.WriteTo(writer);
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
            var assetsForTarget = library.Value.EnumerateObject()
                .Where(group => group.Name is "compile" or "runtime" or "resource" or "runtimeTargets" or "build" or "native")
                .SelectMany(group => group.Value.EnumerateObject())
                .Select(asset => asset.Name)
                .Where(name => !name.EndsWith("_._", StringComparison.Ordinal));
            foreach (string asset in assetsForTarget) files.Add(ResolveAsset(folders, package, asset));
        }
    }

    private static string ResolveAsset(string[] folders, string package, string asset)
    {
        if (Path.IsPathRooted(package) || Path.IsPathRooted(asset) ||
            package.Contains("..", StringComparison.Ordinal) || asset.Contains("..", StringComparison.Ordinal))
            throw new InvalidDataException();
        return folders.Select(folder => Path.Combine(folder, package, asset))
            .FirstOrDefault(File.Exists) ?? throw new InvalidDataException();
    }

    private static byte[] Inspect(string project, params string[] query)
    {
        using var buffer = new MemoryStream();
        if (VerificationCommand.Execute("dotnet", ["msbuild", project, "-nologo", "-m:1", "-nr:false",
            "-property:Configuration=Release", "-property:TargetFramework=net10.0",
            "-p:RestoreLockedMode=true", "-p:RestoreSources=" + Path.GetFullPath("vendor/secretkit/feed"), .. query], buffer) != 0)
            throw new InvalidDataException();
        return buffer.ToArray();
    }
}
