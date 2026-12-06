# Output Template — Chat Response Structure

Senior CTO feedback **never** writes or generates any `*-cto-review.md` or feedback files in `dev/active/<task>/`. Zero review files on disk.

Instead:
1. **Direct Triad Refinement**: 100% of the CTO's review brain and architectural rigor goes directly into updating the workstream triad in place:
   - `dev/active/<task>/<task>-plan.md`
   - `dev/active/<task>/<task>-context.md`
   - `dev/active/<task>/<task>-tasks.md`
2. **Autonomous Execution Without Approval**: The CTO skill does not pause to request user approval before applying these edits; it applies them directly.
3. **Reader-First Chat Reporting**: All findings, decisions, and applied modifications are reported back to the user in a crisp, high-signal chat response following [reader-first writing](../../conventional-commit/resources/reader-first-writing.md#progress-and-completion-reports). Lead with the executive verdict and practical engineering consequence before detailing technical mechanisms.

## Required Chat Response Structure

The finishing chat response must follow this structure:

```markdown
## Senior CTO Feedback & Triad Refinements Applied

### Executive Verdict & Direction
**Verdict:** [Approved as Refined | Multiphase Refinement Applied | Scope Preserved & Aligned | Changes Required]
[A direct, benefit-led 2-3 sentence executive statement explaining the architectural problem, what changes for the workstream, why the triad was updated, and the overall readiness.]

---

### Key Decisions Made
- **[Decision 1 — e.g. Architectural Boundary]**: [Decision summary, e.g., Enforced server-side HAL link affordances and moved validation out of Blazor UI into CQRS command pipeline.]
- **[Decision 2 — e.g. Breaking Change / Simplification]**: [Eliminated deprecated route aliases and legacy adapter shims in favor of clean V1 contracts.]
- **[Decision 3 — Sequencing / Right-Sizing]**: [Retained all requested capabilities in the same programme; kept within 1–2 multi-phase PRs with atomic phase commits (or split/consolidated scopes, each remaining boundary tied to its forcing reason, with readiness conditions and per-PR acceptance gates).]
- **[Decision 4 — e.g. Invariant Verification]**: [Mandated failing Red-phase tests for concurrency race on order capture before handler implementation.]

---

### Changes Applied to the Triad

#### 1. Implementation Plan (`<task>-plan.md`)
- **Architecture & Boundaries**: [Key modifications made in Section 5]
- **Behavioral Scenarios**: [Added/refined WHEN/THEN specifications in Section 3]
- **PR Scopes, Phasing & Exit Criteria**: [Restructured PR scopes and their phases, clarified readiness, acceptance and exit criteria]
- **Breaking Changes**: [Explicitly documented deleted legacy paths in Section 12]
- **Metadata**: Updated CTO Review status to `Applied & Aligned (YYYY-MM-DD)`

#### 2. Context (`<task>-context.md`)
- **Quick Resume & Status**: [Synchronized active status; NEXT names the active PR scope, or the earliest Planned candidate and its readiness conditions]
- **Delegated Scope Amendments**: [Amendments recorded for live owners of Implementing/In review scopes, or "none delegated"]
- **Key Decisions**: [Recorded architectural forks, breaking change positions, and scoping boundaries]
- **Validation Baseline**: [Updated targeted test commands and baseline verification checks]
- **Blockers & Risks**: [Removed stale items, documented active dependency gates]

#### 3. Task Checklist (`<task>-tasks.md`)
- **Test-First Invariant Ordering**: [Restructured tasks into explicit Task N.1 Red Phase (failing tests) -> Task N.2 Green Phase (handler) -> Task N.3 Refactor]
- **Anti-Tautology**: [Replaced shallow mock assertions with domain invariant and contract assertions]
- **Atomic Commit Contracts**: [Authored complete Conventional Commit packets for every phase, with path-limited git commands and benefit-led titles]
- **PR Registry & Right-Sizing**: [Preserved all requested outcomes; registry lists every scope; right-sized to 1–2 multi-phase PRs by default (each extra boundary tied to a forcing reason; boundaries without one consolidated) without moving required work to backlog.]

---

### Top Risks Resolved / Mitigated
- **"The Worst Break" Adversarial Scenario**: [Named catastrophic failure mode and how the Red phase invariant test prevents it]
- **Tenant Isolation & Security**: [How fail-closed tenant checks or authz boundaries were tightened]
- **Delivery & Rollback**: [How migration safety or self-hoster recovery was ensured]

---

### Execution Readiness & Next Step
[Clear, direct guidance on the exact next step for the developer or implementing agent, naming the PR scope rather than a hard-coded first phase, e.g.:
"The triad is refined. **PR-FOUNDATION (persistence foundation)** is the earliest Planned scope; it becomes Ready once its readiness conditions hold. Run /implement-tasks to resume the active scope or start that scope; its first task authors the failing invariant tests in `tests/...`."
If a scope is already Implementing or In review, name it, its owner and any amendments recorded for them.]
```

## Answer Style Rules

- **Scope preservation**: Report which later PR scopes own every remaining requested outcome. A merged early PR is not completion of the whole programme; backlog creation is not a right-sizing result.

- **Zero review markdown files**: Never create `*-cto-review.md` in `dev/active/<task>/`.
- **Direct in-place edits**: Always edit the triad files (`plan.md`, `context.md`, `tasks.md`) directly before delivering the chat response.
- **Durable triad preservation (Never chat-only)**: Chat is strictly an executive summary. All technical rigor, scorecards, worst-break invariants, and risk mitigations MUST be written into `plan.md`, `context.md`, and `tasks.md` first. Never leave critical review insights only in ephemeral chat.
- **Start with the verdict**: Be decisive and direct.
- **High-signal, bounded length**: Crisp and clear—do not overwhelm the user with walls of text, but never skip critical technical details (concrete class names, endpoints, test classes).
- **Concrete evidence**: Cite real project paths, types, commands, and PR scope IDs with descriptive names alongside phase numbers.
- **No generic praise**: Provide blunt, senior architectural leadership.
