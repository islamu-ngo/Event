# Third-Party Software Notices and Attribution

> **Audience:** Adopters | Operators | Legal & Compliance Reviewers | Contributors | Distributors
> **Status:** Authoritative third-party attribution and license inventory (derived from committed lockfiles, vendored assets, and container manifests)
> **Owner:** Project Steward | Platform/Ops | Contributor Experience
> **Last Verified:** 2026-12-04
> **Source Anchors:** `LICENSE`, `legal/CLA.md`, `legal/ISLAMU-organizational-use-license.txt`, `Directory.Packages.props`, `src/**/packages.lock.json`, `vendor/secretkit/`, `src/Explore.Blazor/wwwroot/fonts/inter/`, `src/Explore.API/Resources/Fonts/`, `assets/images/adopters/ISLAMU/LICENSE.md`, `assets/images/sponsors/README.md`, `src/*/Dockerfile`, `docker-compose.yml`, `dotnet-tools.json`, `eng/release/toolchain.lock.json`, `ai-bom.v1.json`, `.ci/scripts/validate-dependency-license-policy.cs`

---

## Legal Scope & Non-Relicensing Notice

**ISLAMU Event** is publicly distributed as free and open-source software under the **GNU Affero General Public License v3.0 or later (`AGPL-3.0-or-later`)** (see [`LICENSE`](LICENSE)). Pursuant to the inbound rights granted under the **ISLAMU Contributor License Agreement** ([`legal/CLA.md`](legal/CLA.md)), the Project Steward may also grant a bilateral **ISLAMU Organizational-Use (Anti-SaaS) License** ([`legal/ISLAMU-organizational-use-license.txt`](legal/ISLAMU-organizational-use-license.txt)) via an executed Order Form.

**Boundary of Authority:**

1. Neither `AGPL-3.0-or-later`, [`legal/ISLAMU-organizational-use-license.txt`](legal/ISLAMU-organizational-use-license.txt), nor [`legal/CLA.md`](legal/CLA.md) grants, expands, restricts, supersedes, or relicenses any rights in third-party software, libraries, fonts, container images, services, schemas, or media assets.
2. Every third-party component listed in this document remains governed strictly by its own copyright notices, license terms, warranty disclaimers, and attribution conditions.
3. Under Section 4.3 (*Mandatory Retention of Copyright, License, and Disclaimer Notices*) and Section 5 (*Third-Party Materials*) of [`legal/ISLAMU-organizational-use-license.txt`](legal/ISLAMU-organizational-use-license.txt), as well as under the applicable open-source licenses below, distributors and licensees **must retain intact** all required copyright notices, license texts, upstream `NOTICE` / `THIRD-PARTY-NOTICES` payloads, and disclaimers accompanying redistributed copies.
4. This document is an engineering and compliance attribution record generated from the repository's locked dependency graphs and checked-in assets. It is **not** formal legal advice and does not substitute for release-time container/image Software Bill of Materials (SBOM) verification or qualified legal review for a specific distribution topology.

---

## Table of Contents

1. [Compliance Summary & License Distribution](#1-compliance-summary--license-distribution)
2. [Bundled Fonts, Vendored Packages, Media Assets & Protocol Schemas](#2-bundled-fonts-vendored-packages-media-assets--protocol-schemas)
3. [Shipped Product NuGet Dependencies (`src/` Lockfile Closure)](#3-shipped-product-nuget-dependencies-src-lockfile-closure)
4. [Upstream Embedded Notice Payloads & Mandatory Attributions](#4-upstream-embedded-notice-payloads--mandatory-attributions)
5. [Container Base Images & Supply-Chain SBOM Provenance](#5-container-base-images--supply-chain-sbom-provenance)
6. [Optional Operator-Pulled Services & Runtime Integrations](#6-optional-operator-pulled-services--runtime-integrations)
7. [Development, Testing, Analysis & Release-Engineering Tooling](#7-development-testing-analysis--release-engineering-tooling)
8. [Verification, Maintenance & Governance References](#8-verification-maintenance--governance-references)
9. [Appendix: Complete Verbatim License Texts](#9-appendix-complete-verbatim-license-texts)

---

## 1. Compliance Summary & License Distribution

Following OpenChain (ISO/IEC 5230) compliance-artifact best practices, this document pairs a **complete per-component attribution inventory** (every direct and transitive dependency resolved in committed lockfiles, plus all non-NuGet bundled assets) with a **deduplicated verbatim license appendix** ([Section 9](#9-appendix-complete-verbatim-license-texts)).

### 1.1 Inventory Summary Across All Repository Surfaces

| Surface | Scope | Component Count | Governing License Families |
|---|---|---|---|
| **Shipped Fonts & Typography** | Bundled static web asset & embedded API assembly resource | 2 font families | `OFL-1.1` |
| **Vendored Local NuGet Feed** | `vendor/secretkit/` (copied to `/app/vendor/secretkit` in container images) | 4 `.nupkg` archives | `MIT` (ISLAMU first-party library with retained upstream notices) |
| **Brand, Adopter & Supporter Media** | `assets/images/adopters/ISLAMU/`, `assets/images/sponsors/` | 2 asset groups | `CC-BY-4.0`, `CC0-1.0`, trademark permission (no relicensing) |
| **Protocol Lexicons & Schemas** | `schemas/lexicons/`, `schemas/openapi-*.yaml`, `src/Explore.API/Resources/Quartz/` | 16 files | `MIT OR Apache-2.0`, `MIT`, `AGPL-3.0` (reference schema only), `Apache-2.0` (compatible DDL) |
| **Shipped `src/` NuGet Closure** | 23 `packages.lock.json` files (Standalone, API, Blazor, Client, MigrationService, libraries) | **316** unique package/version pairs | `MIT` (240), `Apache-2.0` (56), `BSD-3-Clause` (9), `PostgreSQL` (4), `Microsoft-.NET-Library` (3), `Apache-2.0 OR MPL-2.0` (1), `MPL-2.0` (1), `Microsoft-SNI-Terms` (1), `Microsoft-EULA` (1) |
| **Dev, Tooling & Test-Only NuGet** | 32 `packages.lock.json` files (`Explore.AppHost`, `Explore.Diagnostic`, `eng/*`, `tests/*`, `.agents/hooks`) | **131** additional package/version pairs | `MIT` (106), `Apache-2.0` (18), `BSD-3-Clause` (2), `BSD-2-Clause` (1), `Apache-2.0 OR MPL-2.0` (1), `Microsoft-.NET-Library` (1), `SONAR-Source-Available-1.0` (1), metadata-missing exception (1) |
| **Local .NET CLI & External Tools** | `dotnet-tools.json`, `eng/release/toolchain.lock.json`, CI/dev assurance tools | 6 tool families | `MIT`, `MIT OR Apache-2.0` (MIT selected), `Apache-2.0`, Chromium/FFmpeg external cache |
| **Container Base Images** | 4 product Dockerfiles (`Event.Standalone`, `Explore.API`, `Explore.Blazor`, `Event.MigrationService`) | 4 digest-pinned base images | `.NET` (`MIT`) + Ubuntu Noble chiseled / Debian OS packages (Buildx SPDX SBOM attested; `/app/LICENSE` and `/app/THIRD-PARTY-NOTICES.md` embedded) |
| **Optional External Services** | `docker-compose.yml`, `Explore.AppHost`, `analytics-bridge.js`, `ai-bom.v1.json` | Operator-pulled only | Separate upstream licenses; **not** bundled or relicensed by ISLAMU |

> **Total Resolved NuGet Closure:** **447** unique `(PackageId, Version)` pairs across all **55** committed `packages.lock.json` files (**316** in shipped `src/` projects: 113 runtime direct, 174 runtime transitive, 4 optional Windows SQL Server SNI runtimes, 25 build/design-time only; plus **131** additional packages exclusive to development, tooling, hooks, and tests).

### 1.2 Key Compliance Highlights & Audit Callouts

- **Weak Copyleft Source-Code Availability (`MPL-2.0`):** `WebPush` `1.0.13` (referenced by `Explore.Infrastructure`) is licensed under the **Mozilla Public License Version 2.0 (`MPL-2.0`)** and distributed unmodified in binary form. In compliance with MPL-2.0 Section 3.2, the complete corresponding Source Code Form is publicly available from the upstream repository at <https://github.com/web-push-libs/web-push-csharp>, and the complete MPL-2.0 license text is reproduced verbatim in [Appendix F](#appendix-f-mozilla-public-license-version-20-mpl-20).
- **Dual-Licensed Component Selection (`Apache-2.0 OR MPL-2.0`):** `RabbitMQ.Client` (`7.2.1` in `src/`, `7.2.2` in tests/tooling) is dual-licensed under `Apache-2.0 OR MPL-2.0`. ISLAMU Event elects and complies with the **`Apache-2.0`** option ([Appendix B](#appendix-b-apache-license-version-20-apache-20)). Similarly, `com.atproto.*` lexicons (`MIT OR Apache-2.0`) and `git-cliff` (`MIT OR Apache-2.0`) are used under their respective permissive terms (`MIT` selected for `git-cliff`).
- **SIL Open Font License 1.1 (`OFL-1.1`):** Both bundled fonts (`Inter` 4.1 and `Noto Sans Arabic`) are unmodified upstream releases distributed under `OFL-1.1`. Neither font declares a Reserved Font Name; both must retain their copyright notices and full `OFL-1.1` text ([Appendix H](#appendix-h-sil-open-font-license-version-11-ofl-11)) and must never be sold standalone.
- **Optional Windows SQL Server Native SNI Terms (Non-OSS):** `Microsoft.Data.SqlClient.SNI.runtime` `6.0.2` (Microsoft Software License Terms) and `runtime.win-{arm64,x64,x86}.runtime.native.System.Data.SqlClient.sni` `4.4.0` (Microsoft .NET Library License) are **not** open-source licenses. They apply strictly to optional Windows SQL Server native SNI binaries and are excluded from Linux PostgreSQL/SQLite container builds (see [`docs/internal/legal/dependencies/git-cliff.md`](docs/internal/legal/dependencies/git-cliff.md) and `.ci/scripts/validate-dependency-license-policy.cs`).
- **Build-Time & Test-Only Policy Exceptions:** `Microsoft.VisualStudio.Azure.Containers.Tools.Targets` `1.23.0` (Microsoft Visual Studio Container Tools EULA), `SonarAnalyzer.CSharp` `10.31.0.145097` (`SONAR-Source-Available-1.0`), and `NetArchTest.Rules` `1.3.2` (missing NuGet license metadata) are strictly build/analyzer/test dependencies and are **never shipped in product runtime artifacts**.
- **Strict Attribution Fidelity (`GuideFlow` `1.0.1`):** Per [`docs/internal/legal/dependencies/guideflow.md`](docs/internal/legal/dependencies/guideflow.md), upstream NuGet metadata declares `MIT` and `<authors>GuideFlow Contributors</authors>` with an unpopulated `<copyright>` field; this document records that metadata faithfully without fabricating or substituting a copyright-holder string.

---

## 2. Bundled Fonts, Vendored Packages, Media Assets & Protocol Schemas

### 2.1 Shipped Fonts & Typography (`OFL-1.1`)

| Font | Version / Revision | Repository Path & Delivery Role | License | Copyright Notice | SHA-256 Digest | Provenance Record |
|---|---|---|---|---|---|---|
| **Inter** (`InterVariable.woff2`) | `4.1` (unmodified roman variable WOFF2) | `src/Explore.Blazor/wwwroot/fonts/inter/InterVariable.woff2` (shipped static web asset; accompanying license at [`LICENSE.txt`](src/Explore.Blazor/wwwroot/fonts/inter/LICENSE.txt)) | `OFL-1.1` (no Reserved Font Name) | `Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter)` | Font: `693b77d4f32ee9b8bfc995589b5fad5e99adf2832738661f5402f9978429a8e3`<br>License: `262481e844521b326f5ecd053e59b98c8b2da78c8ee1bdbb6e8174305e54935a` | [`docs/internal/legal/dependencies/inter.md`](docs/internal/legal/dependencies/inter.md) |
| **Noto Sans Arabic** (`NotoSansArabic[wdth,wght].ttf`) | Google Fonts commit [`9fab8b6cc7b2f20376914fd765d918c698c66d75`](https://github.com/google/fonts/tree/9fab8b6cc7b2f20376914fd765d918c698c66d75/ofl/notosansarabic) (unmodified variable TTF) | `src/Explore.API/Resources/Fonts/NotoSansArabic[wdth,wght].ttf` (embedded assembly resource for OpenGraph image rendering; accompanying license at [`OFL.txt`](src/Explore.API/Resources/Fonts/OFL.txt)) | `OFL-1.1` (no Reserved Font Name) | `Copyright 2022 The Noto Project Authors (https://github.com/notofonts/arabic)` | Font: `63111b5b2e074dd48cc67692e0a2726d86ee94c1c37fe8598257b7b4e87e869e`<br>License: `df5143cdf3380169f2d03bf6d2cd243e85621fd097e608c3607cf7f9c9884ae6` | [`src/Explore.API/Resources/Fonts/README.md`](src/Explore.API/Resources/Fonts/README.md) |

> **OFL-1.1 Redistribution Conditions:** Original or modified copies of these fonts may be bundled, embedded, redistributed, and sold with software provided each copy includes the copyright notice above and the complete SIL Open Font License 1.1 text ([Appendix H](#appendix-h-sil-open-font-license-version-11-ofl-11)). Neither font may be sold by itself, and author/copyright-holder names must not be used to imply endorsement.

### 2.2 Vendored Local NuGet Feed (`vendor/secretkit/`)

ISLAMU Event vendors four unmodified local NuGet packages from the sibling open-source repository `islamu-ngo/SecretKit` at immutable version `0.1.0-local.20261024.1` under `vendor/secretkit/feed/` (retained at `/app/vendor/secretkit` in all four deployable container images):

| Package | Version | License | Copyright | Archive SHA-256 (`vendor/secretkit/packages.sha256`) |
|---|---|---|---|---|
| `SecretKit.Core` | `0.1.0-local.20261024.1` | `MIT` | `Copyright (c) 2026 ISLAMU` | `2ba34bf144ae7e0016ba9a4140a9941b9a5e380b62ff19614a9e7ea8acfa8a35` |
| `SecretKit.Infisical` | `0.1.0-local.20261024.1` | `MIT` | `Copyright (c) 2026 ISLAMU` | `f68538a334acd7d7b345d5c2192b13ae20e653da8b29197946addbea0aab2374` |
| `SecretKit.Extensions.Configuration` | `0.1.0-local.20261024.1` | `MIT` | `Copyright (c) 2026 ISLAMU` | `fe487c4136c034ba10ad69e01a5b049067256e3389294c65bf37b8950a063ca4` |
| `SecretKit.Extensions.Hosting` | `0.1.0-local.20261024.1` | `MIT` | `Copyright (c) 2026 ISLAMU` | `e2628da535c9f610566ac72582eaf0e0df92f163a66e45ea1f24221aaa8ffea0` |

- **Retained Legal Artifacts:** [`vendor/secretkit/LICENSE`](vendor/secretkit/LICENSE), [`vendor/secretkit/THIRD-PARTY-NOTICES.md`](vendor/secretkit/THIRD-PARTY-NOTICES.md), [`vendor/secretkit/packages.sha256`](vendor/secretkit/packages.sha256), and [`docs/internal/legal/dependencies/secretkit.md`](docs/internal/legal/dependencies/secretkit.md).
- **Redistribution Requirement:** Keep all four archives, `vendor/secretkit/LICENSE`, and `vendor/secretkit/THIRD-PARTY-NOTICES.md` together in source distributions and final container bundles.

### 2.3 Repository Brand, Adopter & Supporter Media Assets

| Asset Group | Repository Paths | License / Permission | Copyright & Trademark Notice |
|---|---|---|---|
| **Draft ISLAMU Logo Files** (`islamu-logo-text-only*.png/svg`, `islamu-text-only.png`) | [`assets/images/adopters/ISLAMU/`](assets/images/adopters/ISLAMU/LICENSE.md) | `CC-BY-4.0` (separate from `AGPL-3.0-or-later`) | `Copyright © 2026 Amir Akrari`. Suggested attribution: *Draft ISLAMU logo by Amir Akrari, licensed under CC BY 4.0.* No trademark rights in the ISLAMU name or logos are granted. |
| **GitBook Supporter Icon** (`gitbook.svg`) | `assets/images/sponsors/gitbook.svg` & `docs/public/documentation/.gitbook/assets/sponsors/gitbook.svg` | `CC0-1.0` (sourced from Simple Icons `14.15.0`, recolored blue) | Icon artwork under `CC0-1.0`; GitBook brand name and trademarks remain the exclusive property of GitBook. See [`assets/images/sponsors/README.md`](assets/images/sponsors/README.md). |
| **Gitar Supporter Wordmark** (`gitar.svg`) | `assets/images/sponsors/gitar.svg` & `docs/public/documentation/.gitbook/assets/sponsors/gitar.svg` | Maintainer-confirmed display permission (not open-source) | Unmodified wordmark displayed solely for supporter acknowledgment; not relicensed under `AGPL-3.0-or-later`. Trademarks remain property of their respective owners. See [`assets/images/sponsors/README.md`](assets/images/sponsors/README.md). |

### 2.4 Protocol Lexicons, Integration API Schemas & Scheduler DDL Scripts

| Artifact Group | Repository Paths | Upstream Origin / Standard | License & Scope Boundary |
|---|---|---|---|
| **AT Protocol Core Lexicons** (`com.atproto.repo.strongRef.json`, `com.atproto.server.getSession.json`) | `schemas/lexicons/` | [bluesky-social/atproto](https://github.com/bluesky-social/atproto) | Dual-licensed `MIT OR Apache-2.0`. Retained as wire-interoperability schema definitions for AT Protocol federation. |
| **Lexicon Community Calendar & Location Schemas** (`community.lexicon.location.*.json`, `lexicon-community-calendar-*.json`) | `schemas/lexicons/` | [lexicon-community/lexicon](https://github.com/lexicon-community/lexicon) | `MIT` (Copyright © Lexicon Community). Retained as open community wire-contract schemas for federated calendar events and RSVPs. |
| **Listmonk OpenAPI Specification** (`openapi-listmonk.yaml`) | `schemas/openapi-listmonk.yaml` | [knadh/listmonk](https://github.com/knadh/listmonk) | Upstream schema metadata declares `AGPL-3.0`. Used strictly as an optional external-service HTTP contract specification for client generation; Listmonk itself is **not** bundled or linked into ISLAMU Event. |
| **Optional Provider OpenAPI Contracts** (`openapi-formbricks.yml`, `openapi-tolgee-provider.yaml`, `openapi-weblate-provider.yaml`) | `schemas/` | Formbricks / Tolgee / Weblate public HTTP API contracts | Provider API contract slices used for NSwag typed client generation against optional external services (see [`docs/internal/LOCALIZATION.md`](docs/internal/LOCALIZATION.md)). |
| **Quartz.NET Persistence DDL Scripts** (`QuartzSchema.{PostgreSql,Sqlite,SqlServer,MySql}.sql`) | `src/Explore.API/Resources/Quartz/` | Schema compatible with [Quartz.NET](https://github.com/quartznet/quartznet) (`QRTZ_` tables) | Embedded idempotent database bootstrap scripts for Quartz.NET `3.19.1` (`Apache-2.0`). |

---

## 3. Shipped Product NuGet Dependencies (`src/` Lockfile Closure)

This inventory accounts for **every single resolved NuGet package** (direct and transitive) across all **23** committed `packages.lock.json` files belonging to shipped product hosts and libraries (`Event.Standalone`, `Event.Standalone/container`, `Explore.API`, `Explore.Blazor`, `Explore.Blazor.Client`, `Event.MigrationService`, `Event.Web.BffHosting`, `Event.Wire.Contracts`, `Explore.Application`, `Explore.Atproto.Transport`, `Explore.Domain`, `Explore.Infrastructure`, `Explore.Persistence`, all seven EF Core migration assemblies, `Explore.ServiceDefaults`, `ISLAMU.Moderation.Application`, and `ISLAMU.Moderation.Domain`).

### 3.1 Special Compliance Notes for Shipped Packages

1. **Weak Copyleft (`WebPush` `1.0.13` — `MPL-2.0`):** Included unmodified as a NuGet binary dependency in `Explore.Infrastructure` for Web Push notifications. Pursuant to MPL-2.0 Section 3.2, recipients may obtain the complete unmodified Source Code Form at <https://github.com/web-push-libs/web-push-csharp>. No source files of `WebPush` have been modified by ISLAMU.
2. **Dual-Licensed (`RabbitMQ.Client` `7.2.1` — `Apache-2.0 OR MPL-2.0`):** Copyright (c) 2007-2026 Broadcom. All Rights Reserved. Consumed and redistributed under the **`Apache-2.0`** license option.
3. **Mandatory Multi-Holder & Historical Attributions:**
   - **`Refit` / `Refit.HttpClientFactory` (`16.3.0`, `MIT`):** Must preserve both `Copyright (c) ReactiveUI and contributors 2012 - 2026` and the original attribution `Copyright (c) 2012 GitHub` (original author: Anna Betts).
   - **`SkiaSharp` (`4.151.0`) & `HarfBuzzSharp` (`14.2.1.1`, `MIT`):** Must preserve both `Copyright (c) 2015-2016 Xamarin, Inc.` and `Copyright (c) 2017-2018 Microsoft Corporation`, plus the native C/C++ third-party notices payload described in [Section 4.2](#42-cryptographic-inventory-of-embedded-upstream-umbrella-notice-payloads) (covering `ANGLE`, `HarfBuzz`, `skia`, `etc1`, `gif`, `libpng`, `DNG SDK`, `expat`, `freetype`, `ICU`, `imgui`, `jsoncpp`, `libjpeg-turbo`, `libwebp`, `libmicrohttpd`, `piex`, `sdl`, `sfntly`, `SPIR-V Headers`, `SPIR-V Tools`, and `zlib`).
   - **`SQLitePCLRaw.*` (`2.1.12`, `Apache-2.0`):** Managed wrappers and build bundles are licensed under `Apache-2.0` (`Copyright 2014-2024 SourceGear, LLC`). `SQLitePCLRaw.lib.e_sqlite3` ships compiled native binaries of the upstream **SQLite** C library (<https://www.sqlite.org/copyright.html>), whose authors have dedicated SQLite to the Public Domain.
   - **`Portable.BouncyCastle` (`1.9.0`) & `BouncyCastle.Cryptography` (`2.6.2`):** Licensed under the MIT-equivalent Bouncy Castle License (`Copyright (c) 2000-2025 The Legion of the Bouncy Castle Inc.`, see [Appendix G](#appendix-g-bouncy-castle-license-mit-equivalent)).
   - **`GuideFlow` (`1.0.1`, `MIT`):** Pinned exactly (`[1.0.1]`) in `Explore.Blazor.Client`. Upstream package metadata declares `MIT` and `Authors: GuideFlow Contributors` with no populated `<copyright>` field; preserved verbatim per [`docs/internal/legal/dependencies/guideflow.md`](docs/internal/legal/dependencies/guideflow.md).
4. **Optional Windows SQL Server Native SNI Binaries (Non-OSS):** `Microsoft.Data.SqlClient.SNI.runtime` `6.0.2` (Microsoft Software License Terms) and `runtime.win-{arm64,x64,x86}.runtime.native.System.Data.SqlClient.sni` `4.4.0` (Microsoft .NET Library Terms) appear in the restore closure solely as Windows native runtime assets for optional SQL Server connectivity. Linux container builds (`linux-x64` / `linux-arm64`) and PostgreSQL/SQLite deployments do not execute or require Windows SNI binaries. Any distribution conveying these Windows binaries must comply with Microsoft's separate redistribution restrictions (no standalone distribution, trademark restriction, and Excluded License restriction; see [Appendix I](#appendix-i-non-oss-microsoft-software-license-terms--creative-commons-references)).
5. **Build-Time & Design-Time Only Packages in `src/` (25 Packages):** Packages marked **`Build / Design-Time`** below enter `src/` lockfiles through `PrivateAssets="all"` build/design references (`Riok.Mapperly` `4.3.1`, `Grpc.Tools` `2.83.0`, `Microsoft.EntityFrameworkCore.Design` / `.Tools` `10.0.10` and their Roslyn/MSBuild/`Mono.TextTemplating`/`Humanizer.Core`/`System.Composition.*` design-time transitives, `Microsoft.Extensions.ApiDescription.Server` `10.0.10`, `Microsoft.NET.ILLink.Tasks`, `Microsoft.NET.Sdk.WebAssembly.Pack`, and the build-only IDE targets package `Microsoft.VisualStudio.Azure.Containers.Tools.Targets` `1.23.0`). They are **not** shipped as runtime libraries; per [`docs/internal/legal/dependencies/mapperly.md`](docs/internal/legal/dependencies/mapperly.md), Apache-2.0 notices for `Riok.Mapperly` (`riok GmbH`) are retained out of caution wherever generated mapping code is conveyed.

### 3.2 Complete Alphabetical Inventory of Resolved `src/` NuGet Packages (316 Packages)

| Package | Version | Role | License | Copyright / Authors | Source |
|---|---|---|---|---|---|
| `Antlr4.Runtime.Standard` | `4.13.1` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2012-2020 The ANTLR Project. All rights reserved. | [Upstream](https://github.com/antlr/antlr4) |
| `Aspire.Keycloak.Authentication` | `13.4.6-preview.1.26319.6` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL` | `13.4.6` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.StackExchange.Redis` | `13.4.6` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.StackExchange.Redis.DistributedCaching` | `13.4.6` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `AspNetCore.HealthChecks.Redis` | `9.0.0` | Runtime (Transitive) | `Apache-2.0` | Authors: Xabaril Contributors | [Upstream](https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks) |
| `Asp.Versioning.Abstractions` | `10.1.0` | Runtime (Transitive) | `MIT` | © .NET Foundation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnet-api-versioning) |
| `Asp.Versioning.Http` | `10.0.1` | Runtime (Transitive) | `MIT` | © .NET Foundation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnet-api-versioning) |
| `Asp.Versioning.Mvc` | `10.0.1` | Runtime (Direct) | `MIT` | © .NET Foundation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnet-api-versioning) |
| `Asp.Versioning.Mvc.ApiExplorer` | `10.0.1` | Runtime (Direct) | `MIT` | © .NET Foundation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnet-api-versioning) |
| `AWSSDK.Core` | `4.0.100.9` | Runtime (Transitive) | `Apache-2.0` | Authors: Amazon Web Services | [Upstream](https://github.com/aws/aws-sdk-net/) |
| `AWSSDK.S3` | `4.0.101.6` | Runtime (Direct) | `Apache-2.0` | Authors: Amazon Web Services | [Upstream](https://github.com/aws/aws-sdk-net/) |
| `Azure.AI.OpenAI` | `2.1.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `Azure.Core` | `1.47.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `Azure.Core` | `1.53.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `Azure.Identity` | `1.14.2` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `Azure.Identity` | `1.21.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `Blazored.FluentValidation` | `2.2.0` | Runtime (Direct) | `MIT` | Copyright 2020 (c) Chris Sainty. All rights reserved. | [Upstream](https://github.com/Blazored/FluentValidation) |
| `Blazouter` | `1.0.14` | Runtime (Direct) | `MIT` (file) | Copyright (c) 2025–2026 Taiizor | [Upstream](https://github.com/Taiizor/Blazouter) |
| `Blazouter.Server` | `1.0.14` | Runtime (Direct) | `MIT` (file) | Copyright (c) 2025–2026 Taiizor | [Upstream](https://github.com/Taiizor/Blazouter) |
| `Blazouter.WebAssembly` | `1.0.14` | Runtime (Direct) | `MIT` (file) | Copyright (c) 2025–2026 Taiizor | [Upstream](https://github.com/Taiizor/Blazouter) |
| `BouncyCastle.Cryptography` | `2.6.2` | Runtime (Transitive) | `MIT` | Copyright (c) 2000–2025 The Legion of the Bouncy Castle Inc. | [Upstream](https://github.com/bcgit/bc-csharp) |
| `CarpaNet` | `1.0.3` | Runtime (Direct) | `MIT` | Copyright (C) Drastic Actions | [Upstream](https://github.com/drasticactions/carpanet) |
| `CarpaNet.Jetstream` | `1.0.3` | Runtime (Direct) | `MIT` | Copyright (C) Drastic Actions | [Upstream](https://github.com/drasticactions/carpanet) |
| `CarpaNet.OAuth` | `1.0.3` | Runtime (Direct) | `MIT` | Copyright (C) Drastic Actions | [Upstream](https://github.com/drasticactions/carpanet) |
| `Cel` | `0.3.3` | Runtime (Transitive) | `Apache-2.0` | Copyright 2023-2026 TELUS | [Upstream](https://github.com/telus-oss/cel-net) |
| `Cerbos.Sdk` | `1.10.2` | Runtime (Direct) | `Apache-2.0` (file) | Authors: Cerbos | [Upstream](https://github.com/cerbos/cerbos-sdk-net) |
| `DiffPlex` | `1.9.0` | Runtime (Direct) | `Apache-2.0` | Authors: Matthew Manela | [Upstream](https://github.com/mmanela/diffplex) |
| `EFCore.NamingConventions` | `10.0.1` | Runtime (Direct) | `Apache-2.0` | Copyright 2023 © Shay Rojansky | [Upstream](https://github.com/efcore/EFCore.NamingConventions) |
| `EntityFramework` | `6.5.2` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/ef6) |
| `FluentValidation` | `12.1.1` | Runtime (Direct) | `Apache-2.0` | Copyright (c) Jeremy Skinner, .NET Foundation, and contributors 2008-2025 | [Upstream](https://github.com/JeremySkinner/fluentvalidation) |
| `FluentValidation.DependencyInjectionExtensions` | `12.1.1` | Runtime (Direct) | `Apache-2.0` | Copyright (c) Jeremy Skinner, .NET Foundation, and contributors 2008-2025 | [Upstream](https://github.com/JeremySkinner/fluentvalidation) |
| `Google.Api.CommonProtos` | `2.17.0` | Runtime (Transitive) | `BSD-3-Clause` | Copyright 2016–2020 Google LLC | [Upstream](https://github.com/googleapis/gax-dotnet) |
| `Google.Protobuf` | `3.36.1` | Runtime (Direct) | `BSD-3-Clause` | Copyright 2015, Google Inc. | [Upstream](https://github.com/protocolbuffers/protobuf) |
| `Grpc` | `2.46.6` | Runtime (Transitive) | `Apache-2.0` | Copyright 2015 The gRPC Authors | [Upstream](https://github.com/grpc/grpc) |
| `Grpc.Core` | `2.46.6` | Runtime (Transitive) | `Apache-2.0` | Copyright 2015 The gRPC Authors | [Upstream](https://github.com/grpc/grpc) |
| `Grpc.Core.Api` | `2.80.0` | Runtime (Transitive) | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Client` | `2.80.0` | Runtime (Direct) | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Common` | `2.80.0` | Runtime (Transitive) | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Tools` | `2.83.0` | Build / Design-Time | `Apache-2.0` | Copyright 2018 The gRPC Authors | [Upstream](https://github.com/grpc/grpc) |
| `GuideFlow` | `1.0.1` | Runtime (Direct) | `MIT` | Authors: GuideFlow Contributors *(copyright field unpopulated in upstream metadata)* | [NuGet](https://www.nuget.org/packages/GuideFlow/1.0.1) |
| `HarfBuzzSharp` | `14.2.1.1` | Runtime (Direct) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.Linux` | `14.2.1.1` | Runtime (Direct) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.macOS` | `14.2.1.1` | Runtime (Transitive) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `HarfBuzzSharp.NativeAssets.Win32` | `14.2.1.1` | Runtime (Transitive) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `Humanizer.Core` | `2.14.1` | Build / Design-Time | `MIT` | Copyright (c) .NET Foundation and Contributors | [Upstream](https://github.com/Humanizr/Humanizer) |
| `Ical.Net` | `5.2.3` | Runtime (Direct) | `MIT` | Copyright 2007-2026 ical-org | [Upstream](https://github.com/ical-org/ical.net) |
| `MailKit` | `4.17.0` | Runtime (Direct) | `MIT` | .NET Foundation and Contributors | [Upstream](https://github.com/jstedfast/MailKit) |
| `Microsoft.AspNetCore.App.Internal.Assets` | `10.0.14` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.App.Internal.Assets` | `10.0.15` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | `10.0.8` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Authorization` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.Analyzers` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.Authorization` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.Forms` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.Web` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.WebAssembly` | `10.0.14` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.WebAssembly.Authentication` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Components.WebAssembly.Server` | `10.0.14` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Cryptography.Internal` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Cryptography.KeyDerivation` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.DataProtection` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.DataProtection.Abstractions` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.DataProtection.StackExchangeRedis` | `10.0.13` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Http.Connections.Client` | `8.0.32` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnetcore) |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.Metadata` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.OpenApi` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.SignalR.Client` | `8.0.32` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnetcore) |
| `Microsoft.AspNetCore.SignalR.Client.Core` | `8.0.32` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/aspnetcore) |
| `Microsoft.Bcl.AsyncInterfaces` | `10.0.3` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Bcl.AsyncInterfaces` | `8.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `Microsoft.Bcl.Cryptography` | `10.0.2` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Bcl.Cryptography` | `9.0.4` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `Microsoft.Build.Framework` | `18.0.2` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/msbuild) |
| `Microsoft.CodeAnalysis.Analyzers` | `3.11.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn-analyzers) |
| `Microsoft.CodeAnalysis.Common` | `5.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.CodeAnalysis.CSharp` | `5.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.CodeAnalysis.CSharp.Workspaces` | `5.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.CodeAnalysis.Workspaces.Common` | `5.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.CodeAnalysis.Workspaces.MSBuild` | `5.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.Data.SqlClient` | `6.1.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/sqlclient) |
| `Microsoft.Data.SqlClient.SNI.runtime` | `6.0.2` | Optional Windows SNI | Microsoft SNI Terms (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://aka.ms/sqlclientproject) |
| `Microsoft.Data.Sqlite.Core` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Abstractions` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Analyzers` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.10` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Relational` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Sqlite.Core` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.SqlServer` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.EntityFrameworkCore.Tools` | `10.0.10` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.AI.Abstractions` | `10.8.3` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.AI.OpenAI` | `10.8.3` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.AmbientMetadata.Application` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.ApiDescription.Server` | `10.0.10` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Caching.Abstractions` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Caching.Hybrid` | `10.8.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Caching.Memory` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Caching.StackExchangeRedis` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Caching.StackExchangeRedis` | `10.0.8` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Compliance.Abstractions` | `10.10.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Compliance.Redaction` | `10.8.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Configuration` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Abstractions` | `10.0.13` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Abstractions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Binder` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Binder` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.EnvironmentVariables` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.FileExtensions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Json` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.13` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyInjection.AutoActivation` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.DependencyModel` | `10.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyModel` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics.Abstractions` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics.Abstractions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics.ExceptionSummarization` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | `10.0.8` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Features` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileProviders.Abstractions` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileProviders.Abstractions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileProviders.Physical` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileSystemGlobbing` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Hosting.Abstractions` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Http` | `10.0.12` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Http.Diagnostics` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Http.Polly` | `10.0.10` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Http.Resilience` | `10.10.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Identity.Core` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Identity.Stores` | `10.0.10` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Localization` | `10.0.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Localization.Abstractions` | `10.0.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.13` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Configuration` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.ObjectPool` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Options` | `10.0.12` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Options` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Options.ConfigurationExtensions` | `10.0.12` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Options.ConfigurationExtensions` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Primitives` | `10.0.13` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Primitives` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Resilience` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.ServiceDiscovery` | `10.8.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.ServiceDiscovery.Abstractions` | `10.8.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Telemetry` | `10.10.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Telemetry.Abstractions` | `10.10.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/extensions) |
| `Microsoft.Extensions.Validation` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Identity.Client` | `4.73.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) |
| `Microsoft.Identity.Client` | `4.83.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) |
| `Microsoft.Identity.Client.Extensions.Msal` | `4.73.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) |
| `Microsoft.Identity.Client.Extensions.Msal` | `4.83.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) |
| `Microsoft.IdentityModel.Abstractions` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Abstractions` | `8.22.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.JsonWebTokens` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.JsonWebTokens` | `8.22.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Logging` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Logging` | `8.22.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols` | `8.19.2` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols` | `8.22.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols.OpenIdConnect` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols.OpenIdConnect` | `8.19.2` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Protocols.OpenIdConnect` | `8.22.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Tokens` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IdentityModel.Tokens` | `8.22.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `Microsoft.IO.RecyclableMemoryStream` | `3.0.1` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Microsoft/Microsoft.IO.RecyclableMemoryStream) |
| `Microsoft.JSInterop` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.JSInterop.WebAssembly` | `10.0.14` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.NET.ILLink.Tasks` | `10.0.14` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.NET.ILLink.Tasks` | `10.0.15` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.NET.Sdk.WebAssembly.Pack` | `10.0.14` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.OpenApi` | `2.7.5` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Microsoft/OpenAPI.NET) |
| `Microsoft.SqlServer.Server` | `1.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/sqlclient) |
| `Microsoft.VisualStudio.Azure.Containers.Tools.Targets` | `1.23.0` | Build / Design-Time | Microsoft VS Container Tools EULA (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://aka.ms/vscontainertools) |
| `Microsoft.VisualStudio.SolutionPersistence` | `1.0.52` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/vs-solutionpersistence) |
| `Microsoft.Win32.SystemEvents` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `Microting.EntityFrameworkCore.MySql` | `10.0.10` | Runtime (Direct) | `MIT` | Copyright 2026 © Microting | [Upstream](https://github.com/microting/Pomelo.EntityFrameworkCore.MySql) |
| `MimeKit` | `4.17.0` | Runtime (Transitive) | `MIT` | .NET Foundation and Contributors | [Upstream](https://github.com/jstedfast/MimeKit) |
| `ModelContextProtocol` | `2.0.0` | Runtime (Transitive) | `Apache-2.0` | © Model Context Protocol a Series of LF Projects, LLC. | [Upstream](https://github.com/modelcontextprotocol/csharp-sdk) |
| `ModelContextProtocol.AspNetCore` | `2.0.0` | Runtime (Direct) | `Apache-2.0` | © Model Context Protocol a Series of LF Projects, LLC. | [Upstream](https://github.com/modelcontextprotocol/csharp-sdk) |
| `ModelContextProtocol.Core` | `2.0.0` | Runtime (Transitive) | `Apache-2.0` | © Model Context Protocol a Series of LF Projects, LLC. | [Upstream](https://github.com/modelcontextprotocol/csharp-sdk) |
| `Mono.TextTemplating` | `3.0.0` | Build / Design-Time | `MIT` | Copyright (c) 2009–2011 Novell, Inc.; 2011–2016 Xamarin Inc.; Microsoft Corp.; The contributors | [Upstream](https://github.com/mono/t4) |
| `MudBlazor` | `9.7.0` | Runtime (Direct) | `MIT` | Copyright (c) 2021–2026 MudBlazor | [Upstream](https://github.com/MudBlazor/MudBlazor) |
| `MySqlConnector` | `2.6.1` | Runtime (Transitive) | `MIT` | Copyright 2016–2026 Bradley Grainger | [Upstream](https://github.com/mysql-net/MySqlConnector) |
| `Net.Codecrete.QrCodeGenerator` | `3.1.0` | Runtime (Direct) | `MIT` | Copyright (c) Manuel Bleichenbacher (MIT License) | [Upstream](https://github.com/manuelbl/QrCodeGenerator) |
| `Newtonsoft.Json` | `13.0.3` | Runtime (Transitive) | `MIT` | Copyright (c) 2007–2008 James Newton-King | [Upstream](https://github.com/JamesNK/Newtonsoft.Json) |
| `NodaTime` | `3.2.2` | Runtime (Transitive) | `Apache-2.0` | Authors: Jon Skeet | [Upstream](https://github.com/nodatime/nodatime) |
| `Npgsql` | `10.0.3` | Runtime (Direct) | `PostgreSQL` | Copyright 2025 © The Npgsql Development Team | [Upstream](https://github.com/npgsql/npgsql) |
| `Npgsql.DependencyInjection` | `10.0.2` | Runtime (Transitive) | `PostgreSQL` | Copyright 2025 © The Npgsql Development Team | [Upstream](https://github.com/npgsql/npgsql) |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.3` | Runtime (Direct) | `PostgreSQL` | Copyright 2025 © The Npgsql Development Team | [Upstream](https://github.com/npgsql/efcore.pg) |
| `Npgsql.OpenTelemetry` | `10.0.2` | Runtime (Transitive) | `PostgreSQL` | Copyright 2025 © The Npgsql Development Team | [Upstream](https://github.com/npgsql/npgsql) |
| `OpenAI` | `2.12.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2026 OpenAI (https://openai.com) | [Upstream](https://github.com/openai/openai-dotnet) |
| `OpenFeature` | `2.14.0` | Runtime (Direct) | `Apache-2.0` | Authors: OpenFeature Authors | [Upstream](https://github.com/open-feature/dotnet-sdk) |
| `OpenFeature.Hosting` | `2.14.0` | Runtime (Direct) | `Apache-2.0` | Authors: OpenFeature Authors | [Upstream](https://github.com/open-feature/dotnet-sdk) |
| `OpenTelemetry` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Api` | `1.17.0` | Runtime (Transitive) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Api.ProviderBuilderExtensions` | `1.17.0` | Runtime (Transitive) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Exporter.Console` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Exporter.OpenTelemetryProtocol` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Exporter.Prometheus.AspNetCore` | `1.17.0-beta.1` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Extensions.Hosting` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Instrumentation.AspNetCore` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet-contrib) |
| `OpenTelemetry.Instrumentation.Http` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet-contrib) |
| `OpenTelemetry.Instrumentation.Runtime` | `1.17.0` | Runtime (Direct) | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet-contrib) |
| `Pipelines.Sockets.Unofficial` | `2.2.16` | Runtime (Transitive) | `MIT` | Marc Gravell 2018 | [Upstream](https://github.com/mgravell/Pipelines.Sockets.Unofficial) |
| `Polly` | `8.7.0` | Runtime (Direct) | `BSD-3-Clause` | Copyright (c) 2015-2026, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `Polly.Core` | `8.4.2` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2024, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `Polly.Core` | `8.7.0` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2015-2026, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `Polly.Extensions` | `8.4.2` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2024, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `Polly.Extensions.Http` | `3.0.0` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2019, App vNext | [Upstream](https://github.com/App-vNext/Polly.Extensions.Http) |
| `Polly.RateLimiting` | `8.4.2` | Runtime (Transitive) | `BSD-3-Clause` | Copyright (c) 2024, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `Portable.BouncyCastle` | `1.9.0` | Runtime (Transitive) | `MIT` (Bouncy Castle License) | © 2000-2021 Legion of the Bouncy Castle Inc. | [Upstream](https://github.com/novotnyllc/bc-csharp) |
| `ProtoValidate` | `1.0.1` | Runtime (Transitive) | `Apache-2.0` | Copyright 2024-2026 TELUS | [Upstream](https://github.com/telus-oss/protovalidate-net) |
| `Quartz` | `3.19.1` | Runtime (Direct) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `Quartz.AspNetCore` | `3.19.1` | Runtime (Direct) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `Quartz.Dashboard` | `3.19.1` | Runtime (Direct) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `Quartz.Extensions.DependencyInjection` | `3.19.1` | Runtime (Transitive) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `Quartz.Extensions.Hosting` | `3.19.1` | Runtime (Direct) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `Quartz.Serialization.SystemTextJson` | `3.19.1` | Runtime (Direct) | `Apache-2.0` | Copyright Marko Lahma | [Upstream](https://github.com/quartznet/quartznet) |
| `RabbitMQ.Client` | `7.2.1` | Runtime (Direct) | `Apache-2.0 OR MPL-2.0` (using `Apache-2.0`) | Copyright (c) 2007-2026 Broadcom. All Rights Reserved. The term "Broadcom" refers to Broadcom Inc. and/or its subsidiaries. | [Upstream](https://github.com/rabbitmq/rabbitmq-dotnet-client) |
| `ReactiveUI.Disposables` | `8.2.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2019–2026 ReactiveUI Association Incorporated | [Upstream](https://github.com/reactiveui/Primitives) |
| `ReactiveUI.Primitives` | `8.2.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2019–2026 ReactiveUI Association Incorporated | [Upstream](https://github.com/reactiveui/Primitives) |
| `ReactiveUI.Primitives.Core` | `8.2.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2019–2026 ReactiveUI Association Incorporated | [Upstream](https://github.com/reactiveui/Primitives) |
| `Refit` | `16.3.0` | Runtime (Transitive) | `MIT` | Copyright (c) ReactiveUI and contributors 2012–2026; original notice: Copyright (c) 2012 GitHub | [Upstream](https://github.com/reactiveui/refit) |
| `Refit.HttpClientFactory` | `16.3.0` | Runtime (Direct) | `MIT` | Copyright (c) ReactiveUI and contributors 2012–2026; original notice: Copyright (c) 2012 GitHub | [Upstream](https://github.com/reactiveui/refit) |
| `Riok.Mapperly` | `4.3.1` | Build / Design-Time | `Apache-2.0` | riok GmbH; Authors: Mapperly Contributors, Lars Tönz, Manuel Allenspach | [Upstream](https://github.com/riok/mapperly) |
| `runtime.native.System.Data.SqlClient.sni` | `4.7.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/corefx) |
| `runtime.win-arm64.runtime.native.System.Data.SqlClient.sni` | `4.4.0` | Optional Windows SNI | Microsoft .NET Library Terms (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://dot.net/) |
| `runtime.win-x64.runtime.native.System.Data.SqlClient.sni` | `4.4.0` | Optional Windows SNI | Microsoft .NET Library Terms (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://dot.net/) |
| `runtime.win-x86.runtime.native.System.Data.SqlClient.sni` | `4.4.0` | Optional Windows SNI | Microsoft .NET Library Terms (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://dot.net/) |
| `Scalar.AspNetCore` | `2.16.17` | Runtime (Direct) | `MIT` | Authors: Scalar | [Upstream](https://github.com/scalar/scalar) |
| `SecretKit.Core` | `0.1.0-local.20261024.1` | Runtime (Direct) | `MIT` | Copyright (c) 2026 ISLAMU (`vendor/secretkit/LICENSE`) | [Upstream](https://github.com/islamu-ngo/SecretKit) |
| `SecretKit.Extensions.Configuration` | `0.1.0-local.20261024.1` | Runtime (Direct) | `MIT` | Copyright (c) 2026 ISLAMU (`vendor/secretkit/LICENSE`) | [Upstream](https://github.com/islamu-ngo/SecretKit) |
| `SecretKit.Extensions.Hosting` | `0.1.0-local.20261024.1` | Runtime (Direct) | `MIT` | Copyright (c) 2026 ISLAMU (`vendor/secretkit/LICENSE`) | [Upstream](https://github.com/islamu-ngo/SecretKit) |
| `SecretKit.Infisical` | `0.1.0-local.20261024.1` | Runtime (Direct) | `MIT` | Copyright (c) 2026 ISLAMU (`vendor/secretkit/LICENSE`) | [Upstream](https://github.com/islamu-ngo/SecretKit) |
| `Serilog` | `4.3.0` | Runtime (Transitive) | `Apache-2.0` | Copyright © Serilog Contributors | [Upstream](https://github.com/serilog/serilog) |
| `Serilog.AspNetCore` | `10.0.0` | Runtime (Direct) | `Apache-2.0` | Authors: Microsoft, Serilog Contributors | [Upstream](https://github.com/serilog/serilog-aspnetcore) |
| `Serilog.Enrichers.Environment` | `3.0.1` | Runtime (Direct) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-enrichers-environment) |
| `Serilog.Enrichers.Process` | `3.0.0` | Runtime (Direct) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-enrichers-process) |
| `Serilog.Enrichers.Thread` | `4.0.0` | Runtime (Direct) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-enrichers-thread) |
| `Serilog.Extensions.Hosting` | `10.0.0` | Runtime (Transitive) | `Apache-2.0` | Authors: Microsoft, Serilog Contributors | [Upstream](https://github.com/serilog/serilog-extensions-hosting) |
| `Serilog.Extensions.Logging` | `10.0.0` | Runtime (Transitive) | `Apache-2.0` | Authors: Microsoft, Serilog Contributors | [Upstream](https://github.com/serilog/serilog-extensions-logging) |
| `Serilog.Formatting.Compact` | `3.0.0` | Runtime (Direct) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-formatting-compact) |
| `Serilog.Settings.Configuration` | `10.0.1` | Runtime (Direct) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-settings-configuration) |
| `Serilog.Sinks.Console` | `6.1.1` | Runtime (Transitive) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-sinks-console) |
| `Serilog.Sinks.Debug` | `3.0.0` | Runtime (Transitive) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-sinks-debug) |
| `Serilog.Sinks.File` | `7.0.0` | Runtime (Transitive) | `Apache-2.0` | Authors: Serilog Contributors | [Upstream](https://github.com/serilog/serilog-sinks-file) |
| `SkiaSharp` | `4.151.0` | Runtime (Direct) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.HarfBuzz` | `4.151.0` | Runtime (Direct) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.Linux.NoDependencies` | `4.151.0` | Runtime (Direct) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.macOS` | `4.151.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `SkiaSharp.NativeAssets.Win32` | `4.151.0` | Runtime (Transitive) | `MIT` | Copyright (c) 2015–2016 Xamarin, Inc.; Copyright (c) 2017–2018 Microsoft Corporation | [Upstream](https://go.microsoft.com/fwlink/?linkid=868515) |
| `SQLitePCLRaw.bundle_e_sqlite3` | `2.1.12` | Runtime (Direct) | `Apache-2.0` | Copyright 2014-2024 SourceGear, LLC | [Upstream](https://github.com/ericsink/SQLitePCL.raw) |
| `SQLitePCLRaw.core` | `2.1.12` | Runtime (Transitive) | `Apache-2.0` | Copyright 2014-2024 SourceGear, LLC | [Upstream](https://github.com/ericsink/SQLitePCL.raw) |
| `SQLitePCLRaw.lib.e_sqlite3` | `2.1.12` | Runtime (Transitive) | `Apache-2.0` | Copyright 2014-2024 SourceGear, LLC | [Upstream](https://github.com/ericsink/SQLitePCL.raw) |
| `SQLitePCLRaw.provider.e_sqlite3` | `2.1.12` | Runtime (Transitive) | `Apache-2.0` | Copyright 2014-2024 SourceGear, LLC | [Upstream](https://github.com/ericsink/SQLitePCL.raw) |
| `StackExchange.Redis` | `2.13.1` | Runtime (Direct) | `MIT` | 2014 - 2026 Stack Exchange, Inc. | [Upstream](https://github.com/StackExchange/StackExchange.Redis/) |
| `Stripe.net` | `52.3.0` | Runtime (Direct) | `Apache-2.0` (file) | Authors: Stripe, Jayme Davis | [Upstream](https://github.com/stripe/stripe-dotnet) |
| `Svix` | `1.99.1` | Runtime (Direct) | `MIT` | Authors: Svix | [Upstream](https://github.com/svix/svix-webhooks) |
| `Swashbuckle.AspNetCore` | `10.2.3` | Runtime (Direct) | `MIT` | Authors: domaindrivendev | [Upstream](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) |
| `Swashbuckle.AspNetCore.Swagger` | `10.2.3` | Runtime (Transitive) | `MIT` | Copyright (c) 2016-2026 Richard Morris | [Upstream](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) |
| `Swashbuckle.AspNetCore.SwaggerGen` | `10.2.3` | Runtime (Transitive) | `MIT` | Copyright (c) 2016-2026 Richard Morris | [Upstream](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) |
| `Swashbuckle.AspNetCore.SwaggerUI` | `10.2.3` | Runtime (Transitive) | `MIT` | Copyright (c) 2016-2026 Richard Morris | [Upstream](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) |
| `System.ClientModel` | `1.14.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `System.ClientModel` | `1.5.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Azure/azure-sdk-for-net) |
| `System.CodeDom` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.ComponentModel.Annotations` | `5.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition.AttributedModel` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition.Convention` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition.Hosting` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition.Runtime` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Composition.TypedParts` | `9.0.0` | Build / Design-Time | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Configuration.ConfigurationManager` | `6.0.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Configuration.ConfigurationManager` | `9.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Configuration.ConfigurationManager` | `9.0.4` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Data.SqlClient` | `4.8.6` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/corefx) |
| `System.Diagnostics.EventLog` | `9.0.4` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Drawing.Common` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.IdentityModel.Tokens.Jwt` | `7.7.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `System.IdentityModel.Tokens.Jwt` | `8.22.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet) |
| `System.IO.Hashing` | `10.0.8` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.IO.Hashing` | `8.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Memory.Data` | `10.0.3` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.Memory.Data` | `8.0.1` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Security.Cryptography.Pkcs` | `10.0.13` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.Security.Cryptography.ProtectedData` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Security.Cryptography.ProtectedData` | `9.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Security.Cryptography.ProtectedData` | `9.0.4` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Security.Cryptography.Xml` | `10.0.13` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.Security.Permissions` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Threading.RateLimiting` | `8.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Windows.Extensions` | `6.0.0` | Runtime (Transitive) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `TimeZoneConverter` | `7.0.0` | Runtime (Transitive) | `MIT` | Authors: Matt Johnson-Pint | [Upstream](https://github.com/mattjohnsonpint/TimeZoneConverter) |
| `WebPush` | `1.0.13` | Runtime (Direct) | `MPL-2.0` (legacy URL) | Authors: Cory Thompson | [Upstream](https://github.com/web-push-libs/web-push-csharp/) |
| `YamlDotNet` | `18.1.0` | Runtime (Direct) | `MIT` | Copyright (c) Antoine Aubry and contributors | [Upstream](https://github.com/aaubry/YamlDotNet) |
| `Yarp.ReverseProxy` | `2.3.0` | Runtime (Direct) | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/yarp) |
| `ZstdSharp.Port` | `0.8.7` | Runtime (Transitive) | `MIT` | Copyright Oleg Stepanischev 2026 | [Upstream](https://github.com/oleg-st/ZstdSharp) |

---

## 4. Upstream Embedded Notice Payloads & Mandatory Attributions

Under Apache-2.0 Section 4(d), MIT, and BSD redistribution terms, upstream attribution notices and `THIRD-PARTY-NOTICES` files embedded in consumed NuGet packages must be preserved when distributing binaries or container bundles.

### 4.1 Verbatim Embedded Upstream Notices

#### OpenTelemetry .NET (`1.17.0` / `1.17.0-beta.1` — `THIRD-PARTY-NOTICES.TXT`)

Applies to `OpenTelemetry`, `OpenTelemetry.Api`, `OpenTelemetry.Api.ProviderBuilderExtensions`, `OpenTelemetry.Exporter.Console`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Exporter.Prometheus.AspNetCore`, and `OpenTelemetry.Extensions.Hosting`:

```text
OpenTelemetry .NET uses third-party libraries or other resources that may be
distributed under licenses different than the OpenTelemetry .NET software.

The attached notices are provided for information only.

License notice for .NET
-------------------------------

The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

License notice for gRPC for .NET (https://github.com/grpc/grpc-dotnet)
----------------------------------------------------------------------------------------------

Copyright 2019 The gRPC Authors

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```

#### Refit (`16.3.0`) Original Upstream Attribution (`LICENSE/LICENSE`)

Applies to `Refit` `16.3.0` and `Refit.HttpClientFactory` `16.3.0` (in addition to `Copyright (c) ReactiveUI and contributors 2012 - 2026`):

```text
Refit was created by Anna Betts in 2012, while she was at GitHub, and first
released under the MIT License with the notice below. ReactiveUI has
maintained the project since.
The original notice is kept here as the MIT License requires.

    Copyright (c) 2012 GitHub
```

*(Governed by the verbatim MIT License text in [Appendix A](#appendix-a-mit-license-mit).)*

#### Mono.TextTemplating (`3.0.0`, Design-Time Only — `LICENSE.txt/LICENSE`)

```text
Mono.TextTemplating is licensed under the MIT license:

Copyright (c) 2009-2011 Novell, Inc. (http://www.novell.com)
Copyright (c) 2011-2016 Xamarin Inc. (http://www.xamarin.com)
Copyright (c) Microsoft Corp. (http://www.microsoft.com)
Copyright (c) The contributors
```

*(Governed by the verbatim MIT License text in [Appendix A](#appendix-a-mit-license-mit).)*

### 4.2 Cryptographic Inventory of Embedded Upstream Umbrella Notice Payloads

Several restored Microsoft, .NET, SkiaSharp/HarfBuzzSharp, Aspire, and SecretKit packages embed multi-component upstream umbrella notice files (`THIRD-PARTY-NOTICES.TXT`, `NOTICE`, or `EULA.md`). These are upstream umbrella notices for their respective package families—not a claim that every subcomponent listed in an umbrella notice is linked into every ISLAMU Event binary.

| Payload Family (Representative Package) | Embedded Path | Packages Sharing Exact Bytes | Size (Bytes) | SHA-256 Digest |
|---|---|---:|---:|---|
| **.NET 10 Runtime Umbrella Notice** (`Microsoft.Bcl.AsyncInterfaces` `10.0.3`, `Microsoft.Extensions.*` `10.x`) | `THIRD-PARTY-NOTICES.TXT` | 47 | 78,041 | `6d15e10a101c6bfff2ab4429ed061bf76c456fc4b23ad6b03e0d0f8377148a21` |
| **ASP.NET Core 10 Umbrella Notice** (`Microsoft.AspNetCore.*` `10.x`, `HealthChecks.Abstractions`) | `THIRD-PARTY-NOTICES.TXT` | 32 | 56,748 | `307d014f65d8482314f1400ddeae7a0cbabb96c2207bcc77f6233cc10588e5d9` |
| **.NET 9 Runtime Umbrella Notice** (`Microsoft.Bcl.Cryptography` `9.0.4`, `System.Composition.*` `9.0.0`) | `THIRD-PARTY-NOTICES.TXT` | 12 | 75,640 | `40686c6447a7d5b5d3693068e4571b5f483d7ed335aeee773ef662440de4c5d5` |
| **ASP.NET Core Components / Blazor Notice** (`Microsoft.AspNetCore.Components.*` `10.0.14`) | `THIRD-PARTY-NOTICES.txt` | 9 | 32,160 | `ae45a01fa3062e9d9932760cf834dae3ba23dbd75a75a2b919654f9c738d1ed9` |
| **OpenTelemetry .NET Notice** (`OpenTelemetry` `1.17.0` family — reproduced verbatim in §4.1) | `THIRD-PARTY-NOTICES.TXT` | 7 | 2,183 | `3e8336cb4ab3ad8ecd2433c871648df7da03a2a7d62311896b25a0226a309fd3` |
| **SkiaSharp & HarfBuzzSharp Native C/C++ Notice** (`SkiaSharp.NativeAssets.*` `4.151.0`, `HarfBuzzSharp.NativeAssets.*` `14.2.1.1`) | `THIRD-PARTY-NOTICES.txt` | 6 | 139,775 | `21504c46c4c58aa64c1055bd2dcbc5f9a136b4b8c412ed3cc6740e22c5b127f5` |
| **.NET 6 Runtime Umbrella Notice** (`Microsoft.Win32.SystemEvents` `6.0.0`, `System.Drawing.Common` `6.0.0`) | `THIRD-PARTY-NOTICES.TXT` | 6 | 46,990 | `a6344bfb229bc08d1071cec400eea216e307439f961c5943ec1b56d2245acb95` |
| **Roslyn Compiler Platform Notice** (`Microsoft.CodeAnalysis.*` `5.0.0` — design-time only) | `ThirdPartyNotices.rtf` | 5 | 2,183 | `ef4678850e7e3aaf9297f07e5c4060d477854e545ccf8e2ef8452d65a7b2efaf` |
| **.NET Aspire Umbrella Notice** (`Aspire.*` `13.4.6` — plotly.js, Bootstrap, etc.) | `THIRD-PARTY-NOTICES.TXT` | 4 | 9,505 | `9abaae15dfb3776d2ab95bd625cc84267b5c08bf119bbea0e8b0fa23b04baf84` |
| **SecretKit Vendored Notice** (`SecretKit.*` `0.1.0-local.20261024.1` — checked in at [`vendor/secretkit/THIRD-PARTY-NOTICES.md`](vendor/secretkit/THIRD-PARTY-NOTICES.md)) | `THIRD-PARTY-NOTICES.md` | 4 | 12,792 | `195d2f71c301771c4f57f41b7dfc15b39abc9c5c6860e7e518d006cf4aecdc8b` |
| **.NET 8 Runtime Umbrella Notice** (`Microsoft.Bcl.AsyncInterfaces` `8.0.0`, `System.IO.Hashing` `8.0.0`, `System.Threading.RateLimiting` `8.0.0`) | `THIRD-PARTY-NOTICES.TXT` | 3 | 68,911 | `19c19dcac9f3ee6302cfbc6745bb8e79f08efc4c933eb8dc5509bf14b88347ec` |
| **Windows SqlClient SNI 4.4.0 Notice** (`runtime.win-*.System.Data.SqlClient.sni` `4.4.0` — optional Windows SNI) | `ThirdPartyNotices.txt` | 3 | 1,617 | `0684b2349427ee28e392ae8914645832e59731dba8a38a984f72b3fb8769c76b` |
| **.NET CoreFX SqlClient SNI 4.7.0 Notice** (`runtime.native.System.Data.SqlClient.sni` `4.7.0`, `System.Data.SqlClient` `4.8.6`) | `THIRD-PARTY-NOTICES.TXT` | 2 | 18,886 | `388c07f579998286e5df706a2e68bf6e01100187ccb0ff0310e26c3383f7b2b2` |
| **.NET WebAssembly SDK Pack Notice** (`Microsoft.NET.Sdk.WebAssembly.Pack` `10.0.14` — build-time only) | `THIRD-PARTY-NOTICES.TXT` | 1 | 76,623 | `66f1d4e44973185519bb4aa8a9718eb22fc7af2cc532e3ae9cfc4c127ee7fc54` |
| **.NET 8.0.1 Runtime Notice** (`System.Memory.Data` `8.0.1`) | `THIRD-PARTY-NOTICES.TXT` | 1 | 68,910 | `b60b2912da28eaa6518593c9e2efb5334ee062d3c42e80d8fdfa806b3dc52977` |
| **Visual Studio SolutionPersistence Notice** (`Microsoft.VisualStudio.SolutionPersistence` `1.0.52` — design-time only) | `NOTICE` | 1 | 48,035 | `2d56342544395b1cc4bb98192a439031362265125a68b8062942383b8df4309a` |
| **.NET 6.0.1 Runtime Notice** (`System.Configuration.ConfigurationManager` `6.0.1`) | `THIRD-PARTY-NOTICES.TXT` | 1 | 47,728 | `404c3a4978896df11ad61b92888dcdd44f272d3e137b6d4e0fc0a1aec31c9dbd` |
| **.NET 5.0.0 Runtime Notice** (`System.ComponentModel.Annotations` `5.0.0`) | `THIRD-PARTY-NOTICES.TXT` | 1 | 44,279 | `78e22d4d24a710d2a09426c09060f3448204778ed506b1da55447a6089b54fae` |
| **Roslyn Analyzers Notice** (`Microsoft.CodeAnalysis.Analyzers` `3.11.0` — design-time only) | `ThirdPartyNotices.txt` | 1 | 14,230 | `0eabe2880daf9bfb25ac160b1e779c5da95a88406dd06cdb570ec7edb5eabb76` |
| **VS Container Tools Notice & EULA** (`Microsoft.VisualStudio.Azure.Containers.Tools.Targets` `1.23.0` — build-time only) | `ThirdPartyNotices.txt` & `EULA.md` | 1 | 14,102 / 11,918 | `3e901aea45ceaa6512ce848332859c3147995ce6c4acfe9c452ffb4b6518b19e`<br>`afcc73c553cdbe610d1bb137eb234805c432dcc73c9035f275eb6b1bd48e2f03` |
| **MSBuild Framework Notice** (`Microsoft.Build.Framework` `18.0.2` — design-time only) | `notices/THIRDPARTYNOTICES.txt` | 1 | 3,166 | `74dc1c6ae57076cd6e4caf9b105f9b61508b8dfefdb5888f4e7656f948a5b8dd` |

> **Distribution Guidance for Umbrella Payloads:** This cryptographic summary does not replace upstream legal files when distributing extracted binaries, self-contained single-file executables, or offline package feeds. Distributors conveying binary releases or mirrored feeds should retain the unmodified upstream `.nupkg` legal files or export the corresponding complete `THIRD-PARTY-NOTICES` payloads alongside this document and the release SBOM.

---

## 5. Container Base Images & Supply-Chain SBOM Provenance

Deployable container images built from this repository use digest-pinned Microsoft official `.NET` base images. No deployable Dockerfile installs additional OS packages via `apt-get`, `apk`, or `dnf` (enforced by `.ci/scripts/validate-dependency-license-policy.cs`).

| Product Dockerfile | Build Stage Base Image | Runtime (Final) Base Image | Notes & License Boundary |
|---|---|---|---|
| [`src/Event.Standalone/Dockerfile`](src/Event.Standalone/Dockerfile) | `mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:fe0fd4e93bd2fbb47c883b7a6369e5c8d3db8bf01cdc5981f6ee35fbdf3ff4fb` | `mcr.microsoft.com/dotnet/runtime-deps:10.0.15-noble-chiseled-extra@sha256:bf8715422b59a65719605d4fe2b8f3f0eb96209b84cb2ed6bf3b5af7d879f148` | Self-contained Linux single-file executable on Ubuntu 24.04 (Noble) chiseled runtime-deps base; `.NET` runtime is `MIT`, OS slices retain their respective Ubuntu/upstream package licenses. |
| [`src/Explore.API/Dockerfile`](src/Explore.API/Dockerfile) | `mcr.microsoft.com/dotnet/sdk:11.0.100@sha256:2794448a07118a6eaf00f29ab5d2bf44928517ce5ff86505a63a69230374f599` | `mcr.microsoft.com/dotnet/aspnet:11.0.0@sha256:ca396ece3f2a2e62c7a03f1d7d710b8bc7e8c9dea5597d091178d9f5bfca13f0` | ASP.NET Core runtime (`MIT`) plus upstream Debian/Linux base OS libraries under their respective licenses. |
| [`src/Explore.Blazor/Dockerfile`](src/Explore.Blazor/Dockerfile) | `mcr.microsoft.com/dotnet/sdk:11.0.100@sha256:2794448a07118a6eaf00f29ab5d2bf44928517ce5ff86505a63a69230374f599` | `mcr.microsoft.com/dotnet/aspnet:11.0.0@sha256:ca396ece3f2a2e62c7a03f1d7d710b8bc7e8c9dea5597d091178d9f5bfca13f0` | ASP.NET Core runtime (`MIT`) plus upstream Debian/Linux base OS libraries under their respective licenses. |
| [`src/Event.MigrationService/Dockerfile`](src/Event.MigrationService/Dockerfile) | `mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:fe0fd4e93bd2fbb47c883b7a6369e5c8d3db8bf01cdc5981f6ee35fbdf3ff4fb` | `mcr.microsoft.com/dotnet/aspnet:10.0.15@sha256:bfd912c83295ce66d4b706ebb8541b9f14259b0e76fbb88b2751f58ce2399d2e` | ASP.NET Core runtime (`MIT`) plus upstream Debian/Linux base OS libraries under their respective licenses. |

- **Embedded Legal Notices in Container Images:** All four deployable Dockerfiles copy root [`LICENSE`](LICENSE) to `/app/LICENSE` and [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) to `/app/THIRD-PARTY-NOTICES.md` alongside `/app/vendor/secretkit` (retained in Docker build contexts via [`.dockerignore`](.dockerignore) and verified by `.ci/scripts/validate-dependency-license-policy.cs`).
- **Automated Container SBOM & Provenance Attestations:** `.github/workflows/_container-build.yml` enables BuildKit/Buildx SBOM (`sbom: true`) and SLSA provenance generation for published container images and verifies OCI attestations via `gh attestation verify`.
- **OS Layer Scope:** Base image OS packages (e.g., glibc, OpenSSL, ICU, tzdata, zlib, ca-certificates) are governed by their respective upstream Linux distribution licenses (including LGPL, GPL, MIT, Apache-2.0, BSD, and OpenSSL licenses) and are inventoried per-image in the Buildx SPDX SBOM attached to each published OCI manifest.

---

## 6. Optional Operator-Pulled Services & Runtime Integrations

Per [`README.md`](README.md#standalone-core-and-optional-services) and [`docs/internal/CI_CD_GOVERNANCE.md`](docs/internal/CI_CD_GOVERNANCE.md#standalone-and-optional-service-license-boundary), the minimum operational deployment of ISLAMU Event is the standalone `Event.Standalone` image with embedded SQLite persistence. All external services declared in [`docker-compose.yml`](docker-compose.yml) or [`src/Explore.AppHost/AppHost.cs`](src/Explore.AppHost/AppHost.cs) communicate strictly across network boundaries and are **optional, operator-pulled third-party software**—never bundled into or relicensed by ISLAMU Event.

| Optional Service / Integration | Reference Manifest / Code | Upstream Image / Origin | Upstream License Posture (Informational) |
|---|---|---|---|
| **PostgreSQL** & **pgvector** | `docker-compose.yml`, `AppHost.cs` | `postgres:18-alpine`, `postgres:13.4`, `pgvector/pgvector:pg18` | `PostgreSQL` License (plus Alpine/Debian OS packages) |
| **Redis** (Session Authority / Cache) | `docker-compose.yml`, `AppHost.cs` | `docker.io/library/redis:7.2.16-alpine@sha256:f8548b29a1f1cb358b5fcfec1e0126beab57ad15776c1e87623f865579f16c5a` | `BSD-3-Clause` for Redis 7.2.16 (plus Alpine OS packages; see [`docs/internal/legal/dependencies/bff-session-redis.md`](docs/internal/legal/dependencies/bff-session-redis.md)) |
| **Valkey** | `docker-compose.yml` | `valkey/valkey@sha256:12ba4f45a7c3e1d0f076acd616cb230834e75a77e8516dde382720af32832d6d` | `BSD-3-Clause` (plus base OS packages) |
| **Keycloak** | `docker-compose.yml`, `AppHost.cs` | `quay.io/keycloak/keycloak:26.1.2` (dev AppHost: `quay.io/phasetwo/phasetwo-keycloak:26`) | `Apache-2.0` (separate third-party image terms) |
| **Cerbos PDP & `cerbosctl`** | `docker-compose.yml`, `AppHost.cs` | `ghcr.io/cerbos/cerbos:0.53.0`, `ghcr.io/cerbos/cerbosctl:0.53.0` | `Apache-2.0` |
| **Mailpit** | `docker-compose.yml`, `AppHost.cs` | `axllent/mailpit:v1.30.0@sha256:0059ef81e492a7192af3816281eed6859eb078bd7bdc58b76757c13e10e53a7d` | `MIT` |
| **MinIO** & **`mc`** | `docker-compose.yml`, `AppHost.cs` | `ghcr.io/coollabsio/minio:latest`, `minio/mc:latest` | `AGPL-3.0-only` (operator-pulled optional S3-compatible service) |
| **Svix Server** | `docker-compose.yml`, `AppHost.cs` | `svix/svix-server:v1.96.1` | `MIT` (upstream server; verify tag/image terms) |
| **Weblate** | `docker-compose.yml`, `AppHost.cs` | `weblate/weblate` | `GPL-3.0-or-later` (operator-pulled optional localization server) |
| **Formbricks** & **Cube.js** | `docker-compose.yml`, `AppHost.cs` | `ghcr.io/formbricks/formbricks:5.2.2@...`, `ghcr.io/formbricks/hub:...`, `cubejs/cube:v1.6.6` | Upstream AGPL/EE & Apache-2.0/MIT component terms (operator-pulled) |
| **ROOST Co-op** & **Osprey** | `docker-compose.yml`, `AppHost.cs` | `ghcr.io/roostorg/coop-*`, `ghcr.io/roostorg/osprey/*` | Upstream ROOST open-source licenses (operator-pulled) |
| **BusyBox** (compose init helper) | `docker-compose.yml` | `busybox:1.37.0-musl` | `GPL-2.0-only` (init container; operator-pulled) |
| **RabbitMQ, Prometheus, Grafana, pgAdmin, CockroachDB, Confluent Kafka** | `AppHost.cs` | Local Aspire development profiles only | Respective upstream MPL-2.0, Apache-2.0, AGPL-3.0, PostgreSQL, BSL, and Confluent Community terms |
| **Optional Browser Analytics Scripts** | `src/Explore.Blazor.Client/wwwroot/js/analytics-bridge.js` | PostHog, Plausible, Rybbit, RudderStack CDN | Disabled by default; loaded only from operator-configured endpoints under each provider's own terms |
| **Optional AI Model Providers** | [`ai-bom.v1.json`](ai-bom.v1.json) | OpenAI, Azure OpenAI, Anthropic, or operator-hosted OpenAI-compatible endpoints (Ollama, vLLM, etc.) | No model weights are bundled in ISLAMU Event; external APIs/weights follow each operator-selected provider's terms |

> **Air-Gapped / Mirroring Warning:** If a distributor mirrors, bundles, or preloads any optional service image into an offline package, that distributor must separately capture the exact image digest, upstream license evidence, complete image SBOM, required notices, and any corresponding-source offers (especially for GPL/AGPL container images such as MinIO, Weblate, Formbricks, or BusyBox).

---

## 7. Development, Testing, Analysis & Release-Engineering Tooling

The components in this section are used exclusively for local development, code generation, static analysis, automated testing, benchmarking, or release engineering. **None of these packages or tools are shipped in deployable ISLAMU Event product runtime artifacts.**

### 7.1 Local .NET CLI Tools ([`dotnet-tools.json`](dotnet-tools.json))

| Tool Package | Version | License | Copyright / Authors | Source |
|---|---|---|---|---|
| `NSwag.ConsoleCore` (`nswag`) | `14.6.3` | `MIT` | Copyright © Rico Suter and contributors | [Upstream](https://github.com/RicoSuter/NSwag) |
| `dotnet-ef` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/efcore) |

### 7.2 External Build, Release & Assurance Executables (Not Vendored)

| Tool / Image | Pinned Version | Role | License & Provenance Record |
|---|---|---|---|
| **git-cliff** | `2.14.2` ([`eng/release/toolchain.lock.json`](eng/release/toolchain.lock.json)) | Offline changelog renderer (operator-supplied release toolchain) | `MIT OR Apache-2.0` (`MIT` selected); SHA-256 digests pinned per platform; see [`docs/internal/legal/dependencies/git-cliff.md`](docs/internal/legal/dependencies/git-cliff.md) |
| **Cerbos Policy Compiler** (`cerbos`) | `0.53.0` | CI/local Cerbos YAML policy compilation & test verification | `Apache-2.0`; see [`docs/internal/legal/dependencies/testing-assurance.md`](docs/internal/legal/dependencies/testing-assurance.md) |
| **Playwright Chrome Headless Shell & FFmpeg** | Headless Shell `156.0.8078.4` (rev `1248`); FFmpeg `n7.0.1-playwright-build-1013` | External developer/CI browser assurance cache (excluded from repo & product bundles) | Chromium `BSD-3-Clause` + aggregate third-party notices (`LICENSE.headless_shell`), Google executable terms, FFmpeg `LGPL-2.1` (`COPYING.LGPLv2.1`); see [`docs/internal/legal/dependencies/testing-assurance.md`](docs/internal/legal/dependencies/testing-assurance.md) |
| **k6** | External load-testing CLI | Performance/load testing harness | External tool boundary; see [`docs/internal/adr/ADR-testing-assurance-k6-tooling.md`](docs/internal/adr/ADR-testing-assurance-k6-tooling.md) |
| **PostGIS Dev Container** | `docker.io/postgis/postgis:18-3.6-alpine@sha256:ffcf0c4b904e41b9779f8098007fb5a9484025319c18c70cf8e1bcebb742b9b7` | Isolated development-only Aspire spatial profile | Packaging `MIT`, PostGIS extension `GPL-2.0`; never shipped; see [`docs/internal/legal/dependencies/postgis-agent-image.md`](docs/internal/legal/dependencies/postgis-agent-image.md) |

### 7.3 Visible Dependency-Policy Exceptions (`.ci/scripts/validate-dependency-license-policy.cs`)

| Package | Version | Scope | License / Metadata Status | Policy Posture |
|---|---|---|---|---|
| `SonarAnalyzer.CSharp` | `10.31.0.145097` | Dev-only Roslyn analyzer (`Explore.AppHost`, `PrivateAssets="all"`) | `SONAR-Source-Available-1.0` (non-OSS) | Permitted strictly as a non-shipped build analyzer; never shipped at runtime. |
| `Microsoft.VisualStudio.Azure.Containers.Tools.Targets` | `1.23.0` | IDE/build container tooling targets | Microsoft VS Container Tools `EULA.md` (non-OSS) | Permitted strictly as non-shipped build tooling; never shipped at runtime. |
| `NetArchTest.Rules` | `1.3.2` | Test-only (`Event.Architecture.Tests`) | NuGet `.nuspec` omits license metadata (`Copyright (c) 2021 Ben Morris`; upstream repo declares MIT) | Kept explicitly visible until replaced or metadata is resolved; never shipped. |
| `Microsoft.Data.SqlClient.SNI.runtime` | `6.0.2` | Optional Windows SQL Server native SNI runtime | Microsoft Software License Terms (`LICENSE.txt`, non-OSS) | Exact-version approval only; Linux PostgreSQL/SQLite builds exclude Windows SNI binaries. |

### 7.4 Additional Development, Tooling & Test-Only NuGet Packages (131 Packages)

Resolved exclusively in the 32 non-shipped `packages.lock.json` files (`Explore.AppHost`, `Explore.Diagnostic`, `eng/*`, `tests/*`, `.agents/hooks`), excluding packages already listed in [Section 3.2](#32-complete-alphabetical-inventory-of-resolved-src-nuget-packages-316-packages):

| Package | Version | License | Copyright / Authors | Source |
|---|---|---|---|---|
| `AngleSharp` | `1.5.2` | `MIT` | Copyright 2013-2026, AngleSharp. | [Upstream](https://github.com/AngleSharp/AngleSharp) |
| `AngleSharp.Css` | `1.0.0-beta.224` | `MIT` | Copyright 2016-2026, AngleSharp | [Upstream](https://github.com/AngleSharp/AngleSharp.Css) |
| `AngleSharp.Diffing` | `1.1.1` | `MIT` | Egil Hansen | [Upstream](https://github.com/AngleSharp/AngleSharp.Diffing) |
| `Argon` | `0.35.2` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/Argon) |
| `Aspire.Dashboard.Sdk.linux-x64` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.AppHost` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.DevTunnels` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.Orchestration.linux-x64` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.PostgreSQL` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.RabbitMQ` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.Redis` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `Aspire.Hosting.Testing` | `13.6.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/aspire) |
| `AspNetCore.HealthChecks.NpgSql` | `9.0.0` | `Apache-2.0` | Authors: Xabaril Contributors | [Upstream](https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks) |
| `AspNetCore.HealthChecks.Rabbitmq` | `9.0.0` | `Apache-2.0` | Authors: Xabaril Contributors | [Upstream](https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks) |
| `AspNetCore.HealthChecks.Uris` | `9.0.0` | `Apache-2.0` | Authors: Xabaril Contributors | [Upstream](https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks) |
| `BenchmarkDotNet` | `0.15.8` | `MIT` | .NET Foundation and contributors | [Upstream](https://github.com/dotnet/BenchmarkDotNet) |
| `BenchmarkDotNet.Annotations` | `0.15.8` | `MIT` | .NET Foundation and contributors | [Upstream](https://github.com/dotnet/BenchmarkDotNet) |
| `Bogus` | `35.6.5` | `MIT` (file) | Copyright (c) 2015 Brian Chavez; faker.js Copyright (c) 2014–2015 Matthew Bergman & Marak Squires | [Upstream](https://github.com/bchavez/Bogus) |
| `BouncyCastle.Cryptography` | `2.7.0` | `MIT` | Copyright © Legion of the Bouncy Castle Inc. 2000-2026 | [Upstream](https://github.com/bcgit/bc-csharp) |
| `bunit` | `2.8.6` | `MIT` | Egil Hansen | [Upstream](https://github.com/bUnit-dev/bUnit) |
| `Castle.Core` | `5.1.1` | `Apache-2.0` | Copyright (c) 2004-2022 Castle Project | [Upstream](https://github.com/castleproject/Core) |
| `CommandLineParser` | `2.9.1` | `MIT` (file) | Copyright (c) 2005–2020 Giacomo Stelluti Scala & Contributors | [Upstream](https://github.com/commandlineparser/commandline) |
| `DiffEngine` | `19.3.3` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/DiffEngine) |
| `Docker.DotNet.Enhanced` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.Handler.Abstractions` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.LegacyHttp` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.NativeHttp` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.NPipe` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.Unix` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `Docker.DotNet.Enhanced.X509` | `4.3.3` | `MIT` | Copyright (c) .NET Foundation and Contributors; Andre Hofmeister | [Upstream](https://github.com/testcontainers/Docker.DotNet/) |
| `DotNetEnv` | `3.2.0` | `MIT` (file) | Copyright (c) 2016 Toni Solarin-Sodara | [Upstream](https://github.com/tonerdo/dotnet-env) |
| `EmptyFiles` | `8.18.2` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/EmptyFiles) |
| `Fractions` | `7.3.0` | `BSD-2-Clause` (file) | Copyright (c) 2013–2023 Daniel Mueller | [Upstream](https://github.com/danm-de/Fractions) |
| `Gee.External.Capstone` | `2.3.0` | `MIT` | Copyright (c) Ahmed Garhy | [Upstream](https://github.com/9ee1/Capstone.NET) |
| `Grpc.AspNetCore` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.AspNetCore.Server` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.AspNetCore.Server.ClientFactory` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Core.Api` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Client` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.ClientFactory` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Grpc.Net.Common` | `2.83.0` | `Apache-2.0` | Copyright 2019 The gRPC Authors | [Upstream](https://github.com/grpc/grpc-dotnet) |
| `Hex1b` | `0.168.0` | `MIT` | Copyright (c) 2024 Mitch Denny | [Upstream](https://github.com/mitchdenny/hex1b) |
| `Iced` | `1.21.0` | `MIT` | Copyright (C) 2018-present iced project and contributors | [Upstream](https://github.com/icedland/iced) |
| `KubernetesClient` | `19.0.2` | `Apache-2.0` | 2017 The Kubernetes Project Authors | [Upstream](https://github.com/kubernetes-client/csharp) |
| `MessagePack` | `3.1.9` | `MIT` | © Yoshifumi Kawai and contributors. All rights reserved. | [Upstream](https://github.com/MessagePack-CSharp/MessagePack-CSharp) |
| `MessagePackAnalyzer` | `3.1.9` | `MIT` | © Yoshifumi Kawai and contributors. All rights reserved. | [Upstream](https://github.com/MessagePack-CSharp/MessagePack-CSharp) |
| `MessagePack.Annotations` | `3.1.9` | `MIT` | © Yoshifumi Kawai and contributors. All rights reserved. | [Upstream](https://github.com/MessagePack-CSharp/MessagePack-CSharp) |
| `Microsoft.ApplicationInsights` | `2.23.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Microsoft/ApplicationInsights-dotnet) |
| `Microsoft.AspNetCore.Mvc.Testing` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.AspNetCore.TestHost` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Bcl.AsyncInterfaces` | `6.0.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `Microsoft.CodeAnalysis.Common` | `4.14.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.CodeAnalysis.CSharp` | `4.14.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/roslyn) |
| `Microsoft.Data.Sqlite` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Diagnostics.NETCore.Client` | `0.2.510501` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/diagnostics) |
| `Microsoft.Diagnostics.Runtime` | `3.1.512801` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Microsoft/clrmd) |
| `Microsoft.Diagnostics.Tracing.TraceEvent` | `3.1.21` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/Microsoft/perfview) |
| `Microsoft.DiaSymReader` | `2.2.9` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.DotNet.ILCompiler` | `10.0.9` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.DotNet.PlatformAbstractions` | `3.1.6` | `MIT` (file) | Copyright (c) .NET Foundation and Contributors; © Microsoft Corporation | [Upstream](https://github.com/dotnet/core-setup) |
| `Microsoft.EntityFrameworkCore.InMemory` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Abstractions` | `10.0.12` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.CommandLine` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.EnvironmentVariables` | `10.0.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.FileExtensions` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.Json` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Configuration.UserSecrets` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.DependencyModel` | `10.0.8` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileProviders.Physical` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.FileSystemGlobbing` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Hosting` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Abstractions` | `10.0.12` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Console` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.Debug` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.EventLog` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Logging.EventSource` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.Extensions.Primitives` | `10.0.12` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.NET.ILLink.Tasks` | `10.0.9` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Microsoft.NET.StringTools` | `18.4.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/msbuild) |
| `Microsoft.Playwright` | `1.64.1` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/playwright-dotnet) |
| `Microsoft.Testing.Extensions.CodeCoverage` | `18.9.0` | Microsoft .NET Library Terms (non-OSS) | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/codecoverage) |
| `Microsoft.Testing.Extensions.Telemetry` | `2.3.3` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/testfx) |
| `Microsoft.Testing.Extensions.TrxReport` | `2.3.3` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/testfx) |
| `Microsoft.Testing.Extensions.TrxReport.Abstractions` | `2.3.3` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/testfx) |
| `Microsoft.Testing.Platform` | `2.3.3` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/testfx) |
| `Microsoft.Testing.Platform.MSBuild` | `2.3.3` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/testfx) |
| `Microsoft.VisualStudio.Threading.Only` | `17.14.15` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/vs-threading) |
| `Microsoft.VisualStudio.Validation` | `17.13.22` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/vs-validation) |
| `ModelContextProtocol` | `1.4.1` | `Apache-2.0` | © Model Context Protocol a Series of LF Projects, LLC. | [Upstream](https://github.com/modelcontextprotocol/csharp-sdk) |
| `ModelContextProtocol.Core` | `1.4.1` | `Apache-2.0` | © Model Context Protocol a Series of LF Projects, LLC. | [Upstream](https://github.com/modelcontextprotocol/csharp-sdk) |
| `Mono.Cecil` | `0.11.3` | `MIT` (legacy URL) | Authors: Jb Evain | [Upstream](https://github.com/jbevain/cecil/) |
| `Nerdbank.MessagePack` | `1.2.4` | `MIT` | © Andrew Arnott. All rights reserved. | [Upstream](https://github.com/AArnott/Nerdbank.MessagePack) |
| `Nerdbank.Streams` | `2.13.16` | `MIT` | © Andrew Arnott. All rights reserved. | [Upstream](https://github.com/AArnott/Nerdbank.Streams) |
| `NetArchTest.Rules` | `1.3.2` | *(missing in NuGet metadata; policy exception)* | Copyright (c) 2021 Ben Morris | [Upstream](https://github.com/BenMorris/NetArchTest) |
| `Newtonsoft.Json` | `13.0.4` | `MIT` | Copyright © James Newton-King 2008 | [Upstream](https://github.com/JamesNK/Newtonsoft.Json) |
| `NSubstitute` | `6.0.0` | `BSD-3-Clause` | Authors: Anthony Egerton, David Tchepak, Alexandr Nikitin, Oleksandr Povar | [Upstream](https://github.com/nsubstitute/NSubstitute) |
| `OpenTelemetry.Exporter.Zipkin` | `1.17.0` | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet) |
| `OpenTelemetry.Instrumentation.EventCounters` | `1.17.0-alpha.1` | `Apache-2.0` | Copyright The OpenTelemetry Authors | [Upstream](https://github.com/open-telemetry/opentelemetry-dotnet-contrib) |
| `Perfolizer` | `0.6.1` | `MIT` | Copyright (C) 2020-2025 Andrey Akinshin | [Upstream](https://github.com/AndreyAkinshin/perfolizer) |
| `Polly.Extensions` | `8.7.0` | `BSD-3-Clause` | Copyright (c) 2015-2026, App vNext | [Upstream](https://github.com/App-vNext/Polly) |
| `PolyType` | `1.3.1` | `MIT` | 2024 (Authors: Eirik Tsarpalis) | [Upstream](https://github.com/eiriktsarpalis/PolyType) |
| `Pragmastat` | `3.2.4` | `MIT` | Copyright (C) 2025 Andrey Akinshin | [Upstream](https://github.com/AndreyAkinshin/pragmastat) |
| `QRCoder` | `1.7.0` | `MIT` | Copyright © 2013-2025 Raffael Herrmann. Copyright © 2024-2025 Shane Krueger. All rights reserved. | [Upstream](https://github.com/Shane32/QRCoder) |
| `RabbitMQ.Client` | `7.2.2` | `Apache-2.0 OR MPL-2.0` (using `Apache-2.0`) | Copyright (c) 2007-2026 Broadcom. All Rights Reserved. The term "Broadcom" refers to Broadcom Inc. and/or its subsidiaries. | [Upstream](https://github.com/rabbitmq/rabbitmq-dotnet-client) |
| `Respawn` | `7.0.0` | `Apache-2.0` | Copyright Jimmy Bogard | [Upstream](https://github.com/jbogard/Respawn) |
| `runtime.linux-x64.Microsoft.DotNet.ILCompiler` | `10.0.9` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `Semver` | `3.0.0` | `MIT` | Copyright © 2013-2024 Jeff Walker, Max Hauser | [Upstream](https://github.com/WalkerCodeRanger/semver) |
| `SharpZipLib` | `1.4.2` | `MIT` | Copyright © 2000-2022 SharpZipLib Contributors | [Upstream](https://github.com/icsharpcode/SharpZipLib) |
| `SimpleInfoName` | `3.2.0` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/SimpleInfoName) |
| `SonarAnalyzer.CSharp` | `10.31.0.145097` | `SONAR-Source-Available-1.0` (non-OSS exception) | Copyright © SonarSource Sàrl | [Upstream](https://github.com/SonarSource/sonar-dotnet) |
| `SSH.NET` | `2026.0.0` | `MIT` | Copyright © Renci 2010-2026 | [Upstream](https://github.com/sshnet/SSH.NET) |
| `StackExchange.Redis` | `2.13.17` | `MIT` | 2014 - 2026 Stack Exchange, Inc. | [Upstream](https://github.com/StackExchange/StackExchange.Redis/) |
| `StreamJsonRpc` | `2.25.29` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/microsoft/vs-streamjsonrpc) |
| `Superpower` | `3.0.0` | `Apache-2.0` | Authors: Datalust, Superpower Contributors, Sprache Contributors | [Upstream](https://github.com/datalust/superpower) |
| `System.CodeDom` | `9.0.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Diagnostics.EventLog` | `10.0.10` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.IO.Hashing` | `10.0.14` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/dotnet) |
| `System.Management` | `9.0.5` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/runtime) |
| `System.Reflection.TypeExtensions` | `4.7.0` | `MIT` | © Microsoft Corporation. All rights reserved. | [Upstream](https://github.com/dotnet/corefx) |
| `Testcontainers` | `4.13.0` | `MIT` | Copyright (c) 2019 - 2026 Andre Hofmeister and other authors | [Upstream](https://github.com/testcontainers/testcontainers-dotnet) |
| `Testcontainers.Keycloak` | `4.13.0` | `MIT` | Copyright (c) 2019 - 2026 Andre Hofmeister and other authors | [Upstream](https://github.com/testcontainers/testcontainers-dotnet) |
| `Testcontainers.PostgreSql` | `4.13.0` | `MIT` | Copyright (c) 2019 - 2026 Andre Hofmeister and other authors | [Upstream](https://github.com/testcontainers/testcontainers-dotnet) |
| `Testcontainers.RabbitMq` | `4.13.0` | `MIT` | Copyright (c) 2019 - 2026 Andre Hofmeister and other authors | [Upstream](https://github.com/testcontainers/testcontainers-dotnet) |
| `Testcontainers.Redis` | `4.13.0` | `MIT` | Copyright (c) 2019 - 2026 Andre Hofmeister and other authors | [Upstream](https://github.com/testcontainers/testcontainers-dotnet) |
| `TUnit` | `1.63.0` | `MIT` | Copyright (c) Tom Longhurst 2026 | [Upstream](https://github.com/thomhurst/TUnit) |
| `TUnit.Assertions` | `1.63.0` | `MIT` | Copyright (c) Tom Longhurst 2026 | [Upstream](https://github.com/thomhurst/TUnit) |
| `TUnit.Core` | `1.63.0` | `MIT` | Copyright (c) Tom Longhurst 2026 | [Upstream](https://github.com/thomhurst/TUnit) |
| `TUnit.Engine` | `1.63.0` | `MIT` | Copyright (c) Tom Longhurst 2026 | [Upstream](https://github.com/thomhurst/TUnit) |
| `Verify` | `31.28.0` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/Verify) |
| `Verify.TUnit` | `31.28.0` | `MIT` | Copyright 2026. All rights reserved (VerifyTests contributors) | [Upstream](https://github.com/VerifyTests/Verify) |

---

## 8. Verification, Maintenance & Governance References

### 8.1 Reproducible Compliance Verification Commands

Whenever dependencies, fonts, vendored archives, or container base images change, maintainers must update this document and run the repository compliance gates:

```bash
# 1. Verify deterministic NuGet lockfiles (no floating resolution drift)
dotnet restore Explore.slnx --locked-mode

# 2. Enforce repository dependency-license allow/deny policy, THIRD-PARTY-NOTICES.md lockfile sync, and container legal-notice embedding
dotnet run .ci/scripts/validate-dependency-license-policy.cs -- .

# 3. Verify cryptographic integrity of vendored SecretKit packages
(cd vendor/secretkit && sha256sum --check packages.sha256)

# 4. Audit direct and transitive NuGet packages for known security advisories
dotnet list Explore.slnx package --vulnerable --include-transitive --no-restore
```

### 8.2 Authoritative Repository Legal & Governance Documents

- [`LICENSE`](LICENSE) — Public `AGPL-3.0-or-later` license for ISLAMU Event.
- [`legal/CLA.md`](legal/CLA.md) — ISLAMU Contributor License Agreement v1.0.
- [`legal/ISLAMU-organizational-use-license.txt`](legal/ISLAMU-organizational-use-license.txt) — Bilateral Organizational-Use (Anti-SaaS) License Agreement.
- [`docs/internal/legal/IP_GOVERNANCE.md`](docs/internal/legal/IP_GOVERNANCE.md) — IP Protection, Clean-Room Governance, and Dependency Gate Policy.
- [`docs/internal/CI_CD_GOVERNANCE.md`](docs/internal/CI_CD_GOVERNANCE.md#dependency-license-policy) — CI Dependency License Policy and Standalone/Optional Service Boundary.
- [`docs/internal/legal/dependencies/`](docs/internal/legal/dependencies/) — Per-dependency provenance and admission records (`inter.md`, `mapperly.md`, `secretkit.md`, `guideflow.md`, `bff-session-redis.md`, `dotnet-browser-runtime.md`, `dotnet-cryptography.md`, `dotnet-october-2026-security-patches.md`, `testing-assurance.md`, `git-cliff.md`, `postgis-agent-image.md`, `setup-assistant-ui.md`).
- [`ai-bom.v1.json`](ai-bom.v1.json) — CycloneDX 1.6 AI Bill of Materials (EU AI Act transparency record).

---

## 9. Appendix: Complete Verbatim License Texts

Each open-source and font license referenced in the component inventories above is reproduced verbatim below. Component-specific copyright lines appear in [Section 2](#2-bundled-fonts-vendored-packages-media-assets--protocol-schemas), [Section 3](#3-shipped-product-nuget-dependencies-src-lockfile-closure), [Section 4](#4-upstream-embedded-notice-payloads--mandatory-attributions), and [Section 7](#7-development-testing-analysis--release-engineering-tooling).

### Appendix A: MIT License (`MIT`)

```text
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

### Appendix B: Apache License, Version 2.0 (`Apache-2.0`)

```text
                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   APPENDIX: How to apply the Apache License to your work.

      To apply the Apache License to your work, attach the following
      boilerplate notice, with the fields enclosed by brackets "[]"
      replaced with your own identifying information. (Don't include
      the brackets!)  The text should be enclosed in the appropriate
      comment syntax for the file format. We also recommend that a
      file or class name and description of purpose be included on the
      same "printed page" as the copyright notice for easier
      identification within third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```

---

### Appendix C: BSD 3-Clause License (`BSD-3-Clause`)

```text
BSD 3-Clause License

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

---

### Appendix D: BSD 2-Clause License (`BSD-2-Clause`)

```text
BSD 2-Clause License

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

---

### Appendix E: PostgreSQL License (`PostgreSQL`)

```text
Permission to use, copy, modify, and distribute this software and its
documentation for any purpose, without fee, and without a written agreement
is hereby granted, provided that the above copyright notice and this
paragraph and the following two paragraphs appear in all copies.

IN NO EVENT SHALL THE COPYRIGHT HOLDER BE LIABLE TO ANY PARTY FOR DIRECT,
INDIRECT, SPECIAL, INCIDENTAL, OR CONSEQUENTIAL DAMAGES, INCLUDING LOST
PROFITS, ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION,
EVEN IF THE COPYRIGHT HOLDER HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

THE COPYRIGHT HOLDER SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A
PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS" BASIS,
AND THE COPYRIGHT HOLDER HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT,
UPDATES, ENHANCEMENTS, OR MODIFICATIONS.
```

---

### Appendix F: Mozilla Public License Version 2.0 (`MPL-2.0`)

```text
Mozilla Public License Version 2.0
==================================

1. Definitions
--------------

1.1. "Contributor"
    means each individual or legal entity that creates, contributes to
    the creation of, or owns Covered Software.

1.2. "Contributor Version"
    means the combination of the Contributions of others (if any) used
    by a Contributor and that particular Contributor's Contribution.

1.3. "Contribution"
    means Covered Software of a particular Contributor.

1.4. "Covered Software"
    means Source Code Form to which the initial Contributor has attached
    the notice in Exhibit A, the Executable Form of such Source Code
    Form, and Modifications of such Source Code Form, in each case
    including portions thereof.

1.5. "Incompatible With Secondary Licenses"
    means

    (a) that the initial Contributor has attached the notice described
        in Exhibit B to the Covered Software; or

    (b) that the Covered Software was made available under the terms of
        version 1.1 or earlier of the License, but not also under the
        terms of a Secondary License.

1.6. "Executable Form"
    means any form of the work other than Source Code Form.

1.7. "Larger Work"
    means a work that combines Covered Software with other material, in
    a separate file or files, that is not Covered Software.

1.8. "License"
    means this document.

1.9. "Licensable"
    means having the right to grant, to the maximum extent possible,
    whether at the time of the initial grant or subsequently, any and
    all of the rights conveyed by this License.

1.10. "Modifications"
    means any of the following:

    (a) any file in Source Code Form that results from an addition to,
        deletion from, or modification of the contents of Covered
        Software; or

    (b) any new file in Source Code Form that contains any Covered
        Software.

1.11. "Patent Claims" of a Contributor
    means any patent claim(s), including without limitation, method,
    process, and apparatus claims, in any patent Licensable by such
    Contributor that would be infringed, but for the grant of the
    License, by the making, using, selling, offering for sale, having
    made, import, or transfer of either its Contributions or its
    Contributor Version.

1.12. "Secondary License"
    means either the GNU General Public License, Version 2.0, the GNU
    Lesser General Public License, Version 2.1, the GNU Affero General
    Public License, Version 3.0, or any later versions of those
    licenses.

1.13. "Source Code Form"
    means the form of the work preferred for making modifications.

1.14. "You" (or "Your")
    means an individual or a legal entity exercising rights under this
    License. For legal entities, "You" includes any entity that
    controls, is controlled by, or is under common control with You. For
    purposes of this definition, "control" means (a) the power, direct
    or indirect, to cause the direction or management of such entity,
    whether by contract or otherwise, or (b) ownership of more than
    fifty percent (50%) of the outstanding shares or beneficial
    ownership of such entity.

2. License Grants and Conditions
--------------------------------

2.1. Grants

Each Contributor hereby grants You a world-wide, royalty-free,
non-exclusive license:

(a) under intellectual property rights (other than patent or trademark)
    Licensable by such Contributor to use, reproduce, make available,
    modify, display, perform, distribute, and otherwise exploit its
    Contributions, either on an unmodified basis, with Modifications, or
    as part of a Larger Work; and

(b) under Patent Claims of such Contributor to make, use, sell, offer
    for sale, have made, import, and otherwise transfer either its
    Contributions or its Contributor Version.

2.2. Effective Date

The licenses granted in Section 2.1 with respect to any Contribution
become effective for each Contribution on the date the Contributor first
distributes such Contribution.

2.3. Limitations on Grant Scope

The licenses granted in this Section 2 are the only rights granted under
this License. No additional rights or licenses will be implied from the
distribution or licensing of Covered Software under this License.
Notwithstanding Section 2.1(b) above, no patent license is granted by a
Contributor:

(a) for any code that a Contributor has removed from Covered Software;
    or

(b) for infringements caused by: (i) Your and any other third party's
    modifications of Covered Software, or (ii) the combination of its
    Contributions with other software (except as part of its Contributor
    Version); or

(c) under Patent Claims infringed by Covered Software in the absence of
    its Contributions.

This License does not grant any rights in the trademarks, service marks,
or logos of any Contributor (except as may be necessary to comply with
the notice requirements in Section 3.4).

2.4. Subsequent Licenses

No Contributor makes additional grants as a result of Your choice to
distribute the Covered Software under a subsequent version of this
License (see Section 10.2) or under the terms of a Secondary License (if
permitted under the terms of Section 3.3).

2.5. Representation

Each Contributor represents that the Contributor believes its
Contributions are its original creation(s) or it has sufficient rights
to grant the rights to its Contributions conveyed by this License.

2.6. Fair Use

This License is not intended to limit any rights You have under
applicable copyright doctrines of fair use, fair dealing, or other
equivalents.

2.7. Conditions

Sections 3.1, 3.2, 3.3, and 3.4 are conditions of the licenses granted
in Section 2.1.

3. Responsibilities
-------------------

3.1. Distribution of Source Form

All distribution of Covered Software in Source Code Form, including any
Modifications that You create or to which You contribute, must be under
the terms of this License. You must inform recipients that the Source
Code Form of the Covered Software is governed by the terms of this
License, and how they can obtain a copy of this License. You may not
attempt to alter or restrict the recipients' rights in the Source Code
Form.

3.2. Distribution of Executable Form

If You distribute Covered Software in Executable Form then:

(a) such Covered Software must also be made available in Source Code
    Form, as described in Section 3.1, and You must inform recipients of
    the Executable Form how they can obtain a copy of such Source Code
    Form by reasonable means in a timely manner, at a charge no more
    than the cost of distribution to the recipient; and

(b) You may distribute such Executable Form under the terms of this
    License, or sublicense it under different terms, provided that the
    license for the Executable Form does not attempt to limit or alter
    the recipients' rights in the Source Code Form under this License.

3.3. Distribution of a Larger Work

You may create and distribute a Larger Work under terms of Your choice,
provided that You also comply with the requirements of this License for
the Covered Software. If the Larger Work is a combination of Covered
Software with a work governed by one or more Secondary Licenses, and the
Covered Software is not Incompatible With Secondary Licenses, this
License permits You to additionally distribute such Covered Software
under the terms of such Secondary License(s), so that the recipient of
the Larger Work may, at their option, further distribute the Covered
Software under the terms of either this License or such Secondary
License(s).

3.4. Notices

You may not remove or alter the substance of any license notices
(including copyright notices, patent notices, disclaimers of warranty,
or limitations of liability) contained within the Source Code Form of
the Covered Software, except that You may alter any license notices to
the extent required to remedy known factual inaccuracies.

3.5. Application of Additional Terms

You may choose to offer, and to charge a fee for, warranty, support,
indemnity or liability obligations to one or more recipients of Covered
Software. However, You may do so only on Your own behalf, and not on
behalf of any Contributor. You must make it absolutely clear that any
such warranty, support, indemnity, or liability obligation is offered by
You alone, and You hereby agree to indemnify every Contributor for any
liability incurred by such Contributor as a result of warranty, support,
indemnity or liability terms You offer. You may include additional
disclaimers of warranty and limitations of liability specific to any
jurisdiction.

4. Inability to Comply Due to Statute or Regulation
---------------------------------------------------

If it is impossible for You to comply with any of the terms of this
License with respect to some or all of the Covered Software due to
statute, judicial order, or regulation then You must: (a) comply with
the terms of this License to the maximum extent possible; and (b)
describe the limitations and the code they affect. Such description must
be placed in a text file included with all distributions of the Covered
Software under this License. Except to the extent prohibited by statute
or regulation, such description must be sufficiently detailed for a
recipient of ordinary skill to be able to understand it.

5. Termination
--------------

5.1. The rights granted under this License will terminate automatically
if You fail to comply with any of its terms. However, if You become
compliant, then the rights granted under this License from a particular
Contributor are reinstated (a) provisionally, unless and until such
Contributor explicitly and finally terminates Your grants, and (b) on an
ongoing basis, if such Contributor fails to notify You of the
non-compliance by some reasonable means prior to 60 days after You have
come back into compliance. Moreover, Your grants from a particular
Contributor are reinstated on an ongoing basis if such Contributor
notifies You of the non-compliance by some reasonable means, this is the
first time You have received notice of non-compliance with this License
from such Contributor, and You become compliant prior to 30 days after
Your receipt of the notice.

5.2. If You initiate litigation against any entity by asserting a patent
infringement claim (excluding declaratory judgment actions,
counter-claims, and cross-claims) alleging that a Contributor Version
directly or indirectly infringes any patent, then the rights granted to
You by any and all Contributors for the Covered Software under Section
2.1 of this License shall terminate.

5.3. In the event of termination under Sections 5.1 or 5.2 above, all
end user license agreements (excluding distributors and resellers) which
have been validly granted by You or Your distributors under this License
prior to termination shall survive termination.

************************************************************************
*                                                                      *
*  6. Disclaimer of Warranty                                           *
*  -------------------------                                           *
*                                                                      *
*  Covered Software is provided under this License on an "as is"       *
*  basis, without warranty of any kind, either expressed, implied, or  *
*  statutory, including, without limitation, warranties that the       *
*  Covered Software is free of defects, merchantable, fit for a        *
*  particular purpose or non-infringing. The entire risk as to the     *
*  quality and performance of the Covered Software is with You.        *
*  Should any Covered Software prove defective in any respect, You     *
*  (not any Contributor) assume the cost of any necessary servicing,   *
*  repair, or correction. This disclaimer of warranty constitutes an   *
*  essential part of this License. No use of any Covered Software is   *
*  authorized under this License except under this disclaimer.         *
*                                                                      *
************************************************************************

************************************************************************
*                                                                      *
*  7. Limitation of Liability                                          *
*  --------------------------                                          *
*                                                                      *
*  Under no circumstances and under no legal theory, whether tort      *
*  (including negligence), contract, or otherwise, shall any           *
*  Contributor, or anyone who distributes Covered Software as          *
*  permitted above, be liable to You for any direct, indirect,         *
*  special, incidental, or consequential damages of any character      *
*  including, without limitation, damages for lost profits, loss of    *
*  goodwill, work stoppage, computer failure or malfunction, or any    *
*  and all other commercial damages or losses, even if such party      *
*  shall have been informed of the possibility of such damages. This   *
*  limitation of liability shall not apply to liability for death or   *
*  personal injury resulting from such party's negligence to the       *
*  extent applicable law prohibits such limitation. Some               *
*  jurisdictions do not allow the exclusion or limitation of           *
*  incidental or consequential damages, so this exclusion and          *
*  limitation may not apply to You.                                    *
*                                                                      *
************************************************************************

8. Litigation
-------------

Any litigation relating to this License may be brought only in the
courts of a jurisdiction where the defendant maintains its principal
place of business and such litigation shall be governed by laws of that
jurisdiction, without reference to its conflict-of-law provisions.
Nothing in this Section shall prevent a party's ability to bring
cross-claims or counter-claims.

9. Miscellaneous
----------------

This License represents the complete agreement concerning the subject
matter hereof. If any provision of this License is held to be
unenforceable, such provision shall be reformed only to the extent
necessary to make it enforceable. Any law or regulation which provides
that the language of a contract shall be construed against the drafter
shall not be used to construe this License against a Contributor.

10. Versions of the License
---------------------------

10.1. New Versions

Mozilla Foundation is the license steward. Except as provided in Section
10.3, no one other than the license steward has the right to modify or
publish new versions of this License. Each version will be given a
distinguishing version number.

10.2. Effect of New Versions

You may distribute the Covered Software under the terms of the version
of the License under which You originally received the Covered Software,
or under the terms of any subsequent version published by the license
steward.

10.3. Modified Versions

If you create software not governed by this License, and you want to
create a new license for such software, you may create and use a
modified version of this License if you rename the license and remove
any references to the name of the license steward (except to note that
such modified license differs from this License).

10.4. Distributing Source Code Form that is Incompatible With Secondary
Licenses

If You choose to distribute Source Code Form that is Incompatible With
Secondary Licenses under the terms of this version of the License, the
notice described in Exhibit B of this License must be attached.

Exhibit A - Source Code Form License Notice
-------------------------------------------

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at https://mozilla.org/MPL/2.0/.

If it is not possible or desirable to put the notice in a particular
file, then You may include the notice in a location (such as a LICENSE
file in a relevant directory) where a recipient would be likely to look
for such a notice.

You may add additional accurate notices of copyright ownership.

Exhibit B - "Incompatible With Secondary Licenses" Notice
---------------------------------------------------------

  This Source Code Form is "Incompatible With Secondary Licenses", as
  defined by the Mozilla Public License, v. 2.0.
```

---

### Appendix G: Bouncy Castle License (MIT-Equivalent)

Applies to `BouncyCastle.Cryptography` (`2.6.2` / `2.7.0`) and `Portable.BouncyCastle` (`1.9.0`):

```text
Copyright (c) 2000-2025 The Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org).

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sub license, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions: The above copyright notice and this
permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

---

### Appendix H: SIL Open Font License, Version 1.1 (`OFL-1.1`)

Applies to `Inter` 4.1 (`Copyright (c) 2016 The Inter Project Authors`, [`src/Explore.Blazor/wwwroot/fonts/inter/LICENSE.txt`](src/Explore.Blazor/wwwroot/fonts/inter/LICENSE.txt)) and `Noto Sans Arabic` (`Copyright 2022 The Noto Project Authors`, [`src/Explore.API/Resources/Fonts/OFL.txt`](src/Explore.API/Resources/Fonts/OFL.txt)):

```text
-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.
```

---

### Appendix I: Non-OSS Microsoft Software License Terms & Creative Commons References

The following non-OSS or media-specific terms apply strictly to the specific scoped components identified in this document and are **not** replaced by `AGPL-3.0-or-later` or any ISLAMU license:

- **Microsoft Software License Terms — `Microsoft.Data.SqlClient.SNI.runtime` (`6.0.2`):** Embedded as `LICENSE.txt` inside the restored NuGet package. Governs optional Windows SQL Server native SNI binaries (requires distribution only as part of an application, prohibits standalone redistribution, prohibits Microsoft trademark endorsement, and prohibits subjecting the Distributable Code to an "Excluded License"). Excluded from Linux PostgreSQL/SQLite builds.
- **Microsoft Software License Terms — Microsoft .NET Library (`runtime.win-{arm64,x64,x86}.runtime.native.System.Data.SqlClient.sni` `4.4.0`; dev/test `Microsoft.Testing.Extensions.CodeCoverage` `18.9.0`):** Referenced via <http://go.microsoft.com/fwlink/?LinkId=329770> / embedded `License.txt`.
- **Microsoft Software License Terms — Visual Studio Container Tools Targets (`Microsoft.VisualStudio.Azure.Containers.Tools.Targets` `1.23.0`):** Embedded as `EULA.md` inside the restored NuGet package. Build/IDE tooling only; never shipped in runtime artifacts.
- **SONAR Source-Available License v1.0 (`SonarAnalyzer.CSharp` `10.31.0.145097`):** Embedded as `licenses/LICENSE.txt` inside the restored NuGet package. Development-only Roslyn analyzer in `Explore.AppHost` (`PrivateAssets="all"`); never shipped in runtime artifacts.
- **Creative Commons Attribution 4.0 International (`CC-BY-4.0`):** Full legal code at <https://creativecommons.org/licenses/by/4.0/legalcode>. Applies strictly to the draft ISLAMU logo files listed in [`assets/images/adopters/ISLAMU/LICENSE.md`](assets/images/adopters/ISLAMU/LICENSE.md).
- **Creative Commons Zero v1.0 Universal (`CC0-1.0`):** Full legal code at <https://creativecommons.org/publicdomain/zero/1.0/legalcode>. Applies to the Simple Icons `14.15.0` `gitbook.svg` icon artwork noted in [`assets/images/sponsors/README.md`](assets/images/sponsors/README.md); trademarks remain the property of their owners.
