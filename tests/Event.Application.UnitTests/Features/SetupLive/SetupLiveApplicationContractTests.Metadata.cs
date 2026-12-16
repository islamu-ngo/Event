namespace Event.Application.UnitTests.Features.SetupLive;

using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Explore.Application.Contracts.Secrets;

public sealed partial class SetupLiveApplicationContractTests
{
    private static void AssertAssemblyModuleBaseline()
    {
        CustomAttributeData[] assemblyAttributes =
            ApplicationAssembly.CustomAttributes.ToArray();
        RequireContract(
            assemblyAttributes.Length == 19,
            $"invalid-setup-live-application-assembly-attribute-count:expected=19;actual={assemblyAttributes.Length}");
        CustomAttributeData[] friends = assemblyAttributes
            .Where(attribute => attribute.AttributeType == typeof(InternalsVisibleToAttribute))
            .ToArray();
        RequireContract(friends.Length == 6, "invalid-setup-live-application-friend-count");
        foreach (string friend in new[]
        {
            "Explore.Infrastructure", "Explore.Persistence", "Event.Application.UnitTests",
            "Event.Architecture.Tests", "Event.API.IntegrationTests", "Explore.API"
        })
        {
            AssertExactManifestAttribute(
                friends.Where(attribute => attribute.ConstructorArguments.Count == 1
                    && Equals(attribute.ConstructorArguments[0].Value, friend)),
                typeof(InternalsVisibleToAttribute),
                [typeof(string)],
                [friend]);
        }
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(CompilationRelaxationsAttribute),
            [typeof(int)],
            [8]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(DebuggableAttribute),
            [typeof(DebuggableAttribute.DebuggingModes)],
            [2]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(ExtensionAttribute),
            [],
            []);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(RuntimeCompatibilityAttribute),
            [],
            [],
            new NamedAttributeExpectation(
                nameof(RuntimeCompatibilityAttribute.WrapNonExceptionThrows),
                true));
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(System.Runtime.Versioning.TargetFrameworkAttribute),
            [typeof(string)],
            [".NETCoreApp,Version=v10.0"],
            new NamedAttributeExpectation(
                nameof(System.Runtime.Versioning.TargetFrameworkAttribute
                    .FrameworkDisplayName),
                ".NET 10.0"));
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyCompanyAttribute),
            [typeof(string)],
            ["ISLAMU (ASBL en formation)"]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyConfigurationAttribute),
            [typeof(string)],
            ["Release"]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyCopyrightAttribute),
            [typeof(string)],
            [
                "Copyright (c) 2026 ISLAMU (ASBL en formation). "
                + "Licensed under AGPL-3.0-or-later."
            ]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyFileVersionAttribute),
            [typeof(string)],
            ["1.0.0.0"]);
        AssertInformationalVersion(assemblyAttributes);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyMetadataAttribute),
            [typeof(string), typeof(string)],
            ["RepositoryUrl", "https://github.com/islamu-ngo/Event"]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyProductAttribute),
            [typeof(string)],
            ["Explore.Application"]);
        AssertExactManifestAttribute(
            assemblyAttributes,
            typeof(AssemblyTitleAttribute),
            [typeof(string)],
            ["Explore.Application"]);

        Module[] modules = ApplicationAssembly.GetModules();
        RequireContract(
            modules.Length == 1
            && ReferenceEquals(modules[0], ApplicationAssembly.ManifestModule)
            && modules[0].Name == "Explore.Application.dll"
            && modules[0].ScopeName == "Explore.Application.dll",
            "invalid-setup-live-application-module-layout");
        CustomAttributeData[] moduleAttributes =
            ApplicationAssembly.ManifestModule.CustomAttributes.ToArray();
        CustomAttributeData moduleWitness =
            typeof(SetupLiveApplicationContractTests).Module.CustomAttributes
                .Single(attribute =>
                    attribute.AttributeType.FullName
                        == "System.Runtime.CompilerServices.RefSafetyRulesAttribute");
        AssertAttributeSet(
            moduleAttributes,
            [moduleWitness],
            "Explore.Application.ManifestModule");
    }

    private static void AssertInformationalVersion(
        IReadOnlyCollection<CustomAttributeData> attributes)
    {
        CustomAttributeData attribute = attributes.Single(candidate =>
            candidate.AttributeType == typeof(AssemblyInformationalVersionAttribute));
        string value = (string)attribute.ConstructorArguments.Single().Value!;
        string revision = value["1.0.0+".Length..];
        RequireContract(
            attribute.Constructor.DeclaringType
                == typeof(AssemblyInformationalVersionAttribute)
            && attribute.NamedArguments.Count == 0
            && value.StartsWith("1.0.0+", StringComparison.Ordinal)
            && revision.Length == 40
            && revision.All(character =>
                character is >= '0' and <= '9' or >= 'a' and <= 'f'),
            "invalid-setup-live-application-informational-version");
    }

    private static void AssertExactManifestAttribute(
        IEnumerable<CustomAttributeData> attributes,
        Type attributeType,
        Type[] constructorParameterTypes,
        object[] constructorArguments,
        params NamedAttributeExpectation[] namedArguments)
    {
        CustomAttributeData attribute = attributes.Single(candidate =>
            candidate.AttributeType == attributeType);
        ConstructorInfo constructor = attributeType.GetConstructor(
                constructorParameterTypes)
            ?? throw new InvalidOperationException(
                $"missing-setup-live-manifest-constructor:"
                + $"{attributeType.AssemblyQualifiedName}");
        RequireContract(
            attribute.Constructor == constructor
            && attribute.ConstructorArguments.Count
                == constructorArguments.Length
            && attribute.ConstructorArguments
                .Select(argument => argument.Value)
                .SequenceEqual(constructorArguments)
            && attribute.NamedArguments.Count == namedArguments.Length,
            $"invalid-setup-live-manifest-attribute:"
            + $"{attributeType.AssemblyQualifiedName}");
        foreach (NamedAttributeExpectation expected in namedArguments)
        {
            CustomAttributeNamedArgument actual =
                attribute.NamedArguments.Single(argument =>
                    argument.MemberName == expected.Name);
            MemberInfo expectedMember =
                (MemberInfo?)attributeType.GetProperty(expected.Name)
                ?? attributeType.GetField(expected.Name)
                ?? throw new InvalidOperationException(
                    $"missing-setup-live-manifest-member:"
                    + $"{attributeType.AssemblyQualifiedName}.{expected.Name}");
            RequireContract(
                actual.MemberInfo == expectedMember
                && Equals(actual.TypedValue.Value, expected.Value),
                $"invalid-setup-live-manifest-named-argument:"
                + $"{attributeType.AssemblyQualifiedName}.{expected.Name}");
        }
    }

    private static void AssertMethodMetadata(
        MethodInfo method,
        MethodInfo witness,
        bool requireBody)
    {
        RequireContract(
            (method.Attributes & MethodAttributes.PinvokeImpl) == 0
            && (method.CallingConvention & CallingConventions.VarArgs) == 0
            && method.ReturnParameter.Attributes
                == witness.ReturnParameter.Attributes
            && method.ReturnParameter.GetRequiredCustomModifiers()
                .SequenceEqual(
                    witness.ReturnParameter.GetRequiredCustomModifiers())
            && method.ReturnParameter.GetOptionalCustomModifiers()
                .SequenceEqual(
                    witness.ReturnParameter.GetOptionalCustomModifiers()),
            $"modified-setup-live-application-return:"
            + $"{method.DeclaringType?.FullName}.{method.Name}");
        RequireContract(
            method.Attributes == witness.Attributes
            && method.GetMethodImplementationFlags()
                == witness.GetMethodImplementationFlags()
            && method.CallingConvention == witness.CallingConvention
            && method.IsGenericMethod == witness.IsGenericMethod
            && method.GetGenericArguments().Length
                == witness.GetGenericArguments().Length,
            $"invalid-setup-live-application-method-metadata:"
            + $"{method.DeclaringType?.FullName}.{method.Name}");
        AssertAttributeSet(
            method.CustomAttributes,
            witness.CustomAttributes,
            $"{method.DeclaringType?.FullName}.{method.Name}");
        AssertAttributeSet(
            method.ReturnParameter.CustomAttributes,
            witness.ReturnParameter.CustomAttributes,
            $"{method.DeclaringType?.FullName}.{method.Name}:return");
        ParameterInfo[] parameters = method.GetParameters();
        ParameterInfo[] witnessParameters = witness.GetParameters();
        RequireContract(
            parameters.Length == witnessParameters.Length,
            $"invalid-setup-live-application-method-parameter-count:"
            + $"{method.DeclaringType?.FullName}.{method.Name}");
        for (int index = 0; index < parameters.Length; index++)
        {
            AssertParameterMetadata(
                parameters[index],
                witnessParameters[index],
                compareType: false);
        }
        RequireContract(
            (method.GetMethodBody() is not null) == requireBody
            && (witness.GetMethodBody() is not null) == requireBody,
            $"invalid-setup-live-application-method-implementation:"
            + $"{method.DeclaringType?.FullName}.{method.Name}");
    }

    private static void AssertConstructorSignatureMetadata(
        ConstructorInfo constructor,
        ConstructorInfo witness)
    {
        MethodDefinitionMetadata actual = ReadMethodDefinition(constructor);
        MethodDefinitionMetadata expected = ReadMethodDefinition(witness);
        RequireContract(
            actual.ParameterCount == expected.ParameterCount
            && actual.ReturnTypeCode == SignatureTypeCode.Void
            && actual.ReturnTypeCode == expected.ReturnTypeCode
            && actual.ReturnParameter == expected.ReturnParameter,
            $"invalid-setup-live-application-constructor-signature:"
            + $"{constructor.DeclaringType?.FullName}");
    }

    private static MethodDefinitionMetadata ReadMethodDefinition(
        MethodBase method)
    {
        using FileStream stream = File.OpenRead(method.Module.Assembly.Location);
        using var peReader = new PEReader(stream);
        MetadataReader reader = peReader.GetMetadataReader();
        MethodDefinitionHandle handle = MetadataTokens.MethodDefinitionHandle(
            method.MetadataToken & 0x00ff_ffff);
        MethodDefinition definition = reader.GetMethodDefinition(handle);
        BlobReader signature = reader.GetBlobReader(definition.Signature);
        SignatureHeader header = signature.ReadSignatureHeader();
        if (header.IsGeneric)
            _ = signature.ReadCompressedInteger();
        int parameterCount = signature.ReadCompressedInteger();
        SignatureTypeCode returnTypeCode =
            signature.ReadSignatureTypeCode();
        ReturnParameterMetadata? returnParameter = null;
        foreach (ParameterHandle parameterHandle in definition.GetParameters())
        {
            Parameter parameter = reader.GetParameter(parameterHandle);
            if (parameter.SequenceNumber != 0)
                continue;
            returnParameter = new ReturnParameterMetadata(
                parameter.Attributes,
                reader.GetString(parameter.Name),
                parameter.GetCustomAttributes().Count);
        }
        return new MethodDefinitionMetadata(
            parameterCount,
            returnTypeCode,
            returnParameter);
    }

    private static void AssertParameterMetadata(
        ParameterInfo parameter,
        ParameterInfo witness,
        bool compareType)
    {
        RequireContract(
            !parameter.IsOptional
            && !parameter.HasDefaultValue
            && !parameter.IsIn
            && !parameter.IsOut
            && !parameter.IsRetval
            && parameter.Attributes == witness.Attributes
            && (!compareType || parameter.ParameterType == witness.ParameterType)
            && (parameter.Attributes & ParameterAttributes.HasFieldMarshal)
                == 0
            && parameter.GetRequiredCustomModifiers().SequenceEqual(
                witness.GetRequiredCustomModifiers())
            && parameter.GetOptionalCustomModifiers().SequenceEqual(
                witness.GetOptionalCustomModifiers())
            && parameter.GetCustomAttribute<ParamArrayAttribute>() is null,
            $"modified-setup-live-application-parameter:"
            + $"{parameter.Member.DeclaringType?.FullName}:"
            + $"{parameter.Member.Name}:{parameter.Position}");
        AssertAttributeSet(
            parameter.CustomAttributes,
            witness.CustomAttributes,
            $"{parameter.Member.DeclaringType?.FullName}:"
            + $"{parameter.Member.Name}:{parameter.Position}");
    }

    private static void AssertAttributeSet(
        IEnumerable<CustomAttributeData> attributes,
        IEnumerable<CustomAttributeData> witnessAttributes,
        string owner)
    {
        List<CustomAttributeData> remaining =
            witnessAttributes.ToList();
        foreach (CustomAttributeData attribute in attributes)
        {
            int match = remaining.FindIndex(candidate =>
                AttributeEquals(attribute, candidate));
            RequireContract(
                match >= 0,
                $"invalid-setup-live-application-attribute-provenance:{owner}");
            remaining.RemoveAt(match);
        }
        RequireContract(
            remaining.Count == 0,
            $"invalid-setup-live-application-attribute-provenance:{owner}");
    }

    private static void AssertExactBackingFields(
        Type type,
        IReadOnlyCollection<PropertyContract> properties)
    {
        FieldInfo[] fields = type.GetFields(
                BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .ToArray();
        RequireContract(
            fields.Length == properties.Count,
            $"invalid-setup-live-application-backing-fields:{type.FullName}");
        foreach (PropertyContract property in properties)
        {
            FieldInfo? field = fields.SingleOrDefault(candidate =>
                candidate.Name == $"<{property.Name}>k__BackingField");
            RequireContract(
                field is not null
                && field.IsPrivate
                && field.IsInitOnly
                && !field.IsStatic
                && (field.Attributes & FieldAttributes.NotSerialized) == 0
                && field.FieldType == property.Type
                && field.IsDefined(
                    typeof(System.Runtime.CompilerServices
                        .CompilerGeneratedAttribute),
                    inherit: false),
                $"invalid-setup-live-application-backing-field:"
                + $"{type.FullName}.{property.Name}");
            FieldInfo witnessField = AttributeWitness(type).GetField(
                    $"<{property.Name}>k__BackingField",
                    BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException(
                    $"missing-setup-live-backing-field-witness:"
                    + $"{type.FullName}.{property.Name}");
            AssertFieldMetadata(
                field,
                witnessField,
                $"{type.FullName}.<{property.Name}>k__BackingField");
        }
    }

    private static void AssertFieldMetadata(
        FieldInfo field,
        FieldInfo witness,
        string owner)
    {
        bool fieldTypeMatches = witness.FieldType == witness.DeclaringType
            ? field.FieldType == field.DeclaringType
            : field.FieldType == witness.FieldType;
        RequireContract(
            field.Attributes == witness.Attributes
            && fieldTypeMatches
            && field.GetRequiredCustomModifiers().SequenceEqual(
                witness.GetRequiredCustomModifiers())
            && field.GetOptionalCustomModifiers().SequenceEqual(
                witness.GetOptionalCustomModifiers())
            && (!field.IsLiteral
                || Equals(
                    field.GetRawConstantValue(),
                    witness.GetRawConstantValue())),
            $"invalid-setup-live-application-field-metadata:{owner}");
        AssertAttributeSet(
            field.CustomAttributes,
            witness.CustomAttributes,
            owner);
    }

    private static bool AttributeEquals(
        CustomAttributeData left,
        CustomAttributeData right) =>
        left.AttributeType == right.AttributeType
        && left.Constructor == right.Constructor
        && TypedArgumentsEqual(
            left.ConstructorArguments,
            right.ConstructorArguments)
        && NamedArgumentsEqual(
            left.NamedArguments,
            right.NamedArguments);

    private static bool NamedArgumentsEqual(
        IList<CustomAttributeNamedArgument> left,
        IList<CustomAttributeNamedArgument> right)
    {
        if (left.Count != right.Count)
            return false;

        var remaining = right.ToList();
        foreach (CustomAttributeNamedArgument argument in left)
        {
            int match = remaining.FindIndex(candidate =>
                candidate.IsField == argument.IsField
                && candidate.MemberInfo == argument.MemberInfo
                && TypedArgumentEquals(
                    candidate.TypedValue,
                    argument.TypedValue));
            if (match < 0)
                return false;
            remaining.RemoveAt(match);
        }
        return remaining.Count == 0;
    }

    private static bool TypedArgumentsEqual(
        IList<CustomAttributeTypedArgument> left,
        IList<CustomAttributeTypedArgument> right) =>
        left.Count == right.Count
        && left.Zip(right, TypedArgumentEquals).All(equal => equal);

    private static bool TypedArgumentEquals(
        CustomAttributeTypedArgument left,
        CustomAttributeTypedArgument right)
    {
        if (left.ArgumentType != right.ArgumentType)
            return false;

        if (left.Value is IList<CustomAttributeTypedArgument> leftValues
            && right.Value is IList<CustomAttributeTypedArgument> rightValues)
        {
            return TypedArgumentsEqual(leftValues, rightValues);
        }

        return Equals(left.Value, right.Value);
    }

    private static Type AttributeWitness(Type type) => type.FullName switch
    {
        $"{ContractNamespace}.SetupSecretBindingWriteRequest" =>
            typeof(SetupSecretBindingWriteRequestAttributeWitness),
        $"{ContractNamespace}.SetupSecretBindingCommitmentRequest" =>
            typeof(SetupSecretBindingCommitmentRequestAttributeWitness),
        $"{ContractNamespace}.SetupSecretBindingCommitment" =>
            typeof(SetupSecretBindingCommitmentAttributeWitness),
        $"{ContractNamespace}.SetupSecretBindingCoordinationRequest" =>
            typeof(SetupSecretBindingCoordinationRequestAttributeWitness),
        $"{ContractNamespace}.SetupSecretBindingWriteOutcome" =>
            typeof(SetupSecretBindingWriteOutcomeAttributeWitness),
        $"{ContractNamespace}.SetupSecretBindingContractMetadata" =>
            typeof(SetupSecretBindingContractMetadataAttributeWitness),
        $"{ContractNamespace}.ISetupSecretBindingCommitmentAuthority" =>
            typeof(ISetupSecretBindingCommitmentAuthorityAttributeWitness),
        $"{ContractNamespace}.ISetupSecretBindingOperationCoordinator" =>
            typeof(ISetupSecretBindingOperationCoordinatorAttributeWitness),
        $"{SecretContractNamespace}.ISetupSecretBindingWriter" =>
            typeof(ISetupSecretBindingWriterAttributeWitness),
        $"{SecretContractNamespace}.ISetupSecretBindingCommitBarrier" =>
            typeof(ISetupSecretBindingCommitBarrierAttributeWitness),
        _ => throw new InvalidOperationException(
            $"missing-setup-live-type-witness:{type.FullName}")
    };

    private sealed record MethodDefinitionMetadata(
        int ParameterCount,
        SignatureTypeCode ReturnTypeCode,
        ReturnParameterMetadata? ReturnParameter);

    private sealed record ReturnParameterMetadata(
        ParameterAttributes Attributes,
        string Name,
        int CustomAttributeCount);

    private sealed record NamedAttributeExpectation(
        string Name,
        object Value);
}

internal sealed class SetupSecretBindingWriteRequestAttributeWitness
{
    public SetupSecretBindingWriteRequestAttributeWitness(
        Guid tenantId,
        Guid enrollmentId,
        long enrollmentGeneration,
        Guid operationId,
        Guid bindingId,
        string bindingKey,
        ReadOnlyMemory<byte> secretValue)
    {
        TenantId = tenantId;
        EnrollmentId = enrollmentId;
        EnrollmentGeneration = enrollmentGeneration;
        OperationId = operationId;
        BindingId = bindingId;
        BindingKey = bindingKey;
        SecretValue = secretValue;
    }

    public Guid TenantId { get; }
    public Guid EnrollmentId { get; }
    public long EnrollmentGeneration { get; }
    public Guid OperationId { get; }
    public Guid BindingId { get; }
    public string BindingKey { get; }
    public ReadOnlyMemory<byte> SecretValue { get; }
    public SecretMutationAttempt Attempt { get; } = new();
}

internal enum SetupSecretBindingWriteOutcomeAttributeWitness
{
    Invalid = 0,
    Ready = 1,
    Unavailable = 2,
    Unauthorized = 3
}

internal sealed class SetupSecretBindingCommitmentRequestAttributeWitness
{
    public SetupSecretBindingCommitmentRequestAttributeWitness(
        Guid tenantId,
        Guid actorId,
        Guid enrollmentId,
        long enrollmentGeneration,
        Guid operationKey,
        string bindingKey,
        ReadOnlyMemory<byte> secretValue)
    {
        TenantId = tenantId;
        ActorId = actorId;
        EnrollmentId = enrollmentId;
        EnrollmentGeneration = enrollmentGeneration;
        OperationKey = operationKey;
        BindingKey = bindingKey;
        SecretValue = secretValue;
    }

    public Guid TenantId { get; }
    public Guid ActorId { get; }
    public Guid EnrollmentId { get; }
    public long EnrollmentGeneration { get; }
    public Guid OperationKey { get; }
    public string BindingKey { get; }
    public ReadOnlyMemory<byte> SecretValue { get; }
}

internal sealed class SetupSecretBindingCommitmentAttributeWitness
{
    public SetupSecretBindingCommitmentAttributeWitness(
        int keyVersion,
        string commitment)
    {
        KeyVersion = keyVersion;
        Commitment = commitment;
    }

    public int KeyVersion { get; }
    public string Commitment { get; }
}

internal sealed class SetupSecretBindingCoordinationRequestAttributeWitness
{
    public SetupSecretBindingCoordinationRequestAttributeWitness(
        Guid tenantId,
        Guid enrollmentId,
        long enrollmentGeneration)
    {
        TenantId = tenantId;
        EnrollmentId = enrollmentId;
        EnrollmentGeneration = enrollmentGeneration;
    }

    public Guid TenantId { get; }
    public Guid EnrollmentId { get; }
    public long EnrollmentGeneration { get; }
}

internal interface ISetupSecretBindingWriterAttributeWitness
{
    Task<SetupSecretBindingWriteOutcomeAttributeWitness> WriteAsync(
        SetupSecretBindingWriteRequestAttributeWitness request,
        CancellationToken cancellationToken);
}

internal interface ISetupSecretBindingCommitmentAuthorityAttributeWitness
{
    Task<SetupSecretBindingCommitmentAttributeWitness> CommitAsync(
        SetupSecretBindingCommitmentRequestAttributeWitness request,
        CancellationToken cancellationToken);
}

internal interface ISetupSecretBindingOperationCoordinatorAttributeWitness
{
    Task<IAsyncDisposable> AcquireAsync(
        SetupSecretBindingCoordinationRequestAttributeWitness request,
        CancellationToken cancellationToken);
}

internal interface ISetupSecretBindingCommitBarrierAttributeWitness
{
    Task WaitBeforeProviderDispatchAsync(
        CancellationToken cancellationToken);
}

internal static class SetupSecretBindingContractMetadataAttributeWitness
{
    public const string CommitmentAuthorityKey =
        "setup.secret_binding_commitment_hmac_key";
    public const int MilestoneEventId = 19620;
    public const string MilestoneEventName = "SetupLiveMilestone";
    public const string Operation = "secret_binding.write";
    public const string BeforeProviderDispatchMilestone =
        "before_provider_dispatch";
}
