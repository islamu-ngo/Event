using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Authentication;
using Explore.Application.Features.Authentication.Atproto.Models;
using Explore.Application.Features.Authentication.Atproto.Requests.Commands;
using Explore.Application.Features.Authentication.Atproto.Services;
using Explore.Application.Features.Authentication.Atproto.Validators;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Application.Services;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Application.Contracts.Operations;
using Explore.Application.Responses;
using Microsoft.Extensions.Configuration;

namespace Explore.Application.Features.Authentication.Atproto.Handlers.Commands;

public sealed class BootstrapAtprotoSessionCommandHandler(
    IAtprotoOAuthSecurityGateway securityGateway,
    IAtprotoSessionTokenIssuer tokenIssuer,
    ClaimConfiguredWithinEnrollment claimAdministrator,
    IUserExternalLoginRepository externalLoginRepository,
    IInstanceBootstrapStateReader bootstrapReader,
    IInstanceTenantSettingsReader instanceSettings,
    AtprotoJitAccountProvisioningOperation jitAccountProvisioning,
    AtprotoSubjectOnboardingOperation onboardingOperation,
    IUnitOfWork unitOfWork,
    ISettingMutationLock settingMutationLock,
    IVisitorAccessCapabilityResolver visitorAccessCapabilityResolver,
    ITenantContext tenantContext,
    IConfiguration configuration,
    TimeProvider timeProvider,
    PrivacyIdentityFenceOperation identityFence,
    IAtprotoParticipationMutationFactory participationMutations,
    ITenantUserRepository tenantUsers,
    ConfiguredSetupSelection? setupSelection = null,
    ILinkedAtprotoSignInFactory? linkedSignIn = null,
    IAtprotoEnrollmentFactory? enrollmentFactory = null)
    : ICommandHandler<BootstrapAtprotoSessionCommand, AtprotoSessionBootstrapResult>
{
    public async Task<AtprotoSessionBootstrapResult> ExecuteAsync(
        BootstrapAtprotoSessionCommand request,
        CancellationToken cancellationToken = default)
    {
        var validation = await new BootstrapAtprotoSessionCommandValidator()
            .ValidateAsync(request, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return AtprotoSessionBootstrapResult.Failed("invalid_request");
        }

        var tenantId = tenantContext.TenantId;
        var verification = await securityGateway.VerifyAsync(
            new AtprotoOAuthVerificationInput(
                request.ExpectedDid,
                new Uri(request.ExpectedPdsUri, UriKind.Absolute),
                request.OAuthClientKeyId,
                request.OAuthSessionPayload),
            cancellationToken).ConfigureAwait(false);
        if (verification.Session is not { } verified)
        {
            return AtprotoSessionBootstrapResult.Failed(verification.FailureCode ?? "pds_verification_failed");
        }

        if (verified.Did != request.ExpectedDid)
        {
            return AtprotoSessionBootstrapResult.Failed("pds_identity_mismatch");
        }

        ProviderAccountKey accountKey =
            PlatformIdentityPrincipalExtensions.CreateAtprotoAccountKey(
                verified.Did);
        async Task<AtprotoSessionBootstrapResult> CompleteAsync(IAtprotoSessionScope? scope)
        {
            await using var selected = scope;
            var owner = selected?.Atproto ?? this;
            return await owner.EnrollVerifiedAsync(request, verified, accountKey, tenantId, selected,
                instanceSettings, visitorAccessCapabilityResolver, cancellationToken);
        }

        try
        {
            return await CompleteAsync(await SelectSessionAsync(request, accountKey, tenantId, cancellationToken));
        }
        catch (AccountLinkedBeforeEnrollmentException)
        {
            // The losing request made no writes. Only the exact committed membership may renew its session.
            await using var winner = await SelectLinkedAsync(request, accountKey, tenantId, cancellationToken);
            return winner is null ? AtprotoSessionBootstrapResult.Failed("account_not_linked")
                : await winner.Atproto.EnrollVerifiedAsync(request, verified, accountKey, tenantId, winner,
                    instanceSettings, visitorAccessCapabilityResolver, cancellationToken);
        }
    }

    private async Task<IAtprotoSessionScope?> SelectSessionAsync(BootstrapAtprotoSessionCommand request,
        ProviderAccountKey account, Guid tenantId, CancellationToken token)
    {
        var setup = setupSelection is null ? null
            : await setupSelection.SelectAsync(account, tenantId, request.BridgePrincipal, token);
        if (setup is not null || request.BridgePrincipal is null
            || request.Classification != AtprotoSubjectClassification.Person
            || request.TargetActorId.HasValue || request.ExpectedTargetActorConcurrencyStamp.HasValue)
            return setup;

        if (linkedSignIn is null && enrollmentFactory is null) return null;
        var login = await externalLoginRepository.GetByProviderAndKey(account);
        if (login is not null) return await SelectLinkedAsync(request, account, tenantId, token, login);
        if (enrollmentFactory is null || request.RequiredPendingSetupId.HasValue
            || !await SignupAllowedAsync(visitorAccessCapabilityResolver, tenantId, token))
            return null;
        return await enrollmentFactory.OpenAsync(account, tenantId, request.BridgePrincipal, token);
    }

    private async Task<ILinkedAtprotoSignIn?> SelectLinkedAsync(BootstrapAtprotoSessionCommand request,
        ProviderAccountKey account, Guid tenantId, CancellationToken token, UserExternalLogin? login = null)
    {
        if (linkedSignIn is null || request.BridgePrincipal is null || request.RequiredPendingSetupId.HasValue) return null;
        login ??= await externalLoginRepository.GetByProviderAndKey(account);
        if (!IsExactLinkedLogin(login, account)) return null;
        var membership = await tenantUsers.GetForEnrollmentAsync(tenantId, login!.UserId, token);
        if (membership?.ActorId is null) return null;
        return await linkedSignIn.OpenAsync(account, membership, login, request.BridgePrincipal, token);
    }

    private static async Task<bool> SignupAllowedAsync(IVisitorAccessCapabilityResolver resolver,
        Guid tenantId, CancellationToken token)
    {
        var capability = await resolver.ResolveAsync(tenantId, token);
        return capability.Mode == VisitorAccessMode.FullRegistrationAndAuth
            && capability.SignupDestinations.Any(destination => destination.Provider == AuthenticationProviderKind.Atproto);
    }

    private sealed class AccountLinkedBeforeEnrollmentException : Exception;

    private async Task<AtprotoSessionBootstrapResult> EnrollVerifiedAsync(BootstrapAtprotoSessionCommand request,
        AtprotoVerifiedOAuthSession verified, ProviderAccountKey accountKey, Guid tenantId,
        IAtprotoSessionScope? selected, IInstanceTenantSettingsReader requestSettings,
        IVisitorAccessCapabilityResolver requestAdmission, CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId != tenantId)
            throw new UnauthorizedAccessException("The selected enrollment tenant changed.");
        if (selected is not null && (request.Classification != AtprotoSubjectClassification.Person
            || request.TargetActorId.HasValue || request.ExpectedTargetActorConcurrencyStamp.HasValue))
            return AtprotoSessionBootstrapResult.Failed("classification_conflict");
        var attempt = new ParticipationAttempt(selected, requestAdmission);
        async Task<AtprotoSessionBootstrapResult> EnrollAsync(CancellationToken token)
        {
            // The original request retains ordinary read authority. Sample activation while
            // the selected enrollment holds the visitor policy locks through commit.
            const string enabledKey = GovernanceSettingKeys.Authentication.AtprotoLoginEnabled;
            var (instance, _) = await requestSettings.ReadAsync(null, [enabledKey], token).ConfigureAwait(false);
            string? storedEnabled = instance.SingleOrDefault(setting => setting.SettingKey == enabledKey)?.Value;
            if (!AuthProviderConfigurationService.ResolveAtprotoEnabled(configuration, storedEnabled))
                throw new OnboardingRollbackException("provider_inactive");
            var result = await CompleteVerifiedAsync(request, verified, accountKey, tenantId, attempt, token);
            if (selected is not null && !result.Success)
                throw new OnboardingRollbackException(result.FailureCode);
            return result;
        }
        try
        {
            return await participationMutations.ExecuteEnrollmentAsync(
                gateToken => settingMutationLock.ExecuteOrderedGroupsAsync(
                    [VisitorAccessCapabilityResolver.AuthoritySettingKeys],
                    leaseToken => identityFence.ExecuteEnrollmentAsync(accountKey,
                        token => selected is null ? EnrollAsync(token) : selected.ExecuteAtprotoAsync(EnrollAsync, token),
                        token => attempt.Current?.EnsureCurrentAsync(token) ?? Task.CompletedTask,
                        leaseToken),
                    gateToken), cancellationToken).ConfigureAwait(false);
        }
        catch (OnboardingRollbackException exception)
        {
            return AtprotoSessionBootstrapResult.Failed(exception.FailureCode);
        }
    }

    private async Task<AtprotoSessionBootstrapResult> CompleteVerifiedAsync(
        BootstrapAtprotoSessionCommand request,
        AtprotoVerifiedOAuthSession verified,
        ProviderAccountKey accountKey,
        Guid tenantId,
        ParticipationAttempt attempt,
        CancellationToken cancellationToken)
    {
        var login = await externalLoginRepository
            .GetByProviderAndKey(accountKey).ConfigureAwait(false);
        attempt.Linked?.RequireOriginalLogin(login);
        if (attempt.Enrollment is not null && login is not null)
            throw new AccountLinkedBeforeEnrollmentException();
        InstanceBootstrapState? bootstrap = await bootstrapReader
            .GetCurrent(cancellationToken).ConfigureAwait(false);
        if (attempt.Enrollment is not null && bootstrap is { Status: not InstanceBootstrapStatus.Completed })
            throw new OnboardingRollbackException("account_not_linked");
        if (request.RequiredPendingSetupId is { } pendingId
            && (bootstrap?.Id != pendingId || bootstrap.Status != InstanceBootstrapStatus.Pending
                || bootstrap.Mode != InstanceBootstrapMode.ConfiguredAdministrator
                || bootstrap.ProviderKind != AuthenticationProviderKind.Atproto
                || tenantId != PlatformDefaults.DefaultTenantId || attempt.Linked is not null))
            throw new OnboardingRollbackException("account_not_linked");
        // Pending configured setup admits only its verified claimant. After completion,
        // replay that claim only for its exact linked owner, not unrelated visitors.
        bool configuredAccount = bootstrap?.Mode == InstanceBootstrapMode.ConfiguredAdministrator
            && (bootstrap.Status != InstanceBootstrapStatus.Completed
                || IsExactLinkedLogin(login, accountKey)
                    && bootstrap.CompletedByUserId == login!.UserId);
        if (configuredAccount)
        {
            Guid? originalLoginId = login?.Id;
            Guid? originalUserId = login?.UserId;
            var claim = await claimAdministrator(
                new ClaimConfiguredInstanceAdministratorCommand
                {
                    AuthenticatedAccount = accountKey,
                    EnrollmentTenantId = tenantId,
                    EnrollmentPrincipal = request.BridgePrincipal,
                    UserId = IsExactLinkedLogin(login, accountKey)
                        ? login!.UserId
                        : Guid.CreateVersion7(),
                    Email = configuration["INSTANCE_BOOTSTRAP_ADMIN_EMAIL"],
                    FirstName = configuration["INSTANCE_BOOTSTRAP_ADMIN_FIRST_NAME"],
                    LastName = configuration["INSTANCE_BOOTSTRAP_ADMIN_LAST_NAME"],
                    EmailVerified = false
                },
                cancellationToken).ConfigureAwait(false);

            // A rejected claim has already marked the joined transaction for rollback.
            // Translate the denial only after the outer privacy owner has unwound.
            if (claim is null)
            {
                if (bootstrap?.Status != InstanceBootstrapStatus.Completed
                    || !originalUserId.HasValue || originalUserId != bootstrap.CompletedByUserId)
                    throw new OnboardingRollbackException("account_not_linked");
                configuredAccount = false;
            }
            else if (!claim.IsSuccess)
                throw new OnboardingRollbackException("account_not_linked");

            login = await externalLoginRepository
                .GetByProviderAndKey(accountKey).ConfigureAwait(false);
            if (!IsExactLinkedLogin(login, accountKey)
                || originalLoginId.HasValue && (login!.Id != originalLoginId || login.UserId != originalUserId))
            {
                throw new OnboardingRollbackException("configured_claim_incomplete");
            }
        }

        if (enrollmentFactory is not null && attempt.Enrollment is null && attempt.Setup is null
            && request.Classification == AtprotoSubjectClassification.Person && !IsExactLinkedLogin(login, accountKey))
            throw new OnboardingRollbackException("account_not_linked");

        Guid? linkedLoginId = login?.Id;
        var indexedAt = timeProvider.GetUtcNow().UtcDateTime;
        var jitIds = new AtprotoJitAccountIds(
            login?.UserId ?? Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7());
        BootstrapPersistenceOutcome persistence =
            await unitOfWork.ExecuteRecognitionEnrollmentAsync(
                async transactionToken =>
        {
            attempt.Current = null;
            // Recheck after acquiring authority and starting the convergence snapshot.
            // An exact existing DID binding has login authority independently of signup.
            UserExternalLogin? currentLogin = await externalLoginRepository
                .GetByProviderAndKey(accountKey).ConfigureAwait(false);
            if (linkedLoginId.HasValue && (!IsExactLinkedLogin(currentLogin, accountKey)
                || currentLogin!.Id != linkedLoginId || currentLogin.UserId != jitIds.UserId))
                throw new OnboardingRollbackException("configured_claim_incomplete");
            if (attempt.Enrollment is not null && currentLogin is not null)
                throw new AccountLinkedBeforeEnrollmentException();
            if (!IsExactLinkedLogin(currentLogin, accountKey)
                && !await SignupAllowedAsync(attempt.Admission, tenantId, transactionToken))
                return BootstrapPersistenceOutcome.Failed("account_not_linked");
            attempt.Enrollment?.BindNewAccount(jitIds);

            if (attempt.Linked is null && !configuredAccount && IsExactLinkedLogin(currentLogin, accountKey)
                && await tenantUsers.GetByTenantAndUserAsync(tenantId, currentLogin!.UserId, transactionToken).ConfigureAwait(false) is null
                && !await TenantEnrollmentAdmissionOperation.IsOpenAsync(
                    visitorAccessCapabilityResolver, tenantId, transactionToken).ConfigureAwait(false))
                return BootstrapPersistenceOutcome.Failed("registration_closed");

            if (request.Classification is AtprotoSubjectClassification.Organization or AtprotoSubjectClassification.Group)
                attempt.Current = await participationMutations.AcquireAsync(accountKey,
                    currentLogin?.UserId ?? jitIds.UserId, currentLogin?.Id ?? jitIds.ExternalLoginId,
                    tenantId, transactionToken).ConfigureAwait(false);

            await identityFence.MatchAndBindAsync(accountKey, currentLogin?.UserId ?? jitIds.UserId,
                currentLogin?.Id ?? jitIds.ExternalLoginId,
                tenantId, replacementProvisioning: !IsExactLinkedLogin(currentLogin, accountKey),
                transactionToken).ConfigureAwait(false);

            if (attempt.Linked is { } linked)
            {
                linked.RequireOriginalLogin(currentLogin);
                var (actorId, participationId) = await linked.RefreshAsync(verified, indexedAt, transactionToken);
                await PersistSessionAsync(currentLogin!.UserId, transactionToken);
                return BootstrapPersistenceOutcome.Succeeded(currentLogin.UserId, actorId, participationId);
            }

            AtprotoPlatformAccount? account = attempt.Setup is { } setup
                ? setup.RequireEnrolledAccount(currentLogin ?? throw new OnboardingRollbackException("configured_claim_incomplete"))
                : await jitAccountProvisioning.EnsureAsync(
                    accountKey,
                    jitIds,
                    indexedAt,
                    transactionToken).ConfigureAwait(false);
            if (account is null)
            {
                throw new OnboardingRollbackException("linked_identity_incomplete");
            }

            AtprotoSubjectOnboardingResult onboarding =
                await onboardingOperation.ExecuteAsync(
                request,
                verified,
                account.User,
                account.PersonalActor,
                tenantId,
                indexedAt,
                attempt.Current,
                transactionToken).ConfigureAwait(false);
            if (!onboarding.Success)
            {
                throw new OnboardingRollbackException(onboarding.FailureCode);
            }

            if (attempt.Setup is not null && (onboarding.ParticipationId is null || onboarding.ParticipationId == Guid.Empty))
                throw new OnboardingRollbackException("configured_claim_incomplete");
            if (onboarding.ParticipationId is not null)
                await PersistSessionAsync(account.User.Id, transactionToken);

            return BootstrapPersistenceOutcome.Succeeded(
                account.User.Id,
                onboarding.ActorId!.Value,
                onboarding.ParticipationId);
        },
                async token =>
                {
                    await identityFence.EnsureCurrentAsync(token).ConfigureAwait(false);
                    if (attempt.Enrollment is not null && !await SignupAllowedAsync(attempt.Admission, tenantId, token))
                        throw new OnboardingRollbackException("registration_closed");
                    if (attempt.Current is { } participant) await participant.EnsureCurrentAsync(token).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
        if (!persistence.Success)
        {
            return AtprotoSessionBootstrapResult.Failed(
                persistence.FailureCode);
        }

        var issued = await tokenIssuer
            .IssueAsync(
                persistence.UserId!.Value,
                tenantId,
                verified.Did,
                cancellationToken).ConfigureAwait(false);
        return AtprotoSessionBootstrapResult.Succeeded(
            persistence.UserId.Value,
            persistence.ActorId!.Value,
            persistence.ParticipationId,
            request.Classification,
            issued,
            request.TargetActorId,
            request.ExpectedTargetActorConcurrencyStamp);

        async Task PersistSessionAsync(Guid userId, CancellationToken token)
        {
            var prepared = await securityGateway.PreparePersistenceAsync(verified, tenantId, userId, token);
            await securityGateway.PersistPreparedAsync(prepared, token);
        }
    }

    private static bool IsExactLinkedLogin(UserExternalLogin? login, ProviderAccountKey accountKey) =>
        login is not null
        && login.AuthenticationProviderId == (int)AuthenticationProviderKind.Atproto
        && string.Equals(login.ProviderKey, accountKey.Value, StringComparison.Ordinal);

    private sealed class ParticipationAttempt(IAtprotoSessionScope? selected, IVisitorAccessCapabilityResolver admission)
    {
        public IVisitorAccessCapabilityResolver Admission { get; } = admission;
        public IAtprotoEnrollment? Enrollment { get; } = selected as IAtprotoEnrollment;
        public IConfiguredSetupScope? Setup { get; } = selected as IConfiguredSetupScope;
        public ILinkedAtprotoSignIn? Linked { get; } = selected as ILinkedAtprotoSignIn;
        public IAtprotoParticipationMutation? Current { get; set; }
    }

    private sealed class OnboardingRollbackException(string failureCode) : Exception("AT Protocol onboarding was rolled back.")
    {
        public string FailureCode { get; } = failureCode;
    }

    private sealed record BootstrapPersistenceOutcome(
        bool Success,
        string FailureCode,
        Guid? UserId = null,
        Guid? ActorId = null,
        Guid? ParticipationId = null)
    {
        public static BootstrapPersistenceOutcome Failed(string failureCode) =>
            new(false, failureCode);

        public static BootstrapPersistenceOutcome Succeeded(
            Guid userId,
            Guid actorId,
            Guid? participationId) =>
            new(true, string.Empty, userId, actorId, participationId);
    }
}
