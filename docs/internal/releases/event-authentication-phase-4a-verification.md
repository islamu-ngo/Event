# Authentication deployment startup verification

## Scope

API and Blazor share ordinary configuration binding and startup admission in
`Explore.ServiceDefaults`. Infrastructure and Blazor share the Event-owned
signing JWKS admission boundary in `Explore.Atproto.Transport`. The existing
dispatcher enum projects `none` plus enabled AT Protocol to `Atproto`; Local
credentials and OIDC discovery consult the credential authority independently.
The persistence type ripple preserves the `atproto` identifier and does not
alter queries or native provider contracts. The session-encryption ring is not
a signing JWKS and was not changed.

## Runtime red on unchanged production

Commands ran from the existing Event checkout, with
`TMPDIR=$HOME/.cache/agent-tmp`, `ISLAMU_EXECUTION_PROFILE=constrained`,
`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, and
`DOTNET_GCConserveMemory=5`. The Release build used
`dotnet build tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj -c Release -m:1 -nr:false --no-restore -v quiet`
and exited 0. The runtime command was
`dotnet test --project tests/Event.API.IntegrationTests/Event.API.IntegrationTests.csproj -c Release --no-build -v quiet -- --treenode-filter FILTER --minimum-expected-tests 1`.

- `/*/*/AuthenticationDeploymentStartupTests/*` (startup class selected by the
  original combined filter): six expected refusal tests failed because startup
  returned normally for both hosts. Five positive topology cases passed.
- `/*/*/AtprotoJwtServiceTests/*SingleSigningKey*`: one positive runtime case
  failed because the API rejected the generated single-key JWKS without status.

Logs: `event-4a-red-build.log`, `event-4a-red-test.log`, and
`event-4a-red-jwks-runtime.log` under the constrained scratch directory.

## Post-change Release verification

The same constrained build command, substituting the corresponding
`tests/<project>/<project>.csproj`, passed sequentially for
`Event.API.IntegrationTests`, `Event.Application.UnitTests`,
`Explore.Blazor.IntegrationTests`, and `Event.Persistence.IntegrationTests`.
The Persistence tests were not run. The Infrastructure test project build
failed with CS1705: the cached test reference uses Google.Protobuf 3.35.1
while the Infrastructure assembly requires 3.36.1. No package or lock was
changed. Dispatcher behavior was verified in the API startup slice instead.

The same no-build test command with the following separate selectors passed:

| Test project | TUnit tree selector | Passed |
|---|---|---:|
| Event.API.IntegrationTests | `/*/*/AuthenticationDeploymentStartupTests/*` | 13 |
| Event.API.IntegrationTests | `/*/*/AtprotoJwtServiceTests/*BothKeyConsumers*` | 4 |
| Event.API.IntegrationTests | `/*/*/ConfigurationExtensionsTests/*BindsDedicatedAtproto*` | 2 |
| Event.API.IntegrationTests | `/*/*/AtprotoJwtServiceTests/*MultiAuthSelector*` | 1 |
| Event.Application.UnitTests | `/*/*/AuthenticationDeploymentOptionsValidatorTests/*` | 10 |
| Event.Application.UnitTests | `/*/*/KeycloakConnectionInspectionTests/*` | 11 |
| Explore.Blazor.IntegrationTests | `/*/*/BlazorConfigurationExtensionsTests/*` | 17 |
| Explore.Blazor.IntegrationTests | `/*/*/AtprotoObservabilityPolicyTests/*` | 3 |

These are configuration, validator, signing-key, health, dispatcher and
authentication scheme-selection checks, not live-host sign-in or end-to-end
session verification.

The later locked Release build also passed the full dual-host startup options
class (13) and signing class (11; `event-schema-4a-current-host-checks.log`).
The database-backed fresh-signup case initially failed on a direct settings
read. After the sign-in handler switched to the existing scoped reader,
the same case passed that read and tenant eligibility, then stopped at
`identity_continuity_unavailable` (`event-schema-4a-postgres-scoped-test-only.log`).
The later native diagnostic reproduced that refusal and captured PostgreSQL
`42501` at `ModerationRecognitionErasureRepository.RequireSettledSubjectAsync`
(`event-schema-4a-continuity-finally.log`). This query reads pending recognition
and its material, not provider settings or key material. The temporary test-only
observer was removed. Fresh signup does not pass and the complete database-backed
class is not yet verified.
The disabled linked-login case passed separately (1/1,
`event-schema-4a-scoped-disabled-with-memory.log`). No runtime grants or
recognition checks were changed, and no live provider was used.

The exact Application Release command in the workstream ledger selected
5,367 tests; all passed without skips. The build had 133 warnings and no
errors (`event-schema-4a-current-application-gate.log`). This does not cover
the database-backed API scenarios.

The six no-published-tenant cases passed after the fixture's independent
observation context was used for the zero-write checks
(`event-schema-4a-signup-independent-observation.log`). This confirms refusal
and no persisted account or session for these cases, not successful signup.

On the later locked Release build, the combined selector ran the signing class
only (11/11). The explicit sole-provider selector ran all 14 cases (6 passed,
8 failed, no skips; `event-schema-4a-current-locked-cohort.log`). Five flows
stopped at continuity, two failed in fixture setup or observation, and the
provisioner help check timed out. The native startup gate is not green.

After the fixture-only correction, the Local HTTP refusal and the independent
zero-password/session assertions passed 1/1. The configured administrator
scenario now passes fixture setup but fails during the real claimant operation
with `identity_continuity_unavailable`
(`event-schema-4a-native-setup-observation.log`).

The standalone provisioner help command returned 0 and printed its usage
without mentioning `DATABASE_PASSWORD`
(`event-schema-4a-direct-provisioner-help.log`). It does not open or modify
the database. This result is independent of the two database-backed recovery
scenarios. The exact help test also passed 1/1 with no skips in its warmed
Release fixture (`event-schema-4a-native-help-warm.log`).

## Ownership and exclusions

The Phase 4B owner must migrate `AuthProviderConfigurationService`
(`ProjectVisitorProviders`, `ResolvePrimaryProvider`, and deployment-lock
projections) together with the original deployment snapshots in
`MixedSettingsBatchStore`, `TypedSettingsOriginalStore.Plan`,
`VisitorSettingsOriginalStore`, and `ProviderConfigurationMutationAuthority`.
Those owners were deliberately left intact in the initial startup slice and
handled separately in their respective phases. The database-backed checks used
the repository-owned PostgreSQL test fixture, not a deployed database or an
external provider. No external credentials, publication or deployment were
involved.
