# I-VSD Report: Repository Compliance, Attribution & Trust Hardening

Last Updated: 2026-12-16

## Review Metadata
- Mode: planning
- Subject: Repository-wide legal compliance, third-party dependency attribution, FSFE REUSE 3.3 / OpenChain / OpenSSF readiness, clean-room IP schemas, container/release notice delivery, and donor/contributor trust posture
- Workstream: repository-compliance-hardening
- Report kind: planning workstream report
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-16
- Reviewed input: canonical working-tree triad `dev/active/repository-compliance-hardening/` (`plan.md`, `tasks.md`, `context.md`, 2026-12-16 — two-PR Shape M programme: `PR-TRUST-DOCS` and `PR-SUPPLY-CHAIN-ENFORCEMENT`), plus dedicated deferred backlog spec `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` and repository working tree at `HEAD 9dbb268a6d` (`develop`)
- Supersedes: the 2026-12-15 first-draft revision of this report (same path)

## Executive Summary

ISLAMU is a nonprofit in formation whose central asset is institutional trust. A repository-wide compliance and dark-pattern audit found zero predatory or bait-and-switch practices—the platform is genuinely `AGPL-3.0-or-later`, free of open-core feature gates, and backed by unusually disciplined supply-chain and clean-room IP controls. However, the audit exposed concrete compliance defects and accidental trust frictions that must be closed before v1.0: factual license and schema errors in `ai-bom.v1.json`, over-claimed legal declarations in `EU_AI_ACT_CONFORMITY.md` (alongside an orphaned, broken-path `.ci/scripts/validate-ai-bom-conformity.cs`), upstream umbrella notice payloads (`SkiaSharp` 139 KB native notices, Microsoft runtime notices, `NotoSansArabic` `OFL.txt`) hashed rather than physically delivered in containers and releases, checked-in copyleft-derived OpenAPI schemas (`listmonk`, `formbricks`, `weblate`) conflicting with `INV-IP-001` and the non-AGPL Organizational-Use License path, Windows SQL Server native SNI (`Microsoft.Data.SqlClient.SNI.runtime`) AGPL boundaries, stale commercial Control Plane phrasing despite the shift to MIT-licensed **ISLAMU Control Plane** (`github.com/islamu-ngo/Control-Plane`), a covert AI prompt-injection honeypot in `.github/PULL_REQUEST_TEMPLATE.md`, contradictory `SECURITY.md` disclosure channels and undefined SLA, and Stripe donation links solicited without adjacent pre-incorporation custody and non-tax-deductibility disclosures.

Both scope-shifting Grill-Me decisions have now been resolved by the maintainer:
- **`DG-1` (Option A accepted, 2026-12-16):** Keep live Stripe donation links across `README.md`, `.github/FUNDING.yml`, and `sponsorship.md`, placing prominent, upfront plain-English Belgian *ASBL en formation* custody, non-tax-deductibility (*attestation fiscale*), and post-BCE invoicing disclosures directly beside every donation trigger (`PR-TRUST-DOCS` Phase 1).
- **`DG-2` (Option B for this plan + full Option A spec written to backlog, 2026-12-16):** Exclude runtime Blazor/API web-footer AGPLv3 §13 disclosure changes from this programme and record the complete Option A design, accessibility/RTL contract, and test strategy in `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` as an explicit pre-`v1.0.0` promotion gate.

This revalidated report maps all seven provider-responsibility findings (`IVSD-F001`–`IVSD-F007`) and mitigations (`IVSD-M001`–`IVSD-M007`) cleanly into the two-PR canonical implementation plan (`PR-TRUST-DOCS` and `PR-SUPPLY-CHAIN-ENFORCEMENT`), the deferred backlog item, and external legal/scholarly escalation gates (`EG-1`, `EG-2`, `EG-3`). `plan-aligned` confirms that the plan incorporates every mapped provider-controlled mitigation and explicit deferral boundary; it is **not** proof of implementation execution, Belgian legal sign-off, or external OpenChain/OpenSSF certification.

## Scope

In scope:
- Repository-level compliance artifacts (`ai-bom.v1.json`, `THIRD-PARTY-NOTICES.md`, `SECURITY.md`, `CONTRIBUTORS.md`, `README.md`, `docs/public/documentation/readme/contributing/sponsorship.md`, `docs/internal/PROJECT.md`, `docs/internal/ADMIN_GUIDE.md`, `docs/public/documentation/readme/administration-and-branding/admin-guide.md`, `docs/internal/SELF_HOSTING.md`, `docs/internal/SECURITY-MODEL.md`, `docs/internal/LOCALIZATION.md`, `docs/internal/legal/EU_AI_ACT_CONFORMITY.md`, `.github/FUNDING.yml`, `.github/PULL_REQUEST_TEMPLATE.md`).
- Governance and standard-alignment artifacts: **FSFE REUSE 3.3** (`LICENSES/`, `REUSE.toml`, CI enforcement), root `GOVERNANCE.md` and `TRADEMARKS.md`, OpenChain ISO/IEC 5230 readiness dossier, OpenSSF Best Practices readiness matrix, and Belgian counsel review brief for `legal/CLA.md` (with FSFE FLA 2.0 fiduciary safeguards + CLA bot migration plan) and `legal/ISLAMU-organizational-use-license.txt`.
- Packaging, release, and CI supply-chain compliance: container bundling of full upstream `THIRD-PARTY-NOTICES.TXT` files via `.ci/scripts/export-upstream-notices.cs`, `Explore.API.csproj` `OFL.txt` embedding, attaching sealed `LICENSE` + `THIRD-PARTY-NOTICES.md` to `ReleaseArtifactManifest` and `.github/workflows/release.yml`, enforcing zero Windows `SNI.dll` binaries in published Linux containers (`Microsoft.Data.SqlClient.SNI.runtime`), deleting/replacing checked-in copyleft OpenAPI schemas (`schemas/openapi-formbricks.yml`, `schemas/openapi-listmonk.yaml`, `schemas/openapi-weblate-provider.yaml`) with clean-room C# HTTP clients in `Explore.Infrastructure`, retiring orphaned `.ci/scripts/validate-ai-bom-conformity.cs`, and consolidating all compliance checks into `.ci/scripts/validate-dependency-license-policy.cs` with negative fixtures (`CompliancePolicyValidatorTests`).

Out of scope (explicitly deferred or external):
- Blazor web footer (`src/Explore.Blazor.Client/Layout/Footer.razor`) and API support for AGPLv3 §13 Corresponding Source & Third-Party Notices display — captured in full at `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` per `DG-2` for pre-`v1.0.0` execution.
- Removing deferred SQL Server, MariaDB, or MySQL adapters (retained by accepted `docs/internal/adr/ADR-database-provider-priorities.md`, 2026-12-15).
- External legal/administrative execution (Belgian ASBL notarial filing, Belgian IP counsel legal sign-off, external OpenSSF / OpenChain portal submission) — tracked explicitly as external escalation gates (`EG-1`, `EG-2`, `EG-3`).

## Claim Boundary

This report provides provider-responsibility design reasoning grounded in verified repository files and the canonical planning triad as of 2026-12-16. It is **not** formal legal advice under Belgian or EU law, **not** an EU AI Act conformity certificate, **not** an OpenChain or OpenSSF certification, and **not** a religious ruling (*fatwa*). Qualified Belgian/EU IP and nonprofit counsel own legal determination of `CLA.md`, the Organizational-Use License, `TRADEMARKS.md`, Belgian ASBL donation/tax rules, and Windows SNI licensing; qualified Sunni scholars own any religious-legal determination regarding charitable custody, donation categorization (*zakāh* / *waqf* / *ṣadaqah* vs. general nonprofit operational sponsorship), or commercial fee permissibility.

## Findings

### IVSD-F001 — Financial Solicitations During Pre-Incorporation Risk Ambiguity (*Gharar*) Over Custody And Tax Status
- **Lifecycle:** accepted (`DG-1` Option A) · **Severity:** high · **Claim type:** transparency & stewardship risk
- **Principle / domain / stakeholder:** trustworthy stewardship (*amānah*) and avoiding material ambiguity (*gharar*) / fundraising, governance, and public communications / individual donors, corporate sponsors, Amir Akrari (interim steward)
- **Provider-controlled decision:** keeping live Stripe donation links active before Belgian ASBL registration while displaying unmistakable upfront custody, non-tax-deductibility, and invoicing disclosures directly beside every donation trigger.
- **Explanation:** Live Stripe donation links appear prominently in `README.md` (header badge and `## 💖 Sponsors`), `.github/FUNDING.yml`, and `docs/public/documentation/readme/contributing/sponsorship.md` (which promises *"an official payment confirmation and receipt"* and invites *"corporate sponsorship, custom invoicing"*), while the disclosure that ISLAMU is still **ASBL en formation** (no separate Belgian legal personality yet) and funded personally by Amir Akrari sits 85 lines lower in `README.md`. Under Belgian law, an *ASBL en formation* cannot issue federal tax-deductible donation certificates (*attestations fiscales*, CIR 92 art. 145/33) without separate SPF Finances recognition, nor issue registered ASBL enterprise invoices prior to BCE/KBO registration. Placing plain-English disclosures directly beside every Stripe link removes ambiguity before a donor pays.
- **Evidence:** verified `README.md` L24, L285–293, L374–376; `.github/FUNDING.yml` L1–4; `docs/public/documentation/readme/contributing/sponsorship.md` L46–84, L103–108; user decision `DG-1` Option A (2026-12-16).
- **Mitigation:** `IVSD-M001` → mapped to Plan `R2` (`S2.1`), `PR-TRUST-DOCS` Phase 1 Tasks `1.3`–`1.4`.
- **Owner / next validation:** documentation/governance maintainer; Tier 4 diff/link check in `PR-TRUST-DOCS` Phase 1 + Belgian nonprofit counsel review (`EG-2`).
- **Escalation boundary:** `EG-2` (Belgian ASBL incorporation & tax counsel confirmation) and `EG-3` (Sunni scholarly review if charitable/waqf wording is ever introduced).

### IVSD-F002 — Inaccurate Compliance Claims And Factual SBOM Errors Undermine Truthfulness (*Ṣidq*)
- **Lifecycle:** accepted · **Severity:** high · **Claim type:** factual compliance defect
- **Principle / domain / stakeholder:** truthfulness (*ṣidq*) and avoiding misrepresentation / legal compliance, AI governance, and operator guidance / self-hosters, enterprise evaluators, regulators, upstream authors
- **Provider-controlled decision:** how `ai-bom.v1.json`, `EU_AI_ACT_CONFORMITY.md`, `README.md`, `docs/internal/PROJECT.md`, and CI validation represent legal licenses, compliance posture, and ecosystem licensing.
- **Explanation:** Committed compliance documents contain demonstrable factual errors or over-absolute guarantees on pre-release software: (1) `ai-bom.v1.json` declares `AGPL-3.0-only` (instead of `AGPL-3.0-or-later`), mislabels `ModelContextProtocol.AspNetCore` `2.0.0` as `MIT` (actual license `Apache-2.0`), uses a schema-invalid CycloneDX UUID, claims `"version": "1.0.0"`, and uses retired commercial dual-licensing copy—all missed because `.ci/scripts/validate-ai-bom-conformity.cs` was orphaned, pointed to the wrong path, and asserted `AGPL-3.0-only`; (2) `docs/internal/legal/EU_AI_ACT_CONFORMITY.md` claims present-tense conformity and untrue model checksums in `ai-bom.v1.json`; (3) `README.md` claims `"zero PCI liability"` (ignoring PCI-DSS SAQ A), `"GDPR-compliant"`, and `"~15 minutes with zero data loss"`; and (4) `docs/internal/PROJECT.md` L37 still claims an *"optional commercial fleet-management Control Plane"* despite the shift to open-source `MIT` **ISLAMU Control Plane** (`github.com/islamu-ngo/Control-Plane`).
- **Evidence:** verified `ai-bom.v1.json` L5, L12, L21–34, L190–200; `.ci/scripts/validate-ai-bom-conformity.cs` L8, L37; `docs/internal/legal/EU_AI_ACT_CONFORMITY.md` L4, L31, L45, L60; `README.md` L69, L72, L78; `docs/internal/PROJECT.md` L37; `docs/public/documentation/readme/contributing/sponsorship.md` L29.
- **Mitigation:** `IVSD-M002` → mapped to Plan `R1` (`S1.1`, `S1.2`, `S1.3`), `PR-TRUST-DOCS` Phase 1 Tasks `1.1`–`1.2`, `1.4`–`1.5`, and `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 7 Tasks `7.1`–`7.2`.
- **Owner / next validation:** repository & CI maintainers; `jq` / `docs-lint.yml` in `PR-TRUST-DOCS` + automated AI-BOM negative fixtures in `CompliancePolicyValidatorTests` (`PR-SUPPLY-CHAIN-ENFORCEMENT`).
- **Escalation boundary:** none for factual corrections; formal EU AI Act legal counsel review before claiming regulated conformity post-v1.0.

### IVSD-F003 — Partial Third-Party Notice Delivery And Unharvested Upstream Notices Fall Short Of Justice In Credit (*ʿAdl*)
- **Lifecycle:** accepted · **Severity:** high · **Claim type:** license-obligation & attribution gap
- **Principle / domain / stakeholder:** justice (*ʿadl*) and honoring covenants (*wafāʾ bi-l-ʿahd*) / dependency licensing, container packaging, release engineering / upstream open-source maintainers (SkiaSharp, FreeType, HarfBuzz, SQLite, Apache-2.0 & OFL authors), downstream redistributors
- **Provider-controlled decision:** whether shipped containers, assemblies, and sealed GitHub Releases physically include verbatim upstream notice payloads and whether upstream Apache-2.0 `NOTICE` files and native C/C++ foundations receive explicit attribution.
- **Explanation:** While `THIRD-PARTY-NOTICES.md` inventories all 447 resolved NuGet pairs and is CI-guarded, 21 upstream umbrella `THIRD-PARTY-NOTICES.TXT` files (including SkiaSharp's 139 KB native notice payload covering FreeType FTL's explicit documentation credit requirement, HarfBuzz, Skia, libpng, libjpeg-turbo, libwebp, zlib, Expat, and ICU, plus Microsoft runtime notices) are only hashed rather than bundled into `/app/third-party-notices/` in container images. `Explore.API.csproj` embeds `NotoSansArabic[wdth,wght].ttf` without `OFL.txt`; `ReleaseArtifactManifest` and `release.yml` seal 8 release artifacts without attaching `LICENSE` or `THIRD-PARTY-NOTICES.md`; blank-copyright Apache-2.0/MIT upstreams have not been audited for `NOTICE` files; `README.md` §Open-Source Libraries omits key direct foundations and a direct link to `THIRD-PARTY-NOTICES.md`; and `CONTRIBUTORS.md` L6 breaks the founder profile URL (`amir-akrari` vs `amirakrari`).
- **Evidence:** verified `THIRD-PARTY-NOTICES.md` §4.2; `src/Explore.API/Explore.API.csproj` L88–91; `src/*/Dockerfile`; `ReleaseArtifactManifest.cs` L53–105; `.github/workflows/release.yml` L166–175; `README.md` L345–363; `CONTRIBUTORS.md` L6.
- **Mitigation:** `IVSD-M003` → mapped to Plan `R3` (`S3.1`, `S3.2`, `S3.3`), `PR-TRUST-DOCS` Phase 3 Tasks `3.1`–`3.3`, and `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 6 Tasks `6.1`–`6.2`, `6.4` + Phase 7 Tasks `7.1`–`7.2`.
- **Owner / next validation:** build/release engineering; `validate-dependency-license-policy.cs`, `Explore.API` Release build, `ISLAMU.ReleaseEngineering.Tests`, and `CompliancePolicyValidatorTests`.
- **Escalation boundary:** none.

### IVSD-F004 — Checked-In Copyleft OpenAPI Schemas And Windows SQL Server SNI Create Outbound Licensing Conflicts
- **Lifecycle:** accepted · **Severity:** high · **Claim type:** IP & outbound-license compliance defect
- **Principle / domain / stakeholder:** honoring licensing covenants (*wafāʾ bi-l-ʿahd*) and clean-room IP stewardship (`INV-IP-001`, `INV-IP-002`) / integration contracts, build packaging, legal governance / upstream authors (`knadh/listmonk`, `Formbricks`, `Weblate`), Organizational-Use License adopters, self-hosters
- **Provider-controlled decision:** removing checked-in third-party copyleft OpenAPI specs in favor of clean-room C# HTTP clients and automating zero Windows native `SNI.dll` verification in official Linux container distributions.
- **Explanation:** Three checked-in YAML files conflict with `INV-IP-001` and taint the bilateral non-AGPL Organizational-Use License path: `schemas/openapi-formbricks.yml` (469 lines, unused upstream `AGPL-3.0`), `schemas/openapi-listmonk.yaml` (4,209 lines, raw upstream `AGPL-3.0` used for only 2 HTTP calls), and `schemas/openapi-weblate-provider.yaml` (125 lines, `GPL-3.0-or-later`-derived used for only 4 HTTP calls). Separately, `Microsoft.Data.SqlClient.SNI.runtime` `6.0.2` carries Microsoft's "Excluded License" AGPL prohibition; honoring accepted `docs/internal/adr/ADR-database-provider-priorities.md` (2026-12-15), SQL Server projects stay deferred rather than deleted, while official Linux container publish outputs must prove zero Windows `SNI.dll` binaries leak and document `Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows` for Windows self-builders.
- **Evidence:** verified `schemas/openapi-{listmonk.yaml,formbricks.yml,weblate-provider.yaml}`; `ListmonkSyncService.cs`, `ListmonkConnectionTester.cs`, `ListmonkIntegrationHealthCheck.cs`, `WeblateTranslationProvider.cs`; `.ci/scripts/validate-dependency-license-policy.cs` L684–691; `docs/internal/adr/ADR-database-provider-priorities.md`.
- **Mitigation:** `IVSD-M004` → mapped to Plan `R5` (`S5.1`, `S5.2`), `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 5 Tasks `5.1`–`5.4`, Phase 6 Tasks `6.1`–`6.3`, and Phase 7 Tasks `7.1`–`7.2`.
- **Owner / next validation:** infrastructure & IP steward; `Explore.Infrastructure.Tests` transport contract tests, `export-upstream-notices.cs` zero-`SNI.dll` negative check, and `CompliancePolicyValidatorTests`.
- **Escalation boundary:** `EG-1` (Belgian/EU IP counsel confirmation before any official Windows SQL Server binary distribution or non-AGPL Organizational-Use License execution).

### IVSD-F005 — Covert PR Honeypot, Contradictory Security Policy, And Pre-Incorporation CLA Asymmetry Erode Contributor Trust
- **Lifecycle:** accepted · **Severity:** medium · **Claim type:** contributor-experience & trust risk
- **Principle / domain / stakeholder:** honesty (*ṣidq*), fairness (*ʿadl*), and non-harm (*lā ḍarar*) / contributor governance and security disclosure / external contributors, security researchers, self-hosters
- **Provider-controlled decision:** replacing covert PR screening with transparent AI disclosure, unifying `SECURITY.md` with a real SLA, publishing `GOVERNANCE.md` and `TRADEMARKS.md`, and preparing Belgian counsel review briefs with FSFE FLA 2.0 fiduciary safeguards and a CLA bot migration plan.
- **Explanation:** `.github/PULL_REQUEST_TEMPLATE.md` L1 hides a `STRAWBERRY` AI prompt-injection trap contradicting line 36 welcoming human-reviewed AI-assisted PRs; `SECURITY.md` gives `contact@openislamu.org` while `README.md` gives `security@openislamu.org`, declares an *"undefined amount of business days as we are Still Students!"*, and mixes 45 lines of internal ticketing invariants into disclosure instructions; and `legal/CLA.md` remains an unreviewed draft backed by the archived `contributor-assistant/github-action` with no public `GOVERNANCE.md` or `TRADEMARKS.md`.
- **Evidence:** verified `.github/PULL_REQUEST_TEMPLATE.md` L1, L36, L65; `SECURITY.md` L7, L27–71, L77; `README.md` L262; `.github/workflows/cla.yml` L142; missing `GOVERNANCE.md` and `TRADEMARKS.md`.
- **Mitigation:** `IVSD-M005` → mapped to Plan `R2` (`S2.2`, `S2.3`), `PR-TRUST-DOCS` Phase 2 Tasks `2.1`–`2.4`.
- **Owner / next validation:** maintainers & security steward; `PR-TRUST-DOCS` Phase 2 link/diff verification + `EG-1` counsel review.
- **Escalation boundary:** `EG-1` (Belgian IP counsel sign-off on `legal/CLA.md`, FSFE FLA 2.0 fiduciary clauses, `TRADEMARKS.md`, and post-counsel CLA bot migration).

### IVSD-F006 — Lack Of Machine-Readable File-Level Licensing (FSFE REUSE 3.3) Leaves Multi-License Repository Files Ambiguous
- **Lifecycle:** accepted · **Severity:** medium · **Claim type:** licensing-clarity gap
- **Principle / domain / stakeholder:** clarity (*bayān*) and covenant fidelity (*wafāʾ bi-l-ʿahd*) / repository licensing governance / downstream adopters, legal auditors, contributors
- **Provider-controlled decision:** adopting FSFE REUSE 3.3 (`LICENSES/` + `REUSE.toml`) enforced unconditionally in `_build-test.yml` `dependency-license-policy` plus official SHA-pinned `fsfe/reuse-action` confirmation.
- **Explanation:** The repository legitimately combines `AGPL-3.0-or-later`, `MIT`, `OFL-1.1`, `Apache-2.0`, `CC-BY-SA-4.0`, `CC0-1.0`, and permission-only brand assets. Without `LICENSES/` + `REUSE.toml` + fail-closed CI enforcement, automated scanners and legal reviewers cannot deterministically establish file-level licensing.
- **Evidence:** verified absence of `LICENSES/` and `REUSE.toml`; verified no REUSE gate in `eng/enforcement/ci-gates.json` or `.github/workflows/`.
- **Mitigation:** `IVSD-M006` → mapped to Plan `R4` (`S4.1`, `S4.2`), `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 4 Tasks `4.1`–`4.3` and Phase 7 Tasks `7.1`–`7.2`.
- **Owner / next validation:** build/governance maintainers; `CompliancePolicyValidatorTests` negative fixtures + `EnforcementParityTests` + `fsfe/reuse-action`.
- **Escalation boundary:** none.

### IVSD-F007 — Runtime Network Users Lack Explicit AGPLv3 §13 Corresponding Source & Third-Party Notices Visibility
- **Lifecycle:** accepted (deferred to pre-`v1.0.0` backlog per `DG-2`) · **Severity:** high (before v1.0 release) · **Claim type:** copyleft & end-user transparency gap
- **Principle / domain / stakeholder:** covenant fidelity (*wafāʾ bi-l-ʿahd*) and transparency / Blazor web UI, footer governance, self-hosting / end users interacting over a network, forks, self-hosters, Organizational-Use License operators
- **Provider-controlled decision:** deferring runtime Blazor/API footer changes out of `repository-compliance-hardening` into a dedicated, complete pre-v1.0 backlog specification (`DG-2`).
- **Explanation:** `src/Explore.Blazor.Client/Layout/Footer.razor` displays operator accountability cards but no AGPLv3 §13 Corresponding Source or Third-Party Notices link. By maintainer direction (`DG-2`, 2026-12-16), this programme remains tightly scoped to repository/CI/packaging/schemas/governance while Option A's complete behavioral, architectural, accessibility, RTL, and testing specification is preserved in `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` with an explicit promotion trigger prior to tagging `v1.0.0`.
- **Evidence:** verified `src/Explore.Blazor.Client/Layout/Footer.razor` L1–239 and `FooterTemplates/*.razor`; user decision `DG-2` (2026-12-16); authored backlog file `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md`.
- **Mitigation:** `IVSD-M007` → explicitly mapped to deferred pre-v1.0 backlog item `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` (recorded in Plan §5.G6, §9, and `tasks.md` Deferred Work).
- **Owner / next validation:** Platform Web & Legal Compliance; must be promoted to active `dev/active/` plan and delivered before tagging `v1.0.0`.
- **Escalation boundary:** `EG-1` (counsel confirmation of Organizational-Use License white-label opt-out when promoted to active implementation).

## Recommendations

- Execute **`PR-TRUST-DOCS`** first (Phases 1–3) to immediately eliminate live truthfulness defects (`IVSD-F002`), pre-incorporation donor ambiguity (`IVSD-F001` via `DG-1` Option A), security/PR-template trust frictions (`IVSD-F005`), and upstream attribution gaps (`IVSD-F003`).
- Execute **`PR-SUPPLY-CHAIN-ENFORCEMENT`** second (Phases 4–7) to lock in FSFE REUSE 3.3 (`IVSD-F006`), eliminate 4,803 lines of checked-in copyleft OpenAPI schemas (`IVSD-F004`), physically bundle full upstream notices in containers and sealed releases (`IVSD-F003`), enforce the Linux zero-`SNI.dll` boundary (`IVSD-F004`), and consolidate all compliance checks inside the unconditional `_build-test.yml` `dependency-license-policy` gate with negative fixtures (`INV-SEAM-003`, `INV-GOV-003`).
- Promote `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` (`IVSD-F007`) before tagging `v1.0.0`, and resolve external escalations `EG-1` (Belgian IP counsel) and `EG-2` (Belgian ASBL incorporation) before external CLA enforcement, ASBL invoicing, or formal compliance certification claims.
- **Rejected Alternatives:**
  - *Pausing Stripe links completely (`DG-1` Option B):* Rejected by maintainer in favor of upfront custody & non-tax-deductibility disclosures directly beside every link (`DG-1` Option A).
  - *Bundling Blazor web-footer AGPLv3 §13 UI into this programme (`DG-2` Option A):* Deferred by maintainer to `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` to preserve clean separation between repository/CI compliance and UI/OpenAPI work.
  - *Deleting SQL Server EF Core migrations now:* Rejected because it contradicts accepted `docs/internal/adr/ADR-database-provider-priorities.md` (2026-12-15).
  - *Keeping `.ci/scripts/validate-ai-bom-conformity.cs` as a parallel workflow script or adding Python scripts:* Rejected under `INV-SEAM-003`, `INV-GOV-003`, and `INV-TOOL-001`.
  - *Replacing the CLA with pure DCO:* Rejected because ISLAMU's Anti-SaaS Organizational-Use License and cross-project MIT reuse rely on inbound licensing terms; contributor trust is strengthened instead via counsel review, FSFE FLA 2.0 fiduciary clauses, `GOVERNANCE.md`, and `TRADEMARKS.md`.

## Stakeholders
- **Donors & Corporate Sponsors:** Protected from pre-incorporation custody/tax ambiguity by `IVSD-M001` (`DG-1` Option A) and `EG-2`.
- **Self-Hosters & Community Operators:** Receive accurate PCI/GDPR/topology statements, unified security disclosure, complete container/release notices, and clear MIT Control Plane documentation.
- **External Contributors & Security Researchers:** Receive honest PR templates, clear 5-day best-effort security SLA + GitHub PVR, transparent governance/trademark rules, and counsel-reviewed CLA safeguards.
- **Upstream Open-Source Authors & Maintainers:** Receive harvested Apache-2.0 `NOTICE` attributions, explicit native C/C++ credits, physically bundled container/release notice files, and clean-room IP boundaries.
- **ISLAMU Maintainers & Future ASBL Board:** Protected against compliance drift by unconditional fail-closed CI gates and explicit external escalation boundaries (`EG-1`, `EG-2`, `EG-3`).

## I-VSD Principles And Domains
- **Trustworthy stewardship (*amānah*):** Financial custody clarity (`IVSD-F001`), security disclosure stewardship (`IVSD-F005`), long-term nonprofit governance (`GOVERNANCE.md`).
- **Truthfulness (*ṣidq*) & clarity (*bayān*):** Accurate `ai-bom.v1.json` and `EU_AI_ACT_CONFORMITY.md` (`IVSD-F002`), honest PCI/GDPR/pre-release claims, FSFE REUSE 3.3 file-level licensing (`IVSD-F006`).
- **Justice (*ʿadl*) & honoring covenants (*wafāʾ bi-l-ʿahd*):** Full upstream notice bundling and Apache `NOTICE` harvesting (`IVSD-F003`), clean-room OpenAPI contracts and Windows SNI boundary (`IVSD-F004`), AGPLv3 §13 Corresponding Source backlog gate (`IVSD-F007`).
- **Avoiding ambiguity (*gharar*) & non-harm (*lā ḍarar*):** Upfront donation legal/tax status (`IVSD-F001`), removing covert PR template honeypot (`IVSD-F005`).

## Validation Gaps
- Plan alignment is static design review only; runtime/CI validation of `validate-dependency-license-policy.cs` negative fixtures, `export-upstream-notices.cs` across all 4 Dockerfiles, clean-room `ListmonkHttpClient` / `WeblateHttpClient` transport tests, `ReleaseArtifactManifestTests`, and official `fsfe/reuse-action` executes during implementation.
- Upstream Apache-2.0 `NOTICE` audit for blank-copyright NuGet repos executes in `PR-TRUST-DOCS` Phase 3 Task `3.1`.
- External forge toggles (GitHub Private Vulnerability Reporting, branch protection for `Build & Test`, OpenSSF badge registration) remain maintainer operational checks.

## Escalation Needed
- **`EG-1` (Belgian / EU IP Legal Counsel — Required before v1.0 & external CLA / Organizational-Use enforcement):** Finalize `legal/CLA.md` (with FSFE FLA 2.0 fiduciary clauses), `legal/ISLAMU-organizational-use-license.txt`, `TRADEMARKS.md`, Windows SNI boundary if Windows binaries are ever distributed, and Organizational-Use License white-label opt-out when `IVSD-F007` is promoted.
- **`EG-2` (Belgian Nonprofit / Tax Counsel & ASBL Registration — Required before ASBL invoicing or tax-deductibility claims):** Complete Belgian ASBL incorporation, publish BCE/KBO enterprise number & statutes, transfer interim Stripe custody to ASBL bank account (or fiscal host), and publish financial transparency reports.
- **`EG-3` (Qualified Sunni Scholarly Authority — Conditional):** Escalate if ISLAMU ever classifies donations as *zakāh* / *waqf* / restricted charitable trusts or alters fee models raising *fiqh* questions.

## Evidence Reviewed
- Canonical planning triad `dev/active/repository-compliance-hardening/repository-compliance-hardening-{plan,tasks,context}.md` (2026-12-16)
- Backlog specification `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` (2026-12-16)
- Plane tracking file `event/work/active-repository-compliance-hardening.yaml` (2026-12-16)
- Repository files inspected at `HEAD 9dbb268a6d`: `README.md` (plus local diff), `THIRD-PARTY-NOTICES.md`, `LICENSE`, `CLA.md`, `legal/{CLA.md,ISLAMU-organizational-use-license.txt}`, `ai-bom.v1.json`, `docs/internal/legal/{EU_AI_ACT_CONFORMITY,IP_GOVERNANCE,CONTRIBUTION_GOVERNANCE}.md`, `SECURITY.md`, `CONTRIBUTORS.md`, `CODE_OF_CONDUCT.md`, `.github/{FUNDING.yml,PULL_REQUEST_TEMPLATE.md}`, `docs/public/documentation/readme/contributing/sponsorship.md`, `docs/internal/{PROJECT,SELF_HOSTING,LOCALIZATION,SECURITY-MODEL,ADMIN_GUIDE}.md`, `docs/internal/adr/ADR-database-provider-priorities.md`, `schemas/openapi-*.{yaml,yml}`, `src/Explore.Infrastructure/{nswag.*.json,Integrations/Listmonk/*,HealthChecks/ListmonkIntegrationHealthCheck.cs,Localization/WeblateTranslationProvider.cs}`, `src/Explore.API/Explore.API.csproj`, `src/*/Dockerfile`, `src/Explore.Blazor.Client/Layout/Footer.razor`, `.ci/scripts/{validate-dependency-license-policy,validate-ai-bom-conformity,validate-repository-settings}.cs`, `eng/release/src/ISLAMU.ReleaseEngineering/ReleaseArtifactManifest.cs`, `eng/enforcement/{ci-gates,policy,temporaries,census-baseline}.json`, `.github/workflows/{_build-test,docs-lint,release,scorecard,dependency-review,dependency-submission,cla}.yml`, `tests/Event.Architecture.Tests/EnforcementParityTests.cs`

## Missing Evidence
- Execution-time test and CI outcomes (produced during `PR-TRUST-DOCS` and `PR-SUPPLY-CHAIN-ENFORCEMENT`).
- Upstream repository `NOTICE` files for blank-copyright NuGet packages (harvested in `PR-TRUST-DOCS` Phase 3 Task `3.1`).
- Belgian legal counsel determinations (`EG-1`, `EG-2`) and live GitHub repository settings check.

## Context Inventory
- Workstream: `repository-compliance-hardening`
- Matched intents: `ip-clean-room-governance`, `ci-cd-change`, `change-build-or-ci-enforcement`, `add-analyzer-or-architecture-gate`, `change-external-integration-contract`
- Related Plane item: `EVENT-6883` (*Publish SECURITY.md and vulnerability disclosure policy*)
- Deferred backlog anchor: `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md`

## Planning Handoff
- Workstream: `repository-compliance-hardening`
- Status: `current` (`plan-aligned`)
- Reviewed input: `dev/active/repository-compliance-hardening/repository-compliance-hardening-{plan,tasks,context}.md` (2026-12-16) + `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md`
- Findings and mitigations: `IVSD-F001`→`IVSD-M001`, `IVSD-F002`→`IVSD-M002`, `IVSD-F003`→`IVSD-M003`, `IVSD-F004`→`IVSD-M004`, `IVSD-F005`→`IVSD-M005`, `IVSD-F006`→`IVSD-M006`, `IVSD-F007`→`IVSD-M007`
- Required plan mappings:
  - `IVSD-F001`/`IVSD-M001` → `R2` (`S2.1`), `PR-TRUST-DOCS` Phase 1 Tasks `1.3`–`1.4`, `EG-2`/`EG-3`
  - `IVSD-F002`/`IVSD-M002` → `R1` (`S1.1`–`S1.3`), `PR-TRUST-DOCS` Phase 1 Tasks `1.1`–`1.2`, `1.4`–`1.5` + `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 7 Tasks `7.1`–`7.2`
  - `IVSD-F003`/`IVSD-M003` → `R3` (`S3.1`–`S3.3`), `PR-TRUST-DOCS` Phase 3 Tasks `3.1`–`3.3` + `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 6 Tasks `6.1`–`6.2`, `6.4` + Phase 7 Tasks `7.1`–`7.2`
  - `IVSD-F004`/`IVSD-M004` → `R5` (`S5.1`–`S5.2`), `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 5 Tasks `5.1`–`5.4` + Phase 6 Tasks `6.1`–`6.3` + Phase 7 Tasks `7.1`–`7.2` + `EG-1`
  - `IVSD-F005`/`IVSD-M005` → `R2` (`S2.2`–`S2.3`), `PR-TRUST-DOCS` Phase 2 Tasks `2.1`–`2.4` + `EG-1`
  - `IVSD-F006`/`IVSD-M006` → `R4` (`S4.1`–`S4.2`), `PR-SUPPLY-CHAIN-ENFORCEMENT` Phase 4 Tasks `4.1`–`4.3` + Phase 7 Tasks `7.1`–`7.2`
  - `IVSD-F007`/`IVSD-M007` → Deferred per `DG-2` to `dev/backlog/agpl-section-13-web-footer-corresponding-source-and-notices.md` (must promote before `v1.0.0`)
- Escalations required before: release / external CLA or ASBL invoicing (`EG-1`, `EG-2`); conditional religious-fund categorization (`EG-3`)
- Refresh triggers: any change to donation/custody mechanics, AGPLv3 §13 UI deferral boundary, SQL Server provider status, Control Plane licensing, CLA/Organizational-Use terms, or CI compliance gate enforcement parity

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-15 | none | `draft` | Integrated `implementation-plan` intake started | Repository evidence packet at `9dbb268a6d`; awaiting Grill-Me `DG-1` and `DG-2` |
| 2026-12-16 | `draft` | `current` (`plan-aligned`) | Resolved `DG-1` (Option A) and `DG-2` (Option B + backlog doc); revalidated completed canonical triad `dev/active/repository-compliance-hardening/` | All 7 `IVSD-*` IDs mapped to Plan §3 scenarios, PR scopes/tasks, deferred backlog item, or `EG-1`/`EG-2`/`EG-3` |
