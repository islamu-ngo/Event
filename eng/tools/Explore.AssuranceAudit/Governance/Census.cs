using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Explore.AssuranceAudit.Governance;

/// <summary>One measured occurrence group: an invariant, a file, a stable code-shape fingerprint and a count.</summary>
public sealed record CensusEntry(string Invariant, string Path, string Fingerprint, int Count);

/// <summary>
/// Measures the ratcheted debt families from C# syntax. Results never contain line numbers, so edits elsewhere in a
/// file cannot change them; only adding or removing the measured shape does. Generated code is excluded. Production
/// families measure <c>src/</c> and test families measure <c>tests/</c>; each counter scopes itself by path.
/// </summary>
public static class Census
{
    /// <summary>The repository roots the census walks; every counter narrows them further with its path predicate.</summary>
    public static IReadOnlyList<string> MeasuredRoots { get; } = ["src", "tests"];

    /// <summary>
    /// The one folder whose tests verify the context factories themselves (lease binding, filter bypass), so they
    /// legitimately construct contexts. A permanent code-level exemption from <c>test-handbuilt-context</c>, not debt.
    /// </summary>
    public const string FactoryContractFolder = "tests/Event.Persistence.IntegrationTests/ContextFactories/";

    /// <summary>Benchmarks measure real elapsed time by design, so the clock families do not apply to them.</summary>
    public const string BenchmarksFolder = "tests/Event.Benchmarks/";

    private const string ContextType = "ExploreDbContext";

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly CensusCounter[] Counters =
    [
        new("INV-ROUTE-001", "route-controller-token", IsController, CountControllerTokenRoutes),
        new("INV-WIRE-001", "envelope-return", IsController, root => CountActionResults(root, IsEnvelope)),
        new("INV-WIRE-001", "bool-return", IsController, root => CountActionResults(root, type => type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.BoolKeyword })),
        new("INV-FAILURE-001", "failurecode-reference", IsController, CountFailureCodeReferences),
        new("INV-LIMIT-001", "literal-policy", IsSource, CountLiteralRateLimitPolicies),
        new("INV-QUERY-001", "mutable-specification-member", IsSource, CountMutableSpecificationMembers),
        new("INV-READ-001", "multi-boolean-call", IsSource, CountMultiBooleanArgumentLists),
        new("INV-READ-002", "positional-record-arity", IsSource, CountBloatedPositionalRecords),
        new("INV-TEST-001", "test-internal-port-substitute", IsTest, root => root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(IsInternalPortSubstitute)),
        new("INV-TEST-001", "test-internal-port-received", IsTest, CountInternalPortReceivedChecks),
        new("INV-TEST-002", "test-handbuilt-context", path => IsTest(path) && !path.StartsWith(FactoryContractFolder, StringComparison.Ordinal), CountHandBuiltContexts),
        new("INV-TEST-002", "test-manual-lease", IsTest, root => CountMemberInvocations(root, "BindTenantLease")),
        new("INV-TEST-002", "test-factory-reimplementation", IsTest, root => CountTypesDerivingFrom(root, IsContextFactoryContract)),
        new("INV-TEST-002", "test-ensure-created", IsTest, root => CountMemberInvocations(root, "EnsureCreated", "EnsureCreatedAsync")),
        new("INV-TEST-003", "test-wall-clock", IsTimedTest, CountWallClockReads),
        new("INV-TEST-003", "test-fixed-sleep", IsTimedTest, CountFixedSleeps),
        new("INV-TEST-003", "test-handrolled-clock", IsTimedTest, root => CountTypesDerivingFrom(root, type => RightmostName(type) == "TimeProvider")),
        new("INV-TEST-004", "test-skip-or-retry", IsTest, root => root.DescendantNodes().OfType<AttributeSyntax>().Count(attribute => AttributeName(attribute) is "Skip" or "Retry")),
    ];

    /// <summary>The ratcheted invariants this census measures, in ordinal order.</summary>
    public static IReadOnlyList<string> Invariants { get; } =
        Counters.Select(counter => counter.Invariant).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The TUnit category that marks a quarantined test; its subjects are owned temporaries.</summary>
    public const string QuarantineCategory = "Quarantine";

    /// <summary>Measures every non-generated C# file under the <see cref="MeasuredRoots"/> of the repository.</summary>
    public static IReadOnlyList<CensusEntry> Measure(string repositoryRoot) => Measure(ReadMeasuredFiles(repositoryRoot));

    /// <summary>
    /// Test files that carry <c>[Category("Quarantine")]</c> on a type or a method, in ordinal order: the subjects the
    /// quarantine ledger must match one to one.
    /// </summary>
    public static IReadOnlyList<string> QuarantinedTestFiles(string repositoryRoot) => QuarantinedTestFiles(ReadMeasuredFiles(repositoryRoot));

    /// <inheritdoc cref="QuarantinedTestFiles(string)"/>
    public static IReadOnlyList<string> QuarantinedTestFiles(IEnumerable<(string Path, string Text)> files) =>
        files
            .Where(file => IsTest(file.Path) && !IsExcludedPath(file.Path) && !IsGeneratedText(file.Text)
                && file.Text.Contains(QuarantineCategory, StringComparison.Ordinal))
            .Where(file => CSharpSyntaxTree.ParseText(file.Text, ParseOptions, file.Path).GetCompilationUnitRoot()
                .DescendantNodes().OfType<AttributeSyntax>()
                .Any(attribute => AttributeName(attribute) == "Category"
                    && FirstStringArgument(attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression) == QuarantineCategory))
            .Select(file => file.Path)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<(string Path, string Text)> ReadMeasuredFiles(string repositoryRoot) =>
        MeasuredRoots
            .Select(root => Path.Combine(repositoryRoot, root))
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            .Select(fullPath => (Path: Path.GetRelativePath(repositoryRoot, fullPath).Replace('\\', '/'), FullPath: fullPath))
            .Where(file => !IsExcludedPath(file.Path))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => (file.Path, File.ReadAllText(file.FullPath)));

    /// <summary>Measures the given in-memory files; paths are repository-relative with forward slashes.</summary>
    public static IReadOnlyList<CensusEntry> Measure(IEnumerable<(string Path, string Text)> files)
    {
        var entries = new List<CensusEntry>();
        foreach ((string path, string text) in files)
        {
            if (IsExcludedPath(path) || IsGeneratedText(text))
            {
                continue;
            }

            CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(text, ParseOptions, path).GetCompilationUnitRoot();
            foreach (CensusCounter counter in Counters.Where(counter => counter.AppliesTo(path)))
            {
                int count = counter.Count(root);
                if (count > 0)
                {
                    entries.Add(new CensusEntry(counter.Invariant, path, counter.Fingerprint, count));
                }
            }
        }

        return entries
            .OrderBy(entry => entry.Invariant, StringComparer.Ordinal)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ThenBy(entry => entry.Fingerprint, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Build output and generated files. A <c>Migrations</c> folder holds generated EF migrations only under
    /// <c>src/</c>; under <c>tests/</c> it holds hand-written migration tests, which are measured.
    /// </summary>
    public static bool IsExcludedPath(string path)
    {
        string[] segments = path.Split('/');
        return segments.Any(segment => segment is "bin" or "obj")
            || (IsSource(path) && segments.Contains("Migrations", StringComparer.Ordinal))
            || path.EndsWith(".g.cs", StringComparison.Ordinal)
            || path.EndsWith(".Designer.cs", StringComparison.Ordinal)
            || path.EndsWith(".generated.cs", StringComparison.Ordinal)
            || path.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal);
    }

    private static bool IsGeneratedText(string text) =>
        text.AsSpan(0, Math.Min(text.Length, 512)).Contains("<auto-generated", StringComparison.Ordinal);

    private static bool IsSource(string path) => path.StartsWith("src/", StringComparison.Ordinal);

    private static bool IsTest(string path) => path.StartsWith("tests/", StringComparison.Ordinal);

    private static bool IsTimedTest(string path) => IsTest(path) && !path.StartsWith(BenchmarksFolder, StringComparison.Ordinal);

    private static bool IsController(string path) =>
        path.StartsWith("src/Explore.API/Controllers/", StringComparison.Ordinal);

    private static int CountControllerTokenRoutes(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<AttributeSyntax>().Count(attribute =>
            AttributeName(attribute) == "Route"
            && FirstStringArgument(attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression) is string template
            && template.Contains("[controller]", StringComparison.Ordinal));

    private static int CountActionResults(CompilationUnitSyntax root, Func<TypeSyntax, bool> isMeasuredPayload) =>
        root.DescendantNodes().OfType<MethodDeclarationSyntax>().Count(method =>
            method.ReturnType.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any(generic =>
                generic.Identifier.Text == "ActionResult"
                && generic.TypeArgumentList.Arguments is [TypeSyntax payload]
                && isMeasuredPayload(payload)));

    private static bool IsEnvelope(TypeSyntax type) => RightmostName(type) == "BaseCommandResponse";

    private static int CountFailureCodeReferences(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<IdentifierNameSyntax>().Count(identifier =>
            identifier.Identifier.Text == "FailureCode"
            && identifier.FirstAncestorOrSelf<UsingDirectiveSyntax>() is null);

    private static int CountLiteralRateLimitPolicies(CompilationUnitSyntax root)
    {
        int attributes = root.DescendantNodes().OfType<AttributeSyntax>().Count(attribute =>
            AttributeName(attribute) == "EnableRateLimiting"
            && FirstStringArgument(attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression) is not null);
        int invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(invocation =>
            invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "RequireRateLimiting" }
            && FirstStringArgument(invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression) is not null);
        return attributes + invocations;
    }

    private static int CountMutableSpecificationMembers(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(type => type.Identifier.Text.EndsWith("QuerySpecification", StringComparison.Ordinal))
            .Sum(type =>
                type.Members.OfType<PropertyDeclarationSyntax>().Count(property =>
                    property.AccessorList?.Accessors.Any(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)) == true)
                + type.Members.OfType<FieldDeclarationSyntax>().Count(field =>
                    !field.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ReadOnlyKeyword) || modifier.IsKind(SyntaxKind.ConstKeyword))));

    private static int CountMultiBooleanArgumentLists(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<ArgumentListSyntax>().Count(arguments =>
            arguments.Arguments.Count(argument =>
                argument.NameColon is null
                && argument.Expression.Kind() is SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression) >= 2);

    private static int CountBloatedPositionalRecords(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<RecordDeclarationSyntax>().Count(record =>
            record.ParameterList is { } parameters
            && (parameters.Parameters.Count >= 5
                || parameters.Parameters.Count(parameter => parameter.Type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.BoolKeyword }) >= 3));

    // ExploreDbContext built outside the production factories: `new ExploreDbContext(...)`, or a target-typed `new(...)`
    // whose declared variable, property or enclosing return type is ExploreDbContext (or a Task of it).
    private static int CountHandBuiltContexts(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>().Count(creation => creation switch
        {
            ObjectCreationExpressionSyntax explicitCreation => RightmostName(explicitCreation.Type) == ContextType,
            ImplicitObjectCreationExpressionSyntax targetTyped => TargetType(targetTyped) is { IsVar: false } target
                && RightmostName(UnwrapAwaitable(target)) == ContextType,
            _ => false,
        });

    private static TypeSyntax? TargetType(ImplicitObjectCreationExpressionSyntax creation) => creation.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } => declaration.Type,
        EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Type,
        ReturnStatementSyntax or ArrowExpressionClauseSyntax => creation.Ancestors().FirstOrDefault(ancestor =>
            ancestor is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or BasePropertyDeclarationSyntax or AnonymousFunctionExpressionSyntax) switch
        {
            MethodDeclarationSyntax method => method.ReturnType,
            LocalFunctionStatementSyntax local => local.ReturnType,
            PropertyDeclarationSyntax property => property.Type,
            _ => null,
        },
        _ => null,
    };

    private static TypeSyntax UnwrapAwaitable(TypeSyntax type) =>
        RightmostGeneric(type) is { Identifier.Text: "Task" or "ValueTask", TypeArgumentList.Arguments: [TypeSyntax result] } ? result : type;

    private static bool IsContextFactoryContract(TypeSyntax type)
    {
        string name = RightmostName(type);
        return (name.StartsWith('I') && name.EndsWith("ExploreDbContextFactory", StringComparison.Ordinal))
            || (name == "IDbContextFactory"
                && RightmostGeneric(type) is { TypeArgumentList.Arguments: [TypeSyntax context] }
                && RightmostName(context) == ContextType);
    }

    // Classes, records and structs (not interfaces) whose base list names a measured base type.
    private static int CountTypesDerivingFrom(CompilationUnitSyntax root, Func<TypeSyntax, bool> isMeasuredBase) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>().Count(type =>
            type is not InterfaceDeclarationSyntax
            && type.BaseList?.Types.Any(baseType => isMeasuredBase(baseType.Type)) == true);

    // `receiver.Name(...)` and `receiver?.Name(...)` invocations of one of the given member names.
    private static int CountMemberInvocations(CompilationUnitSyntax root, params string[] names) =>
        root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(invocation =>
            InvokedMemberName(invocation) is string name && names.Contains(name, StringComparer.Ordinal));

    private static string? InvokedMemberName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
        _ => null,
    };

    // NSubstitute's Substitute.For<T>() where T is one of the application's own ports: repositories, handlers, the
    // unit of work and context factories. Boundary ports (mail, HTTP, clocks, secrets) are not measured.
    private static bool IsInternalPortSubstitute(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax
        {
            Name: GenericNameSyntax { Identifier.Text: "For" } method,
            Expression: IdentifierNameSyntax { Identifier.Text: "Substitute" } or MemberAccessExpressionSyntax { Name.Identifier.Text: "Substitute" },
        }
        && method.TypeArgumentList.Arguments.Any(argument => IsInternalPort(RightmostName(argument)));

    private static bool IsInternalPort(string name) =>
        name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])
        && (name == "IUnitOfWork"
            || name.EndsWith("Repository", StringComparison.Ordinal)
            || name.EndsWith("Handler", StringComparison.Ordinal)
            || name.EndsWith("DbContextFactory", StringComparison.Ordinal));

    // Received/DidNotReceive checks whose receiver is a local, field or property initialised (or assigned) from an
    // internal-port substitute in the same file: assertions that mirror the mock instead of observing behaviour.
    private static int CountInternalPortReceivedChecks(CompilationUnitSyntax root)
    {
        var substitutes = new HashSet<string>(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            string? name = node switch
            {
                VariableDeclaratorSyntax { Initializer.Value: InvocationExpressionSyntax value } declarator when IsInternalPortSubstitute(value) => declarator.Identifier.Text,
                PropertyDeclarationSyntax { Initializer.Value: InvocationExpressionSyntax value } property when IsInternalPortSubstitute(value) => property.Identifier.Text,
                AssignmentExpressionSyntax { Right: InvocationExpressionSyntax value } assignment when IsInternalPortSubstitute(value) => ReceiverName(assignment.Left),
                _ => null,
            };
            if (name is not null)
            {
                substitutes.Add(name);
            }
        }

        return substitutes.Count == 0 ? 0 : root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(invocation =>
            invocation.Expression is MemberAccessExpressionSyntax
            {
                Name.Identifier.Text: "Received" or "DidNotReceive" or "ReceivedWithAnyArgs" or "DidNotReceiveWithAnyArgs",
            } access
            && ReceiverName(access.Expression) is string receiver
            && substitutes.Contains(receiver));
    }

    private static int CountWallClockReads(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Count(access =>
            (access.Name.Identifier.Text is "Now" or "UtcNow" && ReceiverName(access.Expression) is "DateTime" or "DateTimeOffset")
            || (access.Name.Identifier.Text == "System" && ReceiverName(access.Expression) == "TimeProvider"));

    private static int CountFixedSleeps(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(invocation =>
            invocation.Expression is MemberAccessExpressionSyntax access
            && ((access.Name.Identifier.Text == "Delay" && ReceiverName(access.Expression) == "Task")
                || (access.Name.Identifier.Text == "Sleep" && ReceiverName(access.Expression) == "Thread")));

    // `name`, `this.name` and `Namespace.Type` resolve to their rightmost identifier; anything else has no name.
    private static string? ReceiverName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.Text,
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        _ => null,
    };

    private static GenericNameSyntax? RightmostGeneric(TypeSyntax type) => type switch
    {
        GenericNameSyntax generic => generic,
        QualifiedNameSyntax { Right: GenericNameSyntax generic } => generic,
        AliasQualifiedNameSyntax { Name: GenericNameSyntax generic } => generic,
        NullableTypeSyntax nullable => RightmostGeneric(nullable.ElementType),
        _ => null,
    };

    private static string AttributeName(AttributeSyntax attribute)
    {
        string name = RightmostName(attribute.Name);
        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^"Attribute".Length] : name;
    }

    private static string RightmostName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => RightmostName(qualified.Right),
        AliasQualifiedNameSyntax alias => RightmostName(alias.Name),
        GenericNameSyntax generic => generic.Identifier.Text,
        IdentifierNameSyntax identifier => identifier.Identifier.Text,
        NullableTypeSyntax nullable => RightmostName(nullable.ElementType),
        _ => type.ToString(),
    };

    private static string? FirstStringArgument(ExpressionSyntax? expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;

    private sealed record CensusCounter(string Invariant, string Fingerprint, Func<string, bool> AppliesTo, Func<CompilationUnitSyntax, int> Count);
}
