using System.Text.Json;
using Explore.Application.Authentication;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.DTOs.Onboarding.Validators;
using Explore.Application.Exceptions;
using Explore.Application.Features.InstanceOnboarding.Common;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Models;
using Explore.Application.Models.PublicExperience;
using Explore.Application.Onboarding;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Settings.Documents;
using Explore.Domain.Settings.Documents.Payloads;
using Explore.Domain.ValueObjects;
using Explore.Application.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;

namespace Explore.Application.Features.InstanceOnboarding.Services;

/// <summary>Returns null when no selector matches. Only an independently verified existing login can then continue.</summary>
public delegate Task<BaseCommandResponse<Guid>?> ClaimConfiguredWithinEnrollment(
    ClaimConfiguredInstanceAdministratorCommand command, CancellationToken cancellationToken);

public sealed class InstanceOnboardingCompletionOperation(
    IInstanceBootstrapStateRepository bootstrapRepository,
    IInstanceBootstrapStateReader bootstrapReader,
    IPlatformUserRoleRepository platformRoleRepository,
    IRoleRepository roleRepository,
    IUserRepository userRepository,
    IActorRepository actorRepository,
    IUserExternalLoginRepository externalLoginRepository,
    IUserIdentityEmailRepository identityEmails,
    IPrivacyErasureStateRepository privacyErasure,
    Explore.Application.Contracts.Identity.IIdentityAccountResolver identityResolver,
    Explore.Application.Services.IdentityEmailSynchronizationOperation identityEmailSynchronization,
    IEnumerable<IConfiguredAdministratorBootstrapProvider> configuredProviders,
    ISetupSecretProvider setupSecretProvider,
    IInstanceBootstrapAuditLogger auditLogger,
    IDeploymentModeProvider deploymentModeProvider,
    IJwtAuthorityRefreshNotifier jwtRefreshNotifier,
    ILogger<InstanceOnboardingCompletionOperation> logger,
    IUnitOfWork unitOfWork,
    IInstanceOnboardingGenerationReader generationReader,
    IConfiguration configuration,
    Explore.Application.Services.PrivacyIdentityFenceOperation identityFence,
    IHumanSecuritySourceGate sourceGate,
    IEventDiscoveryEnrollmentGate enrollmentGate,
    ILocalBootstrapReceiptSource receiptSource,
    IOptions<InstanceOperatorIdentityOptions>? operatorIdentityOptions = null,
    ITrustedSetupSettingsWriter? setupSettingsWriter = null)
{
    private static readonly JsonSerializerOptions IdentitySerializerOptions = new(JsonSerializerDefaults.Web);

    public Task<BaseCommandResponse<Guid>> CompleteInteractiveAsync(
        CompleteInstanceOnboardingCommand command,
        DeploymentMode deploymentMode,
        SelfHostOnboardingProfileDto siteProfile,
        CancellationToken cancellationToken) =>
        CompleteAsync(CompletionInput.Interactive(command, deploymentMode, siteProfile), cancellationToken);

    public Task<BaseCommandResponse<Guid>> ClaimConfiguredAsync(
        ClaimConfiguredInstanceAdministratorCommand command,
        CancellationToken cancellationToken) =>
        CompleteAsync(CompletionInput.Configured(command), cancellationToken);

    internal async Task<BaseCommandResponse<Guid>?> ClaimConfiguredWithinEnrollmentAsync(
        ClaimConfiguredInstanceAdministratorCommand command,
        IHumanSecuritySourceGate humanGate,
        CancellationToken cancellationToken)
    {
        humanGate.RequireCurrent();
        enrollmentGate.RequireCurrent();
        identityFence.EnsureCurrent();
        if (command.UserId == Guid.Empty)
            return IncompleteConfiguredIdentity();
        return await CompleteWithinEnrollmentAsync(
            CompletionInput.Configured(command) with { WithinEnrollment = true }, cancellationToken);
    }

    private static BaseCommandResponse<Guid> IncompleteConfiguredIdentity() =>
        ConfiguredFailure("configured_administrator_identity_incomplete",
            "Configured administrator identity is not ready.");

    internal Task<BaseCommandResponse<Guid>> CompleteLocalBootstrapAsync(
        ConfiguredAdministratorBootstrapBinding? binding,
        CompleteInstanceOnboardingRequest settings,
        LocalCredentialProvisioningSnapshot snapshot,
        CancellationToken cancellationToken) =>
        CompleteAsync(new CompletionInput(null, null, settings,
            InstanceOnboardingProfileSettingHelpers.Normalize(settings.SiteProfile, settings.InstanceName),
            settings.DeploymentMode, CompletionInstant(), snapshot.Receipt.OperationId, snapshot.Receipt.ExternalLoginId,
            snapshot, binding), cancellationToken);

    private async Task<BaseCommandResponse<Guid>> CompleteAsync(
        CompletionInput input,
        CancellationToken cancellationToken)
    {
        if (input.IsConfigured && input.UserId == Guid.Empty)
            return IncompleteConfiguredIdentity();

        await using ILocalBootstrapReceiptLease? receipt = input.LocalCredential is { } local
            ? await receiptSource.AcquireAsync(local, cancellationToken) : null;
        input = input with { LocalReceiptLease = receipt };
        // Local credential receipts already retain the original security source.
        await using var human = receipt is null ? await sourceGate.AcquireAsync(cancellationToken) : null;
        sourceGate.RequireCurrent();
        await using var enrollment = await enrollmentGate.AcquireAsync(cancellationToken);
        return await CompleteWithinEnrollmentAsync(input, cancellationToken)
            ?? throw new InvalidOperationException("Standalone onboarding must produce a claim outcome.");
    }

    private async Task<BaseCommandResponse<Guid>?> CompleteWithinEnrollmentAsync(
        CompletionInput input, CancellationToken cancellationToken)
    {
        enrollmentGate.RequireCurrent();
        PersistenceOutcome? outcome;
        try
        {
            outcome = await identityFence.ExecuteEnrollmentAsync(input.AccountKey,
                token => unitOfWork.ExecuteRecognitionEnrollmentAsync(
                    async inner =>
                    {
                        PersistenceOutcome? result = await PersistAsync(input, inner);
                        if (result is not null && !result.Response.IsSuccess)
                            throw new EnrollmentRejected(result.Response);
                        return result;
                    }, identityFence.EnsureCurrentAsync, token),
                cancellationToken);
            enrollmentGate.RequireCurrent();
        }
        catch (EnrollmentRejected rejected)
        {
            return rejected.Response;
        }
        catch (TenantDirectoryOperatorIdentityReadinessException exception)
        {
            return BaseCommandResponse.Failure<Guid>(
                exception.FailureCode,
                exception.Message,
                exception.ReasonCodes);
        }

        if (outcome is null)
            return null;
        if (!outcome.RequiresPostCommitReconciliation)
        {
            return outcome.Response;
        }

        await identityFence.AfterEnrollmentCommitAsync(async () =>
        {
            setupSecretProvider.Lock();
            await deploymentModeProvider.InvalidateCacheAsync();
            await jwtRefreshNotifier.ReloadAsync(CancellationToken.None);
            auditLogger.Log(new InstanceBootstrapAuditEvent(
                InstanceBootstrapAuditEventType.SetupModeDisabled,
                Operation: outcome.AuditOperation,
                Outcome: "disabled",
                ActorUserId: input.UserId,
                DeploymentMode: outcome.DeploymentMode.ToString()));
        });
        return outcome.Response;
    }

    private sealed class EnrollmentRejected(BaseCommandResponse<Guid> response) : Exception
    {
        public BaseCommandResponse<Guid> Response { get; } = response;
    }

    private async Task<PersistenceOutcome?> PersistAsync(
        CompletionInput input,
        CancellationToken cancellationToken)
    {
        // A retired selector cannot claim setup. Check inside the same transaction before
        // binding an identity so an ordinary linked login can continue without a failed write.
        ConfiguredAdministratorBootstrapBinding? enrollmentBinding = null;
        if (input.WithinEnrollment && configuredProviders.SingleOrDefault() is { } provider)
        {
            enrollmentBinding = await provider.GetVerifiedBindingAsync(input.AccountKey, cancellationToken);
            if (enrollmentBinding is null)
                return null;
        }
        UserExternalLogin? recognitionLogin = await externalLoginRepository.GetByProviderAndKey(input.AccountKey);
        await identityFence.MatchAndBindAsync(input.AccountKey, input.UserId,
            recognitionLogin?.Id ?? input.LocalCredential?.Receipt.ExternalLoginId ?? input.ExternalLoginId, null,
            replacementProvisioning: recognitionLogin?.UserId != input.UserId, cancellationToken);

        InstanceBootstrapState? bootstrap;
        if (!input.IsConfigured)
            bootstrap = await AdmitInteractiveGenerationAsync(input.Settings!, cancellationToken);
        else
        {
            // Completed claims are final. A returning sign-in never acquires setup write authority.
            bootstrap = input.WithinEnrollment ? await bootstrapReader.GetCurrent(cancellationToken) : null;
            if (bootstrap?.Status != InstanceBootstrapStatus.Completed)
                bootstrap = await bootstrapRepository.GetCurrentForUpdate(cancellationToken);
        }
        Admission admission = !input.IsConfigured
            ? AdmitInteractive(input, bootstrap)
            : await AdmitConfiguredAsync(input, bootstrap, enrollmentBinding, cancellationToken);

        if (admission.Response is not null)
        {
            return new(
                admission.Response,
                admission.ReconcilePostCommit,
                admission.DeploymentMode,
                admission.AuditOperation);
        }

        ConfiguredAdministratorProfile? administratorProfile =
            admission.Binding?.AdministratorProfile;
        User? user = await userRepository.GetForIdentityEnrollmentAsync(input.UserId, cancellationToken);
        if (user is null && !input.IsConfigured && input.LocalCredential is null
            && string.IsNullOrWhiteSpace(administratorProfile?.Email ?? input.Email))
        {
            BaseCommandResponse<Guid> response = !input.IsConfigured
                ? BaseCommandResponse.Validation<Guid>(
                    ["No user found and no email claim available to create one."],
                    "User identity data is required to complete onboarding.")
                : ConfiguredFailure(
                    "configured_administrator_identity_incomplete",
                    "Configured administrator identity is not ready.");
            return new(response, false, admission.DeploymentMode, admission.AuditOperation);
        }

        if (input.LocalCredential is { } local)
        {
            Actor? actor = await actorRepository.GetForIdentityEnrollmentAsync(input.UserId, cancellationToken);
            UserExternalLogin? login = await externalLoginRepository.GetByProviderAndKey(
                new ProviderAccountKey(AuthenticationProviderKind.Local, input.UserId.ToString("D")));
            bool exact = user is { IsDeleted: false } && actor is { IsDeleted: false, IsSuspended: false }
                && actor.Id == local.Receipt.PersonalActorId && actor.ActorTypeId == (int)ActorTypeEnum.User
                && login?.Id == local.Receipt.ExternalLoginId && login.UserId == input.UserId;
            if (!exact && (user is not null || actor is not null || login is not null))
                return new(ConfiguredFailure("local_bootstrap_binding_conflict", "Local bootstrap binding conflicts."),
                    false, admission.DeploymentMode, admission.AuditOperation);
        }

        var writes = new List<SystemSetting>();
        var writer = setupSettingsWriter
            ?? throw new InvalidOperationException("Setup completion requires its trusted settings writer.");
        bool hasOperatorIdentity = await writer.HasOperatorIdentityAsync(unitOfWork, cancellationToken);
        if (input.IsConfigured && operatorIdentityOptions?.Value is { } options)
        {
            var (configuredIdentity, _) = InstanceOperatorIdentity.TryCreate(options, InstanceOperatorIdentityCapability.PaidCommerce);
            if (configuredIdentity is not null)
            {
                if (!hasOperatorIdentity)
                {
                    var settingsPayload = new InstanceOperatorIdentitySettings
                    {
                        OperatorId = configuredIdentity.OperatorId,
                        PublicName = configuredIdentity.PublicName,
                        LegalName = configuredIdentity.LegalName,
                        OperatorKindCode = configuredIdentity.OperatorKindCode,
                        JurisdictionCountryCode = configuredIdentity.JurisdictionCountryCode,
                        RegistrationIdentifier = configuredIdentity.RegistrationIdentifier,
                        PublicContactEmail = configuredIdentity.PublicContactEmail,
                        WebsiteUrl = configuredIdentity.WebsiteUrl,
                        LegalNoticeUrl = configuredIdentity.LegalNoticeUrl,
                        TermsUrl = configuredIdentity.TermsUrl,
                        PrivacyUrl = configuredIdentity.PrivacyUrl,
                        IsOfficialInstance = configuredIdentity.IsOfficialInstance,
                        OfficialOrigin = configuredIdentity.OfficialOrigin,
                        Revision = Guid.CreateVersion7()
                    };
                    var setting = new SystemSetting
                    {
                        Id = Guid.CreateVersion7(),
                        SettingKey = InstanceOperatorIdentitySettingKeys.OperatorIdentity,
                        Value = JsonSerializer.Serialize(settingsPayload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                        ValueType = SettingValueType.Json,
                        CreatedAt = DateTime.UtcNow
                    };
                    writes.Add(setting);
                }
            }
        }

        if (writes.Count == 0 && !hasOperatorIdentity)
        {
            var draft = new InstanceOperatorIdentitySettings
            {
                OperatorId = Guid.CreateVersion7(),
                Revision = Guid.CreateVersion7()
            };
            writes.Add(new SystemSetting
            {
                Id = Guid.CreateVersion7(),
                SettingKey = InstanceOperatorIdentitySettingKeys.OperatorIdentity,
                Value = JsonSerializer.Serialize(draft, IdentitySerializerOptions),
                ValueType = SettingValueType.Json,
                CreatedAt = input.CompletedAt
            });
        }

        bool singleTenant = admission.DeploymentMode == DeploymentMode.SingleTenant;
        AddDeploymentMode(writes, admission.DeploymentMode);
        AddSiteProfile(writes, admission.SiteProfile!, singleTenant);
        AddAdministrationAccess(writes, admission.Settings!, singleTenant);
        var source = new TrustedSetupSettingsSource(input.AccountKey, admission.Binding, input.LocalCredential, input.LocalReceiptLease)
        {
            EnrollmentTenantId = input.WithinEnrollment ? input.ConfiguredCommand?.EnrollmentTenantId : null,
            EnrollmentPrincipal = input.WithinEnrollment ? input.ConfiguredCommand?.EnrollmentPrincipal : null
        };
        Guid expectedBootstrapId = bootstrap?.Id ?? input.BootstrapId;
        long expectedGeneration = bootstrap?.Generation ?? 1;
        string? configurationFingerprint = bootstrap?.ConfigurationFingerprint;
        string? selectorFingerprint = bootstrap?.SelectorFingerprint;
        using var apply = new TrustedSetupSettingsApply<PersistenceOutcome>(unitOfWork, source, writes,
                (effects, token) => PersistAdmittedAsync(input, admission, bootstrap, user, effects, token),
                async token =>
                {
                    // The enrollment transaction still holds the admission lock. Read the stored
                    // receipt without EF identity resolution returning our tracked assignment.
                    InstanceBootstrapState? completed = await bootstrapRepository.GetCurrent(token);
                    if (completed?.Id != expectedBootstrapId
                        || completed.ConfigurationFingerprint != configurationFingerprint
                        || completed.SelectorFingerprint != selectorFingerprint
                        || completed.Status != InstanceBootstrapStatus.Completed
                        || completed.CompletedByUserId != input.UserId
                        || completed.CompletedAt != input.CompletedAt
                        || completed.Generation != expectedGeneration
                        || completed.DeploymentMode != admission.DeploymentMode
                        || completed.Mode != (input.IsConfigured
                            ? InstanceBootstrapMode.ConfiguredAdministrator : InstanceBootstrapMode.Interactive)
                        || input.IsConfigured && (completed.ProviderKind != admission.Binding!.AccountKey.ProviderKind
                            || completed.CompletedIdentityFingerprint != admission.Binding.IdentityFingerprint))
                        throw new UnauthorizedAccessException("Setup completion lost its original terminal receipt.");
                }, singleTenant ? PrepareDefaultTenant(admission.SiteProfile!.SiteName, input.UserId, input.CompletedAt) : null);
        return await writer.ExecuteAsync(apply, cancellationToken);
    }

    private async Task<PersistenceOutcome> PersistAdmittedAsync(
        CompletionInput input, Admission admission, InstanceBootstrapState? bootstrap,
        User? user, ITrustedSetupCompletionEffects effects, CancellationToken cancellationToken)
    {
        bool singleTenant = admission.DeploymentMode == DeploymentMode.SingleTenant;
        Guid? defaultTenantId = null;
        if (singleTenant)
        {
            defaultTenantId = await effects.EnsureDefaultTenantAsync(cancellationToken);
        }

        user ??= await CreateUserAsync(input, admission.Binding?.AdministratorProfile, defaultTenantId, cancellationToken);
        await EnsurePlatformAdministratorAsync(input.UserId);
        logger.LogInformation("Onboarding: Assigned Platform Admin role");

        if (singleTenant && defaultTenantId.HasValue)
        {
            await effects.EnsureDefaultTenantAdministratorAsync(cancellationToken);
            logger.LogInformation("Onboarding: Assigned Tenant Admin role for default tenant");
        }

        if (!input.IsConfigured)
        {
            if (bootstrap is null)
            {
                bootstrap = InstanceBootstrapState.CreateInteractivePending(
                    input.BootstrapId,
                    admission.DeploymentMode,
                    input.CompletedAt);
                bootstrap.CompleteInteractive(input.UserId, input.CompletedAt);
                bootstrap = await bootstrapRepository.Create(bootstrap);
            }
            else
            {
                bootstrap.CompleteInteractive(input.UserId, input.CompletedAt);
                await bootstrapRepository.Update(bootstrap);
            }
        }
        else
        {
            ConfiguredAdministratorBootstrapBinding binding = admission.Binding!;
            bootstrap!.CompleteConfiguredAdministrator(
                binding.AccountKey.ProviderKind,
                binding.Generation,
                binding.IdentityFingerprint,
                input.UserId,
                input.CompletedAt);
            await bootstrapRepository.Update(bootstrap);
        }

        string message = !input.IsConfigured
            ? "Instance onboarding completed successfully."
            : "Configured instance administrator claimed successfully.";
        return new(
            BaseCommandResponse.Success(bootstrap.Id, message),
            true,
            admission.DeploymentMode,
            admission.AuditOperation);
    }

    internal async Task<InstanceBootstrapState?> AdmitInteractiveGenerationAsync(
        CompleteInstanceOnboardingRequest settings, CancellationToken cancellationToken)
    {
        var bootstrap = await bootstrapRepository.GetCurrentForUpdate(cancellationToken);
        var generation = await generationReader.ReadAsync(bootstrap, cancellationToken);
        if (string.IsNullOrWhiteSpace(settings.ExpectedJourneyGeneration)
            || !string.Equals(settings.ExpectedJourneyGeneration, generation, StringComparison.Ordinal))
            throw new ConcurrencyConflictException("onboarding_generation_changed",
                "Refresh authoritative setup status before submitting a new completion request.");
        return bootstrap;
    }

    private static Admission AdmitInteractive(
        CompletionInput input,
        InstanceBootstrapState? bootstrap)
    {
        if (bootstrap?.Status == InstanceBootstrapStatus.Completed)
        {
            const string message = "Instance onboarding has already been completed.";
            return Admission.Terminal(
                BaseCommandResponse.Validation<Guid>([message], message),
                input.DeploymentMode,
                "instance_onboarding_complete");
        }

        if (input.LocalCredential is { } local
            && (bootstrap?.Id != local.Receipt.OperationId || local.Receipt.InitiatingApplicationUserId != bootstrap.Id
                || local.Receipt.Stage != LocalCredentialOperationStage.ProvisioningPending))
            return ConfiguredTerminal("local_bootstrap_authority_invalid", "Local bootstrap authority is invalid.");

        if (bootstrap is not null
            && (bootstrap.Status != InstanceBootstrapStatus.Pending
                || bootstrap.Mode != InstanceBootstrapMode.Interactive))
        {
            const string message = "Instance onboarding is not available for interactive completion.";
            return Admission.Terminal(
                BaseCommandResponse.Validation<Guid>([message], message),
                input.DeploymentMode,
                "instance_onboarding_complete");
        }

        return Admission.Allow(
            input.Settings!,
            input.SiteProfile!,
            input.DeploymentMode,
            "instance_onboarding_complete");
    }

    private async Task<Admission> AdmitConfiguredAsync(
        CompletionInput input,
        InstanceBootstrapState? bootstrap,
        ConfiguredAdministratorBootstrapBinding? enrollmentBinding,
        CancellationToken cancellationToken)
    {
        ProviderAccountKey account = input.LocalBinding?.AccountKey ?? input.ConfiguredCommand!.AuthenticatedAccount;
        ConfiguredAdministratorBootstrapBinding? binding = enrollmentBinding;
        if (binding is null)
        {
            var provider = configuredProviders.SingleOrDefault();
            if (provider is null)
                return ConfiguredTerminal(
                    "configured_administrator_provider_unavailable",
                    "Configured administrator claim is unavailable.");
            binding = await provider.GetVerifiedBindingAsync(account, cancellationToken);
        }
        if (binding is null || binding.AccountKey != account)
        {
            return ConfiguredTerminal(
                "configured_administrator_claim_mismatch",
                "Configured administrator claim did not match.");
        }

        if (binding.AccountKey.ProviderKind == AuthenticationProviderKind.Local
            && bootstrap?.Status != InstanceBootstrapStatus.Completed)
        {
            LocalCredentialOperationReceipt? receipt = input.LocalCredential?.Receipt;
            if (receipt is null || receipt.OperationId != bootstrap?.Id
                || receipt.Kind != LocalCredentialOperationKind.Create
                || receipt.Stage != LocalCredentialOperationStage.ProvisioningPending
                || receipt.LocalSubjectId != input.UserId || receipt.InitiatingApplicationUserId != input.UserId
                || binding.AccountKey.Value != input.UserId.ToString("D") || input.LocalCredential!.EmailVerified != true)
                return ConfiguredTerminal("local_bootstrap_authority_invalid", "Local bootstrap authority is invalid.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        List<UserExternalLogin> currentLogins = await externalLoginRepository.GetByUser(input.UserId);
        cancellationToken.ThrowIfCancellationRequested();
        if (currentLogins.Any(login => login.AuthenticationProviderId == (int)AuthenticationProviderKind.Local))
        {
            UserExternalLogin? configuredLogin = await externalLoginRepository.GetByProviderAndKey(
                account);
            cancellationToken.ThrowIfCancellationRequested();
            if (configuredLogin is null || configuredLogin.UserId != input.UserId
                || configuredLogin.AuthenticationProviderId != (int)account.ProviderKind
                || !string.Equals(configuredLogin.ProviderKey, account.Value, StringComparison.Ordinal))
            {
                return ConfiguredTerminal(
                    code: "configured_administrator_claim_conflict",
                    message: "Configured administrator claim requires a current explicit account binding.");
            }
        }

        if (bootstrap?.Status == InstanceBootstrapStatus.Completed)
        {
            bool sameClaim = bootstrap.Mode == InstanceBootstrapMode.ConfiguredAdministrator
                && bootstrap.ProviderKind == binding.AccountKey.ProviderKind
                && bootstrap.Generation == binding.Generation
                && bootstrap.CompletedByUserId == input.UserId
                && string.Equals(
                    bootstrap.CompletedIdentityFingerprint,
                    binding.IdentityFingerprint,
                    StringComparison.Ordinal);
            return sameClaim
                ? Admission.Terminal(
                    BaseCommandResponse.Success(
                        bootstrap.Id,
                        "Configured instance administrator already claimed."),
                    binding.Settings.DeploymentMode,
                    "configured_instance_administrator_claim",
                    reconcilePostCommit: true)
                : ConfiguredTerminal(
                    "configured_administrator_claim_conflict",
                    "Configured administrator claim conflicts with completed onboarding.");
        }

        if (bootstrap is null
            || bootstrap.Status != InstanceBootstrapStatus.Pending
            || bootstrap.Mode != InstanceBootstrapMode.ConfiguredAdministrator
            || bootstrap.ProviderKind != binding.AccountKey.ProviderKind
            || bootstrap.ProviderKind != account.ProviderKind
            || bootstrap.Generation != binding.Generation
            || !string.Equals(
                bootstrap.SelectorFingerprint,
                binding.IdentityFingerprint,
                StringComparison.Ordinal))
        {
            return ConfiguredTerminal(
                "configured_administrator_claim_mismatch",
                "Configured administrator claim did not match.");
        }

        CompleteInstanceOnboardingRequest settings = binding.Settings;
        if (string.IsNullOrWhiteSpace(settings.SiteProfile.SiteName)
            && !string.IsNullOrWhiteSpace(settings.InstanceName))
        {
            settings.SiteProfile.SiteName = settings.InstanceName;
        }

        var validator = new CompleteInstanceOnboardingRequestValidator();
        var validation = await validator.ValidateAsync(settings, cancellationToken);
        if (!validation.IsValid)
        {
            return ConfiguredTerminal(
                "configured_administrator_configuration_invalid",
                "Configured administrator onboarding is invalid.");
        }

        SelfHostOnboardingProfileDto siteProfile =
            InstanceOnboardingProfileSettingHelpers.Normalize(
                settings.SiteProfile,
                settings.InstanceName);
        return Admission.Allow(
            settings,
            siteProfile,
            settings.DeploymentMode,
            "configured_instance_administrator_claim",
            binding);
    }

    private static Admission ConfiguredTerminal(string code, string message) =>
        Admission.Terminal(
            ConfiguredFailure(code, message),
            default,
            "configured_instance_administrator_claim");

    private static BaseCommandResponse<Guid> ConfiguredFailure(string code, string message) =>
        BaseCommandResponse.Failure<Guid>(code, message);

    private async Task<User> CreateUserAsync(
        CompletionInput input,
        ConfiguredAdministratorProfile? administratorProfile,
        Guid? tenantId,
        CancellationToken cancellationToken)
    {
        var evidence = input.InteractiveCommand?.AuthorityEvidence ?? input.ConfiguredCommand?.AuthorityEvidence;
        string email = (input.LocalCredential?.Email ?? administratorProfile?.Email ?? evidence?.Email ?? input.Email ?? string.Empty).Trim().ToLowerInvariant();
        string? suppliedFirstName = input.LocalCredential?.FirstName ?? administratorProfile?.FirstName ?? input.FirstName;
        string? suppliedLastName = input.LocalCredential?.LastName ?? administratorProfile?.LastName ?? input.LastName;
        string firstName = string.IsNullOrWhiteSpace(suppliedFirstName)
            ? "User"
            : suppliedFirstName.Trim();
        string lastName = string.IsNullOrWhiteSpace(suppliedLastName)
            ? string.Empty
            : suppliedLastName.Trim();
        AuthenticationProviderKind providerKind;
        string provider;
        string providerKey;
        bool emailVerified;

        if (input.LocalCredential is not null)
        {
            providerKind = AuthenticationProviderKind.Local;
            provider = providerKind.ToAuthenticationProviderCode();
            providerKey = input.UserId.ToString("D");
            emailVerified = input.LocalCredential.EmailVerified;
        }
        else if (input.ConfiguredCommand is not null)
        {
            providerKind = input.ConfiguredCommand.AuthenticatedAccount.ProviderKind;
            provider = providerKind.ToAuthenticationProviderCode();
            providerKey = input.ConfiguredCommand.AuthenticatedAccount.Value;
            emailVerified = evidence?.EmailVerified ?? input.ConfiguredCommand.EmailVerified ?? false;
        }
        else
        {
            CompleteInstanceOnboardingCommand command = input.InteractiveCommand!;
            string providerCode = string.IsNullOrWhiteSpace(command.AuthProvider)
                ? AuthSchemeNames.Keycloak.ToLowerInvariant()
                : command.AuthProvider.Trim().ToLowerInvariant();
            providerKind = providerCode.ParseAuthenticationProviderKind();
            provider = providerKind.ToAuthenticationProviderCode();
            providerKey = string.IsNullOrWhiteSpace(command.AuthProviderId)
                ? input.UserId.ToString()
                : command.AuthProviderId.Trim();
            emailVerified = evidence?.EmailVerified ?? input.EmailVerified ?? false;
        }

        if (await privacyErasure.ExistsBySubjectAsync(input.UserId, cancellationToken))
            throw new InvalidOperationException("Erased identity metadata cannot be recreated.");
        var account = new ProviderAccountKey(providerKind, providerKey);
        bool canClaim = providerKind == AuthenticationProviderKind.Local;
        if (!canClaim)
        {
            var resolution = await identityResolver.ResolveAsync(account, evidence, cancellationToken);
            if (resolution.Decision == Explore.Domain.Services.Identity.IdentityCorrelationDecision.RecoveryRequired)
                throw new InvalidOperationException("Identity metadata requires account recovery.");
            canClaim = resolution.CanClaimVerifiedEmail;
        }
        string? identityEmail = (input.LocalCredential?.Email ?? evidence?.Email)?.Trim().ToLowerInvariant();
        if (canClaim && emailVerified && !string.IsNullOrWhiteSpace(identityEmail)
            && await identityEmails.GetByNormalizedEmailAsync(identityEmail, cancellationToken) is { } claim
            && claim.UserId != input.UserId)
            throw new InvalidOperationException("Identity address requires account recovery.");

        var user = new User
        {
            Id = input.UserId,
            Pii = new UserPii
            {
                Email = email,
                FirstName = firstName,
                LastName = lastName
            },
            EmailVerified = emailVerified
        };
        user = await userRepository.Create(user);

        await actorRepository.Create(new Actor
        {
            Id = input.LocalCredential?.Receipt.PersonalActorId ?? input.PersonalActorId,
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            Pii = new ActorPii { DisplayName = $"{firstName} {lastName}".Trim() },
            Description = null,
            UserId = user.Id
        });
        UserExternalLogin login = await externalLoginRepository.Create(new UserExternalLogin
        {
            Id = input.LocalCredential?.Receipt.ExternalLoginId ?? input.ExternalLoginId,
            UserId = user.Id,
            User = user,
            AuthenticationProviderId = (int)providerKind,
            AuthenticationProvider = null!,
            ProviderKey = providerKey,
            ProviderDisplayName = provider
        });
        await identityEmailSynchronization.ExecuteAsync(user.Id, login,
            new Explore.Application.Services.IdentityEmailObservation(identityEmail, emailVerified, canClaim,
                input.IdentityClaimId, input.IdentityEvidenceId, input.CompletedAt), cancellationToken);
        return user;
    }

    private static TenantCreationRequest PrepareDefaultTenant(
        string displayName, Guid actorUserId, DateTime occurredAt)
    {
        TenantSettingsDocument branding = TenantBrandingSettingsDocumentDefaults.Create(
            PlatformDefaults.DefaultTenantId,
            displayName);
        TenantSettingsDocument identity = TenantDirectoryOperatorIdentityDocumentDefaults.Create(
            PlatformDefaults.DefaultTenantId);
        return new TenantCreationRequest(
                PlatformDefaults.DefaultTenantId,
                PlatformDefaults.DefaultTenantName,
                PlatformDefaults.DefaultTenantSlug,
                (int)TenantStatusEnum.Provisioning,
                actorUserId,
                occurredAt,
                new TenantBrandingDocumentSeed(
                    Guid.CreateVersion7(),
                    branding.SchemaVersion,
                    branding.DefaultsVersion,
                    branding.PayloadJson),
                new TenantDirectoryOperatorIdentityDocumentSeed(
                    Guid.CreateVersion7(),
                    identity.SchemaVersion,
                    identity.DefaultsVersion,
                    identity.PayloadJson));

    }

    private async Task EnsurePlatformAdministratorAsync(Guid userId)
    {
        Role? role = await roleRepository.GetByMasterCodeAsync("platform.admin")
            ?? await roleRepository.GetByIdAsync((int)RoleEnum.Admin);
        if (role is null)
        {
            throw new InvalidOperationException(
                "Critical system error: Platform Admin role not found in database.");
        }
        if (role.Scope != RoleScopeEnum.Platform)
        {
            throw new InvalidOperationException(
                $"Critical system error: Role '{role.MasterCode}' has incorrect scope {role.Scope}. Expected Platform.");
        }
        if (await platformRoleRepository.GetByUserAndRole(userId, role.Id) is not null)
        {
            return;
        }

        await platformRoleRepository.Create(new PlatformUserRole
        {
            UserId = userId,
            User = null!,
            RoleId = role.Id,
            Role = null!,
            GrantedAt = DateTime.UtcNow,
            GrantedBy = userId
        });
    }

    private static void AddDeploymentMode(List<SystemSetting> writes, DeploymentMode mode) =>
        writes.Add(new SystemSetting
        {
            SettingKey = GovernanceSettingKeys.Deployment.Mode,
            Value = JsonSerializer.Serialize(mode.ToString()),
            ValueType = SettingValueType.String,
            IsLocked = true,
            Category = "System",
            DisplayOrder = 1,
            Description = "Deployment mode of the application",
            AllowedValues = "[\"SingleTenant\", \"MultiTenant\"]",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });

    private void AddSiteProfile(
        List<SystemSetting> writes,
        SelfHostOnboardingProfileDto siteProfile,
        bool singleTenant)
    {
        InstanceOnboardingProfileSettingHelpers.AddSettings(writes, siteProfile, configuration);
        if (singleTenant)
        {
            AddSingleTenantPublicExperienceDefaults(writes, siteProfile.SiteName);
        }
    }

    private static void AddAdministrationAccess(
        List<SystemSetting> writes,
        CompleteInstanceOnboardingRequest settings,
        bool singleTenant)
    {
        if (singleTenant
            || !settings.AdministrationAccessMode.Equals(
                CompleteInstanceOnboardingRequest.DedicatedAdminHostAdministrationAccess,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string? adminHost = NormalizeOptionalHost(settings.AdminHost);
        if (!string.IsNullOrWhiteSpace(adminHost))
        {
            AddSetting(
                writes,
                GovernanceSettingKeys.Domains.AdminHost,
                JsonSerializer.Serialize(adminHost),
                SettingValueType.String,
                "Domains",
                2,
                "Dedicated admin/control-plane host for multi-tenant operator access");
        }
    }

    private static void AddSingleTenantPublicExperienceDefaults(List<SystemSetting> writes, string siteName)
    {
        AddSetting(
            writes,
            GovernanceSettingKeys.PublicExperience.Mode,
            JsonSerializer.Serialize(PublicExperienceMode.DiscoveryCentric.ToString()),
            SettingValueType.String,
            "PublicExperience",
            1,
            "Anonymous public experience posture");
        AddSetting(
            writes,
            GovernanceSettingKeys.PublicExperience.EventCatalogLabel,
            JsonSerializer.Serialize("Events"),
            SettingValueType.String,
            "PublicExperience",
            2,
            "Display label for the public event catalog entry point");
        AddSetting(
            writes,
            GovernanceSettingKeys.Routing.DefaultPublicHomePage,
            JsonSerializer.Serialize("EventList"),
            SettingValueType.String,
            "Routing",
            1,
            "Default anonymous public home page");

        var blocks = new PublicExperienceHomeBlocksConfig(
            Blocks: [new PublicExperienceHomeBlockConfig(
                Id: "hero",
                Kind: PublicExperienceHomeBlockKind.Hero,
                Title: siteName,
                Subtitle: "Discover upcoming events.",
                LinkText: "Browse events",
                LinkUrl: "/events",
                SortOrder: 0)]);
        AddSetting(
            writes,
            GovernanceSettingKeys.PublicExperience.HomeBlocks,
            JsonSerializer.Serialize(blocks),
            SettingValueType.Json,
            "PublicExperience",
            3,
            "Versioned public home block configuration document");

        var ctas = new PublicExperienceCtasConfig(
            Ctas: [new PublicExperienceCtaConfig(
                Id: "browse-events",
                Label: "Browse events",
                Url: "/events",
                Placement: PublicExperienceCtaPlacement.Hero,
                Style: PublicExperienceCtaStyle.Primary,
                SortOrder: 0)]);
        AddSetting(
            writes,
            GovernanceSettingKeys.PublicExperience.Ctas,
            JsonSerializer.Serialize(ctas),
            SettingValueType.Json,
            "PublicExperience",
            4,
            "Versioned public call-to-action configuration document");
    }

    private static void AddSetting(
        List<SystemSetting> writes,
        string key,
        string value,
        SettingValueType valueType,
        string category,
        int displayOrder,
        string description) =>
        writes.Add(new SystemSetting
        {
            SettingKey = key,
            Value = value,
            ValueType = valueType,
            IsLocked = false,
            Category = category,
            DisplayOrder = displayOrder,
            Description = description,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });

    private static string? NormalizeOptionalHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        string trimmed = value.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return uri.Host.Trim().ToLowerInvariant();
        }
        return trimmed
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim('/')
            .ToLowerInvariant();
    }

    // Both providers must round-trip the exact time in the persisted completion receipt.
    private static DateTime CompletionInstant()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    private sealed record CompletionInput(
        CompleteInstanceOnboardingCommand? InteractiveCommand,
        ClaimConfiguredInstanceAdministratorCommand? ConfiguredCommand,
        CompleteInstanceOnboardingRequest? Settings,
        SelfHostOnboardingProfileDto? SiteProfile,
        DeploymentMode DeploymentMode,
        DateTime CompletedAt,
        Guid BootstrapId,
        Guid ExternalLoginId,
        LocalCredentialProvisioningSnapshot? LocalCredential = null,
        ConfiguredAdministratorBootstrapBinding? LocalBinding = null)
    {
        public ILocalBootstrapReceiptLease? LocalReceiptLease { get; init; }
        public bool WithinEnrollment { get; init; }
        public Guid PersonalActorId { get; } = Guid.CreateVersion7();
        public Guid IdentityClaimId { get; } = Guid.CreateVersion7();
        public Guid IdentityEvidenceId { get; } = Guid.CreateVersion7();
        public bool IsConfigured => ConfiguredCommand is not null || LocalBinding is not null;
        public Guid UserId => LocalCredential?.Receipt.LocalSubjectId ?? InteractiveCommand?.UserId ?? ConfiguredCommand!.UserId;
        public string? Email => InteractiveCommand?.Email ?? ConfiguredCommand?.Email;
        public string? FirstName => InteractiveCommand?.FirstName ?? ConfiguredCommand?.FirstName;
        public string? LastName => InteractiveCommand?.LastName ?? ConfiguredCommand?.LastName;
        public bool? EmailVerified => InteractiveCommand?.EmailVerified ?? ConfiguredCommand?.EmailVerified;
        public ProviderAccountKey AccountKey => LocalCredential is not null
            ? new(AuthenticationProviderKind.Local, UserId.ToString("D"))
            : LocalBinding?.AccountKey ?? ConfiguredCommand?.AuthenticatedAccount
                ?? InteractiveCommand?.AuthorityEvidence?.AccountKey
                ?? new ProviderAccountKey(
                    (string.IsNullOrWhiteSpace(InteractiveCommand!.AuthProvider)
                        ? AuthSchemeNames.Keycloak.ToLowerInvariant()
                        : InteractiveCommand.AuthProvider.Trim().ToLowerInvariant()).ParseAuthenticationProviderKind(),
                    string.IsNullOrWhiteSpace(InteractiveCommand.AuthProviderId)
                        ? UserId.ToString() : InteractiveCommand.AuthProviderId.Trim());

        public static CompletionInput Interactive(
            CompleteInstanceOnboardingCommand command,
            DeploymentMode mode,
            SelfHostOnboardingProfileDto profile) =>
            new(command, null, command.Settings, profile, mode, CompletionInstant(),
                Guid.CreateVersion7(), Guid.CreateVersion7());

        public static CompletionInput Configured(
            ClaimConfiguredInstanceAdministratorCommand command) =>
            new(null, command, null, null, default, CompletionInstant(),
                Guid.CreateVersion7(), Guid.CreateVersion7());
    }

    private sealed record Admission(
        CompleteInstanceOnboardingRequest? Settings,
        SelfHostOnboardingProfileDto? SiteProfile,
        DeploymentMode DeploymentMode,
        string AuditOperation,
        ConfiguredAdministratorBootstrapBinding? Binding,
        BaseCommandResponse<Guid>? Response,
        bool ReconcilePostCommit)
    {
        public static Admission Allow(
            CompleteInstanceOnboardingRequest settings,
            SelfHostOnboardingProfileDto profile,
            DeploymentMode mode,
            string operation,
            ConfiguredAdministratorBootstrapBinding? binding = null) =>
            new(settings, profile, mode, operation, binding, null, false);

        public static Admission Terminal(
            BaseCommandResponse<Guid> response,
            DeploymentMode mode,
            string operation,
            bool reconcilePostCommit = false) =>
            new(null, null, mode, operation, null, response, reconcilePostCommit);
    }

    private sealed record PersistenceOutcome(
        BaseCommandResponse<Guid> Response,
        bool RequiresPostCommitReconciliation,
        DeploymentMode DeploymentMode,
        string AuditOperation);
}
