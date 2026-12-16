using System.Runtime.ExceptionServices;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Services;
using Explore.Application.Authentication;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Features.InstanceOnboarding.Services;
using Explore.Application.Features.Users.Requests.Commands;
using Explore.Application.Responses;
using Explore.Application.Exceptions;
using Explore.Application.Contracts.Operations;
using Explore.Application.Services;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Domain.Services.Identity;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;


namespace Explore.Application.Features.Users.Handlers.Commands;

public class SyncUserCommandHandler : ICommandHandler<SyncUserCommand, BaseCommandResponse<Guid>>
{
    private readonly IUserRepository _userRepository;
    private readonly IUserExternalLoginRepository _userExternalLoginRepository;
    private readonly IIdentityAccountResolver _identityAccountResolver;
    private readonly IUserIdentityEmailRepository _identityEmails;
    private readonly IdentityEmailSynchronizationOperation _identityEmailSynchronization;
    private readonly IActorRepository _actorRepository;
    private readonly ITenantContextAccessor _tenantContext;
    private readonly ITenantLifecycleAccessService _lifecycle;
    private readonly IIdentitySynchronizationBootstrapReader _bootstrapReader;
    private readonly InstanceOnboardingCompletionOperation _onboardingCompletion;
    private readonly HybridCache _cache;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<SyncUserCommandHandler> _logger;
    private readonly PrivacyIdentityFenceOperation _identityFence;
    private readonly IEventDiscoveryEnrollmentGate _enrollmentGate;
    private readonly IHumanSecuritySourceGate _humanGate;
    private readonly IVisitorAccessCapabilityResolver _visitorAccess;
    private readonly ISettingMutationLock _settingMutationLock;
    private readonly IIdentityEmailMirrorWriter _emailMirrorWriter;
    private readonly ConfiguredSetupSelection? _setupSelection;

    public SyncUserCommandHandler(
        IUserRepository userRepository,
        IUserExternalLoginRepository userExternalLoginRepository,
        IIdentityAccountResolver identityAccountResolver,
        IUserIdentityEmailRepository identityEmails,
        IdentityEmailSynchronizationOperation identityEmailSynchronization,
        IActorRepository actorRepository,
        ITenantContextAccessor tenantContext,
        ITenantLifecycleAccessService lifecycle,
        IIdentitySynchronizationBootstrapReader bootstrapReader,
        InstanceOnboardingCompletionOperation onboardingCompletion,
        HybridCache cache,
        IUnitOfWork unitOfWork,
        ILogger<SyncUserCommandHandler> logger,
        PrivacyIdentityFenceOperation identityFence,
        IEventDiscoveryEnrollmentGate enrollmentGate,
        IHumanSecuritySourceGate humanGate,
        IVisitorAccessCapabilityResolver visitorAccess,
        ISettingMutationLock settingMutationLock,
        IIdentityEmailMirrorWriter emailMirrorWriter,
        ConfiguredSetupSelection? setupSelection = null)
    {
        _userRepository = userRepository;
        _userExternalLoginRepository = userExternalLoginRepository;
        _identityAccountResolver = identityAccountResolver;
        _identityEmails = identityEmails;
        _identityEmailSynchronization = identityEmailSynchronization;
        _actorRepository = actorRepository;
        _tenantContext = tenantContext;
        _lifecycle = lifecycle;
        _bootstrapReader = bootstrapReader;
        _onboardingCompletion = onboardingCompletion;
        _cache = cache;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _identityFence = identityFence;
        _enrollmentGate = enrollmentGate;
        _humanGate = humanGate;
        _visitorAccess = visitorAccess;
        _settingMutationLock = settingMutationLock;
        _emailMirrorWriter = emailMirrorWriter;
        _setupSelection = setupSelection;
    }

    public async Task<BaseCommandResponse<Guid>> ExecuteAsync(SyncUserCommand request, CancellationToken cancellationToken = default)
    {
        if (_setupSelection is null || request.AccountKey.ProviderKind != AuthenticationProviderKind.Keycloak)
            return await SynchronizeAsync(request, cancellationToken);
        var tenantId = _tenantContext.TenantId;
        await using var selected = await _setupSelection.SelectAsync(request.AccountKey,
            tenantId.GetValueOrDefault(), request.EnrollmentPrincipal, cancellationToken);
        var owner = selected?.Keycloak ?? this;
        if (owner._tenantContext.TenantId != tenantId)
            throw new UnauthorizedAccessException("The selected synchronization tenant changed.");
        return await owner.SynchronizeAsync(request, cancellationToken);
    }

    private async Task<BaseCommandResponse<Guid>> SynchronizeAsync(SyncUserCommand request, CancellationToken cancellationToken)
    {
        IAsyncDisposable? human = null;
        IAsyncDisposable? enrollment = null;
        BaseCommandResponse<Guid>? result = null;
        Exception? primary = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Local execution may already own both gates before its receipt transaction.
            // Other Sync callers establish custody before any source or identity observation.
            if (!_humanGate.TryRequireCurrent())
            {
                if (_enrollmentGate.TryRequireCurrent())
                    throw new InvalidOperationException("discovery_source_gate_order_invalid");
                human = await _humanGate.AcquireAsync(cancellationToken);
            }
            if (!_enrollmentGate.TryRequireCurrent())
                enrollment = await _enrollmentGate.AcquireAsync(cancellationToken);
            _humanGate.RequireCurrent();
            _enrollmentGate.RequireCurrent();
            result = request.AccountKey.ProviderKind == AuthenticationProviderKind.Local
                ? await _identityFence.ExecuteEnrollmentAsync(
                    request.AccountKey, token => ExecuteUnderFenceAsync(request, token), cancellationToken)
                : await _settingMutationLock.ExecuteOrderedGroupsAsync(
                    [VisitorAccessCapabilityResolver.AuthoritySettingKeys],
                    leaseToken => _identityFence.ExecuteEnrollmentAsync(
                        request.AccountKey, token => ExecuteUnderFenceAsync(request, token), leaseToken),
                    cancellationToken);
            _humanGate.RequireCurrent();
            _enrollmentGate.RequireCurrent();
        }
        catch (Exception failure)
        {
            primary = failure;
        }
        List<Exception> failures = [];
        if (primary is not null) failures.Add(primary);
        foreach (IAsyncDisposable? owned in new[] { enrollment, human })
        {
            if (owned is null) continue;
            try { await owned.DisposeAsync(); }
            catch (Exception cleanup) { failures.Add(cleanup); }
        }
        if (primary is HumanMutationOutcomeUnknownException
            || primary is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            if (failures.Count == 1) ExceptionDispatchInfo.Capture(primary).Throw();
            var aggregate = new AggregateException("Synchronization and owned gate cleanup failures.", failures);
            if (primary is HumanMutationOutcomeUnknownException)
                throw new HumanMutationOutcomeUnknownException(aggregate);
            throw aggregate;
        }
        if (failures.Count != 0)
        {
            return BaseCommandResponse.Failure<Guid>(
                "identity_enrollment_unavailable", "Identity enrollment is unavailable.");
        }
        return result ?? throw new InvalidOperationException("Synchronization produced no outcome.");
    }

    private async Task<BaseCommandResponse<Guid>> ExecuteUnderFenceAsync(SyncUserCommand request, CancellationToken cancellationToken)
    {
        var userDto = request.UserDto;

        try
        {
            ProviderAccountKey accountKey = request.AccountKey;
            AuthenticationProviderKind providerKind = accountKey.ProviderKind;
            if ((request.LocalLifecycleSynchronization is not null && providerKind != AuthenticationProviderKind.Local)
                || (request.AuthorityEvidence is not null && request.AuthorityEvidence.AccountKey != accountKey)
                || (!string.IsNullOrWhiteSpace(userDto.AuthProvider)
                    && userDto.AuthProvider.ParseAuthenticationProviderKind() != providerKind))
            {
                return BaseCommandResponse.Validation<Guid>(
                    ["Provider account authority is invalid."],
                    "Provider account authority is invalid.");
            }

            var email = NormalizeEmail(request.AuthorityEvidence?.Email ?? userDto.Email);
            bool? emailVerified = request.AuthorityEvidence?.EmailVerified ?? userDto.EmailVerified;

            var existingLogin = await _userExternalLoginRepository.GetByProviderAndKey(accountKey);
            if (providerKind == AuthenticationProviderKind.Local)
            {
                if (!await HasValidLocalBindingAsync(accountKey, userDto.Id, existingLogin, cancellationToken,
                        request.LocalLifecycleSynchronization))
                    return ExplicitBindingRequired();
            }
            else if (existingLogin is null && userDto.Id != Guid.Empty
                && await IsLocalOwnedAsync(userDto.Id, cancellationToken))
            {
                return ExplicitBindingRequired();
            }

            IdentitySynchronizationBootstrapState? bootstrap = await _bootstrapReader.GetCurrentAsync(cancellationToken);
            // Local synchronization has already proved a current explicit binding above; its login
            // and lifecycle callbacks remain available privately. External signup has no such authority.
            if (providerKind != AuthenticationProviderKind.Local
                && !await _lifecycle.IsPublicAsync(_tenantContext.TenantId, cancellationToken)
                && (bootstrap is not
                {
                    Mode: InstanceBootstrapMode.ConfiguredAdministrator,
                    Status: InstanceBootstrapStatus.Pending or InstanceBootstrapStatus.Completed
                }
                || !await _lifecycle.CanAttemptConfiguredAdministratorSyncAsync(_tenantContext.TenantId, cancellationToken)))
            {
                return BaseCommandResponse.Failure<Guid>(
                    "tenant_lifecycle_unavailable", "Tenant is not available for user synchronization.");
            }

            Guid? completedLoginId = null;
            bool completedLocalBinding = providerKind == AuthenticationProviderKind.Local
                && bootstrap is
                {
                    Mode: InstanceBootstrapMode.ConfiguredAdministrator,
                    Status: InstanceBootstrapStatus.Completed,
                    CompletedByUserId: not null
                }
                && existingLogin is not null;

            if (request.LocalLifecycleSynchronization is null && !completedLocalBinding && bootstrap is
                {
                    Mode: InstanceBootstrapMode.ConfiguredAdministrator
                })
            {
                if (bootstrap.ProviderKind != providerKind)
                {
                    return BaseCommandResponse.Failure<Guid>(
                        "configured_administrator_claim_mismatch",
                        "Configured administrator claim did not match.");
                }

                Guid claimUserId = existingLogin?.UserId
                    ?? Guid.CreateVersion7();
                Guid? originalLoginId = existingLogin?.Id;
                BaseCommandResponse<Guid>? claim = await _onboardingCompletion.ClaimConfiguredWithinEnrollmentAsync(
                    new ClaimConfiguredInstanceAdministratorCommand
                    {
                        AuthenticatedAccount = accountKey,
                        EnrollmentTenantId = providerKind == AuthenticationProviderKind.Keycloak ? _tenantContext.TenantId : null,
                        EnrollmentPrincipal = request.EnrollmentPrincipal,
                        AuthorityEvidence = request.AuthorityEvidence,
                        UserId = claimUserId,
                        Email = email,
                        FirstName = userDto.FirstName,
                        LastName = userDto.LastName,
                        EmailVerified = emailVerified
                    },
                    _humanGate, cancellationToken);
                if (claim is null)
                {
                    if (bootstrap.Status != InstanceBootstrapStatus.Completed
                        || originalLoginId is null || claimUserId != bootstrap.CompletedByUserId)
                        return BaseCommandResponse.Failure<Guid>(
                            "configured_administrator_claim_mismatch",
                            "Configured administrator claim did not match.");
                    completedLoginId = originalLoginId;
                }
                else if (bootstrap.Status == InstanceBootstrapStatus.Pending)
                {
                    // The onboarding operation returns its receipt ID; SyncUser returns the account ID.
                    return claim.IsSuccess ? BaseCommandResponse.Success(claimUserId, claim.Message) : claim;
                }
                else if (!claim.IsSuccess)
                {
                    return claim;
                }
            }

            if (providerKind != AuthenticationProviderKind.Local && request.AuthorityEvidence is null)
                return ExplicitBindingRequired();

            if (providerKind == AuthenticationProviderKind.Atproto && string.IsNullOrWhiteSpace(email))
            {
                if (existingLogin == null)
                {
                    const string message =
                        "AT Protocol identity must be explicitly linked to an existing account before sign-in sync without email.";
                    return BaseCommandResponse.Validation<Guid>([message], message);
                }
            }

            IdentityAccountResolution resolution = await _identityAccountResolver.ResolveAsync(
                accountKey, request.AuthorityEvidence, cancellationToken);
            if (resolution.Decision == IdentityCorrelationDecision.RecoveryRequired
                || completedLoginId.HasValue && (resolution.Decision != IdentityCorrelationDecision.ExactBinding
                    || resolution.UserId != bootstrap!.CompletedByUserId))
                return ExplicitBindingRequired();
            Guid? userId = resolution.UserId;

            // IDs generated before lambda — captured via closure for retry safety
            var newUserId = Guid.CreateVersion7();
            var newActorId = Guid.CreateVersion7();
            var loginId = Guid.CreateVersion7();
            var claimId = Guid.CreateVersion7();
            var evidenceId = Guid.CreateVersion7();
            DateTime observedAtUtc = DateTime.UtcNow;

            async Task<BaseCommandResponse<Guid>> SynchronizeAsync(CancellationToken ct)
            {
                IdentityAccountResolution current = await _identityAccountResolver.ResolveAsync(
                    accountKey, request.AuthorityEvidence, ct);
                if (current.Decision == IdentityCorrelationDecision.RecoveryRequired
                    || current.UserId != userId
                    || (resolution.Decision == IdentityCorrelationDecision.ExactBinding
                        && current.Decision != IdentityCorrelationDecision.ExactBinding))
                    return ExplicitBindingRequired();

                Guid? currentUserId = current.UserId;

                UserExternalLogin? currentLogin = await _userExternalLoginRepository.GetByProviderAndKey(accountKey);
                if (completedLoginId.HasValue && currentLogin?.Id != completedLoginId)
                    return ExplicitBindingRequired();
                var observation = new IdentityEmailObservation(
                    email, emailVerified == true,
                    providerKind == AuthenticationProviderKind.Local || current.CanClaimVerifiedEmail,
                    claimId, evidenceId, observedAtUtc);
                ct.ThrowIfCancellationRequested();
                if (providerKind == AuthenticationProviderKind.Local)
                {
                    if (!await HasValidLocalBindingAsync(accountKey, userDto.Id, currentLogin, ct,
                            request.LocalLifecycleSynchronization)
                        || currentUserId is null || currentLogin!.UserId != currentUserId)
                    {
                        return ExplicitBindingRequired();
                    }
                }
                else if (currentLogin is not null && (currentUserId is null || currentLogin.UserId != currentUserId))
                {
                    return ExplicitBindingRequired();
                }
                else if (currentUserId is not null && currentLogin is null && await IsLocalOwnedAsync(currentUserId.Value, ct))
                {
                    return ExplicitBindingRequired();
                }

                if (currentUserId is null && providerKind != AuthenticationProviderKind.Local)
                {
                    if (_tenantContext.TenantId is not Guid targetTenant || targetTenant == Guid.Empty)
                        return BaseCommandResponse.Failure<Guid>(
                            "tenant_required", "A tenant is required for enrollment.");
                    if (!await TenantEnrollmentAdmissionOperation.IsOpenAsync(
                        _visitorAccess, targetTenant, ct).ConfigureAwait(false))
                        return BaseCommandResponse.Failure<Guid>(
                            "registration_closed", "Registration is closed for this tenant.");
                }

                await _identityFence.MatchAndBindAsync(accountKey, currentUserId ?? newUserId, currentLogin?.Id ?? loginId,
                    _tenantContext.TenantId, replacementProvisioning: currentLogin is null, ct);

                if (currentUserId is null)
                {
                    if (observation.CanClaimIdentityEmail && observation.EmailVerified
                        && !string.IsNullOrWhiteSpace(email)
                        && await _identityEmails.GetByNormalizedEmailAsync(email, ct) is not null)
                        return ExplicitBindingRequired();
                    var newUser = new User
                    {
                        Id = newUserId,
                        Pii = new UserPii
                        {
                            Email = email,
                            FirstName = ResolveFirstName(userDto.FirstName),
                            LastName = ResolveLastName(userDto.LastName)
                        },
                        EmailVerified = emailVerified ?? false
                    };

                    var createdUser = await _userRepository.Create(newUser);

                    var actor = new Actor
                    {
                        Id = newActorId,
                        ActorTypeId = (int)ActorTypeEnum.User,
                        ActorType = null!,
                        Pii = new ActorPii
                        {
                            DisplayName = BuildDisplayName(userDto.FirstName, userDto.LastName)
                        },
                        Description = null,
                        UserId = createdUser.Id
                    };

                    await _actorRepository.Create(actor);

                    UserExternalLogin createdLogin = await EnsureExternalLoginLinkInTransactionAsync(
                        createdUser.Id, accountKey, loginId, ct);
                    await _identityEmailSynchronization.ExecuteAsync(createdUser.Id, createdLogin, observation, ct);
                    return BaseCommandResponse.Success(id: createdUser.Id, message: "User synchronized successfully.");
                }
                else
                {
                    await using var mirror = await _emailMirrorWriter.PrepareAsync(currentUserId.Value, ct);
                    UserExternalLogin login = await EnsureExternalLoginLinkInTransactionAsync(
                        currentUserId.Value, accountKey, loginId, ct);
                    IdentityEmailSynchronizationOutcome emailOutcome =
                        await _identityEmailSynchronization.ExecuteAsync(currentUserId.Value, login, observation, ct);
                    await mirror.ApplyAsync(!string.IsNullOrWhiteSpace(email)
                        && emailOutcome != IdentityEmailSynchronizationOutcome.ConflictingOwner ? email : null,
                        emailVerified, ct);

                    return BaseCommandResponse.Success(id: currentUserId.Value,
                        message: emailOutcome == IdentityEmailSynchronizationOutcome.ConflictingOwner
                            ? "Account synchronized; the identity address needs recovery or operator support."
                            : "User synchronized successfully.");
                }
            }

            // Only the internal lifecycle receipt opts into the native store's existing transaction.
            // Both paths execute the same binding recheck and mirror writer; no second persistence boundary.
            var synchronization = request.LocalLifecycleSynchronization is null
                ? await _unitOfWork.ExecuteRecognitionEnrollmentAsync(SynchronizeAsync,
                    _identityFence.EnsureCurrentAsync, cancellationToken)
                : await SynchronizeAsync(cancellationToken);

            if (synchronization.IsSuccess && request.LocalLifecycleSynchronization is null)
                await _identityFence.AfterEnrollmentCommitAsync(
                    () => _cache.RemoveAsync($"user:detail:{synchronization.Id}", cancellationToken).AsTask());
            return synchronization;
        }
        catch (HumanMutationOutcomeUnknownException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _logger.LogError("User synchronization failed.");
            const string message = "User synchronization failed.";
            return BaseCommandResponse.Validation<Guid>([message], message);
        }
    }

    private async Task<bool> HasValidLocalBindingAsync(
        ProviderAccountKey accountKey,
        Guid requestedUserId,
        UserExternalLogin? login,
        CancellationToken cancellationToken,
        LocalIdentityLifecycleSynchronization? lifecycle = null)
    {
        if (!Guid.TryParseExact(accountKey.Value, "D", out Guid subjectId) || subjectId == Guid.Empty
            || !string.Equals(accountKey.Value, subjectId.ToString("D"), StringComparison.Ordinal)
            || (requestedUserId != Guid.Empty && requestedUserId != subjectId)
            || login is null || login.UserId != subjectId
            || login.AuthenticationProviderId != (int)AuthenticationProviderKind.Local
            || !string.Equals(login.ProviderKey, accountKey.Value, StringComparison.Ordinal))
        {
            return false;
        }

        User? user = await _userRepository.GetLocalIdentityBindingAsync(subjectId, cancellationToken);
        return user is { IsDeleted: false, Actor: { IsDeleted: false, IsSuspended: false } }
            && user.Actor.UserId == subjectId
            && user.Actor.ActorTypeId == (int)ActorTypeEnum.User
            && (lifecycle is null || (lifecycle.ApplicationUserId == subjectId
                && requestedUserId == subjectId
                && lifecycle.Operation.ExternalLoginId == login.Id
                && lifecycle.Operation.PersonalActorId == user.Actor.Id));
    }

    private async Task<bool> IsLocalOwnedAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<UserExternalLogin> bindings = await _userExternalLoginRepository.GetByUser(userId);
        cancellationToken.ThrowIfCancellationRequested();
        return bindings.Any(binding => binding.AuthenticationProviderId == (int)AuthenticationProviderKind.Local);
    }

    private static BaseCommandResponse<Guid> ExplicitBindingRequired()
    {
        const string message = "Account synchronization requires recovery through the original sign-in provider or operator support.";
        return BaseCommandResponse.Validation<Guid>(errors: [message], message: message);
    }

    private async Task<UserExternalLogin> EnsureExternalLoginLinkInTransactionAsync(
        Guid userId,
        ProviderAccountKey accountKey,
        Guid loginId,
        CancellationToken ct)
    {
        var existingByProviderAndKey = await _userExternalLoginRepository.GetByProviderAndKey(accountKey);
        if (existingByProviderAndKey != null)
        {
            if (existingByProviderAndKey.UserId != userId)
                throw new InvalidOperationException("This provider identity is already linked to another account.");

            return existingByProviderAndKey;
        }

        var login = new UserExternalLogin
        {
            Id = loginId,
            UserId = userId,
            User = null!,
            AuthenticationProviderId = (int)accountKey.ProviderKind,
            AuthenticationProvider = null!,
            ProviderKey = accountKey.Value,
            ProviderDisplayName = GetProviderDisplayName(accountKey.ProviderKind)
        };

        return await _userExternalLoginRepository.Create(login);
    }

    private static string NormalizeEmail(string? email)
    {
        return string.IsNullOrWhiteSpace(email)
            ? string.Empty
            : email.Trim().ToLowerInvariant();
    }

    private static string ResolveFirstName(string? firstName)
    {
        return string.IsNullOrWhiteSpace(firstName) ? "User" : firstName.Trim();
    }

    private static string ResolveLastName(string? lastName)
    {
        return string.IsNullOrWhiteSpace(lastName) ? string.Empty : lastName.Trim();
    }

    private static string BuildDisplayName(string? firstName, string? lastName)
    {
        return $"{ResolveFirstName(firstName)} {ResolveLastName(lastName)}".Trim();
    }

    private static string GetProviderDisplayName(AuthenticationProviderKind provider)
    {
        return provider switch
        {
            AuthenticationProviderKind.Keycloak => "Keycloak",
            AuthenticationProviderKind.Google => "Google",
            AuthenticationProviderKind.Atproto => "AT Protocol",
            AuthenticationProviderKind.Local => "Local Identity",
            AuthenticationProviderKind.Development => "Development",
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
        };
    }

}
