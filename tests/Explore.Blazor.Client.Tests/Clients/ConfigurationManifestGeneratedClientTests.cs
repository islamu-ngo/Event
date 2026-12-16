namespace Explore.Blazor.Client.Tests.Clients;

using System.Reflection;
using Explore.Blazor.Client.Tests.Common;

public sealed class ConfigurationManifestGeneratedClientTests
{
    [Test]
    public async Task DeterministicExportPreservesTypedBinaryContract()
    {
        MethodInfo method = typeof(IInstance_ConfigurationClient).GetMethod(
            nameof(IInstance_ConfigurationClient.ExportConfigurationManifestAsync),
            [
                typeof(ConfigurationManifestExportView?),
                typeof(ConfigurationManifestExportScope?),
                typeof(string),
                typeof(string),
                typeof(CancellationToken)
            ])
            ?? throw new InvalidOperationException(
                "Generated deterministic manifest export method is missing.");

        await Assert.That(method.ReturnType.GetGenericArguments().Single())
            .IsEqualTo(typeof(FileResponse));
        ParameterInfo[] parameters = method.GetParameters();
        await Assert.That(parameters[0].ParameterType)
            .IsEqualTo(typeof(ConfigurationManifestExportView?));
        await Assert.That(parameters[0].IsOptional).IsTrue();
        await Assert.That(parameters[0].DefaultValue).IsNull();
        await Assert.That(parameters[1].ParameterType)
            .IsEqualTo(typeof(ConfigurationManifestExportScope?));
        await Assert.That(parameters[1].IsOptional).IsTrue();
        await Assert.That(parameters[1].DefaultValue).IsNull();
        await Assert.That(parameters[^1].ParameterType)
            .IsEqualTo(typeof(CancellationToken));
        await Assert.That(parameters[^1].IsOptional).IsTrue();
    }

    [Test]
    public async Task DeterministicViewPreservesGovernedWireValues()
    {
        await Assert.That(Enum.GetNames<ConfigurationManifestExportView>())
            .IsEquivalentTo(
            [
                nameof(ConfigurationManifestExportView.Overrides),
                nameof(ConfigurationManifestExportView.Portable)
            ]);
    }

    [Test]
    public async Task ImportUploadsUseDeterministicBinaryStreams()
    {
        MethodInfo instance = RequireMethod(
            nameof(IInstance_ConfigurationClient.CreateInstanceConfigurationImportSessionAsync));
        MethodInfo tenant = RequireMethod(
            nameof(ITenant_ConfigurationClient.CreateTenantConfigurationImportSessionAsync));

        await Assert.That(instance.GetParameters()[0].ParameterType)
            .IsEqualTo(typeof(Stream));
        await Assert.That(tenant.GetParameters()[0].ParameterType)
            .IsEqualTo(typeof(Guid));
        await Assert.That(tenant.GetParameters()[1].ParameterType)
            .IsEqualTo(typeof(Stream));
        await Assert.That(instance.ReturnType.GetGenericArguments().Single())
            .IsEqualTo(
                typeof(HalResourceOfConfigurationImportSessionCreatedResult));
    }

    [Test]
    public async Task ImportPreviewAndCancellationRequireHeaderCapability()
    {
        string[] operations =
        [
            nameof(IInstance_ConfigurationClient.PreviewInstanceConfigurationImportSessionAsync),
            nameof(IInstance_ConfigurationClient.RefreshInstanceConfigurationImportSessionAsync),
            nameof(IInstance_ConfigurationClient.CancelInstanceConfigurationImportSessionAsync),
            nameof(ITenant_ConfigurationClient.PreviewTenantConfigurationImportSessionAsync),
            nameof(ITenant_ConfigurationClient.RefreshTenantConfigurationImportSessionAsync),
            nameof(ITenant_ConfigurationClient.CancelTenantConfigurationImportSessionAsync)
        ];

        foreach (string operation in operations)
        {
            MethodInfo method = RequireMethod(operation);
            ParameterInfo capability = method.GetParameters().Single(
                parameter =>
                    parameter.Name == "x_Configuration_Import_Token");
            await Assert.That(capability.ParameterType)
                .IsEqualTo(typeof(string));
            await Assert.That(capability.IsOptional).IsFalse();
            await Assert.That(capability.HasDefaultValue).IsFalse();
        }
    }

    [Test]
    public async Task ImportRequestCannotCarryTargetOrFreshnessFacts()
    {
        string[] properties = typeof(ConfigurationImportPreviewRequest)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        await Assert.That(properties).IsEquivalentTo(
        [
            "ApplyMode",
            "GrantedApprovalCodes",
            "Mappings",
            "SelectedSectionKeys"
        ]);
    }

    [Test]
    public async Task CreatedSessionDiagnosticsNeverPrintCapabilityToken()
    {
        const string sentinel = "generated-capability-sentinel";
        var result = new ConfigurationImportSessionCreatedResult
        {
            SessionId = Guid.NewGuid(),
            AccessToken = sentinel,
            TargetScope = ConfigurationImportScope.Instance,
            State = ConfigurationImportSessionState.Uploaded,
            ExpiresAt = TestTime.UtcNow,
            ArtifactByteLength = 128
        };

        await Assert.That(result.ToString()).DoesNotContain(sentinel);
    }

    private static MethodInfo RequireMethod(string name)
    {
        MethodInfo[] methods = typeof(IInstance_ConfigurationClient).GetMethods()
            .Concat(typeof(ITenant_ConfigurationClient).GetMethods())
            .Where(method => method.Name == name)
            .ToArray();
        return methods.Length == 1
            ? methods[0]
            : throw new InvalidOperationException(
                $"Expected one generated method named {name}.");
    }
}
