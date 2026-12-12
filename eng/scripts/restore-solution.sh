#!/usr/bin/env bash
# Restores every locked package graph that the build, test and audit jobs of _build-test.yml use.

set -euo pipefail

dotnet restore --locked-mode
dotnet restore eng/security/Event.DataProtection.Operator/Event.DataProtection.Operator.csproj --locked-mode

# Deployment and engineering profiles restore a different graph, so the default graph is restored again after them.
dotnet restore src/Event.Standalone/Event.Standalone.csproj --locked-mode -p:StandaloneContainerPublish=true
dotnet restore eng/moderation/MeasurementLauncher.csproj --locked-mode
dotnet restore eng/tools/InstallAssuranceBrowser.cs --locked-mode
dotnet restore eng/tools/ScaffoldPrimaryMigration.cs --locked-mode
dotnet restore eng/tools/keycloak-lifecycle-grants.cs --locked-mode
dotnet restore --locked-mode

dotnet tool restore
