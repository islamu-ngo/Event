# I-VSD — Agentic Context Hardening

**Workstream:** `dev/active/agentic-context-hardening/`
**Mode:** Planning
**Status:** `current`
**Disposition:** `plan-aligned`
**Reviewed revision:** `abd8bbef4f` (`develop`, 2026-12-04)
**Last Updated:** 2026-12-04 Europe/Brussels

---

## 1. Scope And Boundary

This workstream governs how automated and human contributors are constrained when changing the repository. It adds enforcement, stable invariant identities, debt ratchets, documentation types, path rules, intents, and review procedures. It does **not** implement either active refactor programme and changes no product runtime behavior.

I-VSD applies here because contribution governance is a provider-controlled decision with moral weight: it determines what work is accepted, what is invisible, who bears the cost of compliance, and whether published claims about the system are true. It does not concern worship content, halal/haram rulings, financial transactions, user data, moderation, ranking, or deployment topology. No scholarly escalation is required.

## 2. Principles Applied

- **Amānah (trustworthy stewardship):** a shared codebase is held in trust; governance must preserve its value rather than consume it through avoidable rework.
- **ʿAdl (consistency/fairness):** the same rules and the same gates apply to humans and agents; no hidden bypass and no local-only requirement.
- **Bayān (truthful clarification):** documentation must state what is required, not describe a defect as if it were intended.
- **Avoiding covert authority:** no rule should bind contributors unless a human owner has reviewed it and a visible mechanism enforces it.
- **Iḥsān (excellence with restraint):** prefer the smallest mechanism that changes behavior; do not add rules that cannot be verified.

## 3. Findings And Mitigations

### IVSD-F001 — Opaque automated authority

**Finding:** A rule that exists only as prose, with no owner and no gate, can bind contributors without any human having reviewed its enforcement. The two refactor programmes show the extreme case: three known defects were documented in the highest-authority rule file and therefore acquired the status of intended behavior. Contributors and agents could not distinguish "this is required" from "this is what the code currently does".

**Affected stakeholders:** maintainers, human contributors, AI agents, downstream adopters who rely on published behavior.

**Mitigation `IVSD-M001`:** every invariant has a stable `INV-*` id, an owner, a status, and a resolvable gate; a generated public view is the human-readable authority; a meta-test fails on prose-only rules and unresolvable gates.

**Traceability:** Requirement R4; Scenarios R4.A/R4.B; Phase 4 (registry, validation, generated view), Phase 6 (short constitution + coverage), Phase 7 (document types), Phase 11 (architecture narrative).

**Uncertainty:** ownership labels are organizational, not enforced by identity; a mis-assigned owner is possible. The registry makes it visible and reviewable, which is the achievable mitigation.

### IVSD-F002 — Enforcement asymmetry

**Finding:** When CI disables analyzers, the effective rule set differs from the documented rule set. Contributors who trust the documentation are held to rules that never run, while a contributor who ignores it is not penalized. This is both a fairness problem and a trust problem: the system advertises constraints it does not apply.

**Affected stakeholders:** contributors, reviewers, maintainers, agents.

**Mitigation `IVSD-M002`:** CI executes analyzers; an enforcement-parity test fails when a build step disables them without an owned, expiring exemption; `.editorconfig` error rules must be reachable; the same gate runs for every contributor and every agent.

**Traceability:** Requirements R1, R2, R3; Scenarios R1.A/R1.B, R2.A, R3.A; Phases 1–3.

**Uncertainty:** the standard-analyzer gate may need a changed-project fallback for cost; the plan requires the fallback to be declared in `policy.json` and covered by a nightly full run, so the asymmetry is visible rather than silent.

### IVSD-F003 — Untruthful governance documentation

**Finding:** Describing current behavior as required behavior misleads future maintainers and adopters. The concrete instance is severe: weak ETags, silently ignored restrictive filters, and `bool` delete responses were stated as rules. An agent complying with the document reproduced the defect.

**Affected stakeholders:** future maintainers, agents, adopters relying on API semantics, reviewers.

**Mitigation `IVSD-M003`:** `doc_type` distinguishes invariant, procedure, reference, debt, and decision; generated views are the only source for invariants and debt; banned debt phrases fail validation; tombstones state that a former rule was a defect and name its replacement; `DEBT_REGISTER.md` is the only home for known deviations.

**Traceability:** Requirements R7, R8; Scenarios R7.A/R7.B, R8.A; Phases 7–8.

**Uncertainty:** a banned-phrase list can be gamed by paraphrase. The stronger controls are the registry (no unregistered norm) and review; the phrase list is a cheap first line, not the guarantee.

### IVSD-F004 — Contributor exclusion and hidden cost

**Finding:** A governance system that depends on an IDE, a proprietary tool, or undocumented local setup disadvantages contributors who work in a terminal, on constrained hardware, or through an agent. Conversely, a gate that is too expensive pushes contributors to disable it, which recreates the original problem.

**Affected stakeholders:** contributors on constrained machines, terminal-first contributors, agents, maintainers paying CI cost.

**Mitigation `IVSD-M004`:** CI is authoritative; local tools are optional; failure messages name the invariant, file/step, and corrective action; gates are measured and tiered; the fast analyzer gate is cheap and the standard gate has a declared fallback; no gate requires a GUI.

**Traceability:** Requirements R1, R10, R13; Phases 2, 8, 10.

**Uncertainty:** no contributor interviews or timing study were conducted in planning; the cost claim is a design constraint, not a measurement. Phase 2 records actual wall-time and adjusts the fallback.

## 4. Explicit Non-Applicability

| Domain | Classification | Rationale |
|---|---|---|
| Religious content / rulings | Not Applicable | No content, fatwa, or religious guidance is produced or ranked. |
| Halal/haram, riba, worship validity | Not Applicable | No financial or worship-related product decision. |
| User data / PII / erasure | Not Applicable | Governance manifests contain file paths, rule ids, counts, and owner labels; no personal data. |
| Moderation / ranking / recommendation | Not Applicable | No user-facing ranking or moderation behavior. |
| Monetization / payments | Not Applicable | No pricing, fee, or transaction change. |
| Deployment / self-hosting topology | Not Applicable | No runtime, image, compose, or configuration change. |
| AI-generated religious guidance | Not Applicable | No model prompt, tool, or content change. |
| Community governance / membership | Not Applicable | This is repository contribution governance, not organizational membership policy. |

## 5. Evidence And Limits

**Evidence reviewed:** `AGENTS.md`; `docs/internal/QUICK_REFERENCE.md` (rules #11, #18, #19); `docs/internal/GOVERNANCE.md`; `.agents/CONTEXT_ENGINEERING.md`; `.agents/contract/intents.yaml`; `.agents/rules/*`; the four governing skills; `Directory.Build.props`; `.editorconfig`; `.github/workflows/_build-test.yml`; `tests/Event.Architecture.Tests/SetupAssistantArchitectureTests.cs` and `TestExecutionGovernanceArchitectureTests.cs`; `eng/agent-workflow/**`; both active plan triads; the persisted hardening report.

**Measured facts:** 61/253 controllers on `api/[controller]`; 116 controllers with `ActionResult<BaseCommandResponse…>`; 109 referencing `FailureCode`; 39 literal rate-limit policies; 43 seam files with `/api/...`; 17 `.editorconfig` diagnostics, 5 at `error`; 4 analyzer-disabling CI build steps; `ISLAMU.AgentWorkflow` absent from every workflow; 342-line `AGENTS.md`; 213-line Quick Reference; 27 intents; 43 skills; 16 rules.

**Limits:** no contributor interviews; no measurement of agent adherence before/after; no git-archaeology attribution of individual defects to agents versus humans. The causal claims are mechanism-based (precedent, missing gate, path coverage) and are stated as such. No fiqh or scholarly question arises.

## 6. Planning Handoff

| Requirement | Scenario | Phase / task | Mitigation |
|---|---|---|---|
| R1 executed enforcement | R1.A, R1.B | Phases 1–2 | `IVSD-M002` |
| R2 reachable error rules | R2.A | Phase 2 | `IVSD-M002` |
| R3 temporary expiry | R3.A, R3.B | Phase 3 | `IVSD-M002` |
| R4 stable identity + gate | R4.A, R4.B | Phase 4, 6 | `IVSD-M001` |
| R5 monotone debt | R5.A–C | Phase 5 | `IVSD-M001`, `IVSD-M003` |
| R6 measured drift | R6.A | Phase 5 | `IVSD-M001` |
| R7 typed/truthful docs | R7.A, R7.B | Phase 7 | `IVSD-M003` |
| R8 deterministic views | R8.A | Phases 4, 5, 7 | `IVSD-M003` |
| R9 zero product change | R9.A | All PR gates | `IVSD-M004` |
| R10 seam coverage | R10.A | Phase 8 | `IVSD-M002`, `IVSD-M004` |
| R11 surface-class routing | R11.A | Phase 9 | `IVSD-M001` |
| R12 duplicate preflight | R12.A | Phase 9 | `IVSD-M001` |
| R13 restated invariants | R13.A | Phase 10 | `IVSD-M004` |
| R14 generated twins | R14.A | Phase 8 | `IVSD-M001` |

## 7. Refresh Triggers

Revalidate this report when any of the following changes: the registry schema or authority order; the enforcement policy or CI gate set; the documentation type system; the criticality matrix; a new public documentation surface; a material change to either refactor programme's scope; or a user decision that changes what counts as an acceptable enforcement cost.

## 8. Conclusion

The programme is morally narrow but structurally important: it converts implied rules into visible, owned, executable commitments, and it removes documentation that taught defects as norms. Its main ethical risk is not content but **false assurance** — a gate that exists and does not run, or a rule that exists and is not owned. The design addresses that risk directly through parity tests, orphan-gate detection, expiry, and generated views. No scholarly escalation is required.
