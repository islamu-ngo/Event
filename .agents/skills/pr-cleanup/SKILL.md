---
name: pr-cleanup
description: "Load when asked to run PR cleanup or finalize a specific GitHub PR targeting develop: record all remaining work in the local backlog, merge with a merge commit if still open, fast-forward develop, and remove its branch and worktree. Do not use for review-only requests or ordinary implementation handoff."
type: workflow
enforcement: suggest
priority: high
---

## Rules

- An explicit `pr-cleanup` invocation for an identified PR authorizes the merge and cleanup of that PR's verified branch and worktree. A review request, a generic skill load, or remembered approval does not. Ask if the target or ownership is ambiguous.
- Keep `dev/backlog/` local to the main `develop` checkout. Never stage, force-add, commit, or push the backlog or ignored execution records. Do not switch the main checkout's branch, use a different merge method, bypass merge requirements, or clean up any sibling scope.
- For a planned scope, follow [Merge Reconciliation And Authorized Cleanup](../implement-tasks/resources/pr-execution-lifecycle.md#merge-reconciliation-and-authorized-cleanup). Keep unmet requirements visible in the canonical plan, even when duplicated in the backlog. A merge does not prove acceptance.

## Workflow

1. **Identify and inspect.** Load `git-master`; use `GIT_MASTER=1 GIT_PAGER=cat`. Verify `origin` matches the PR repository, its base is `develop`, and record its state, head repository/ref/SHA and exact execution path (`git worktree list --porcelain`). Confirm main is on `develop` and safe to fast-forward. Don't delete fork branches, reused names or unpublished commits. Inventory staged, modified, untracked and ignored files.
2. **Record all remaining work before merging.** Create or update `dev/backlog/pr-<number>-remaining-work.md` in the main `develop` checkout and index it first under Highest in `dev/backlog/README.md`.
   - Reconcile the plan, tasks, context, acceptance, reviews and unresolved comments, final-head CI, quarantines and local checks. Include unfinished implementation, failed/skipped/unrun checks, UI/docs/release/review/tracking work and successor dependencies.
   - Separate merge blockers, deferred scope and baseline/out-of-scope follow-ups. Record evidence, next action, completion criteria, and owner or dependency where known. Label unknowns pending.
   - Preserve and verify ignored ledgers and evidence outside the worktree without overwrites or credential exposure. Account for runtime data and all other local content before removal.
3. **Merge on GitHub.** For an open PR, re-check the approved head, reviews and required checks. Confirm the target permits a direct merge commit; if it requires a merge queue or direct-merge eligibility cannot be verified, stop before running the merge command. Run `gh pr merge <number> --repo <owner/repo> --merge --match-head-commit <verified-head-sha>`. Do not use `--delete-branch` here; cleanup follows pull and verification. Do not use `--admin`, `--auto`, or substitute squash/rebase. Stop if requirements are unmet unless the user explicitly waived an applicable *local* gate; never bypass GitHub protections. Re-read PR state and merge SHA. If already merged, do not merge again; record the actual merge and verify its content before cleanup, including for squash/rebase. If closed unmerged, leave branches/worktree intact and report.
4. **Pull and verify.** In the clean main `develop` checkout run `git pull --ff-only origin develop`. Verify the recorded merge SHA is reachable from local `develop` with `git merge-base --is-ancestor <merge-sha> HEAD`. For a merge just performed, verify the merge commit has two parents and its second parent matches the approved PR head. If the pull or the merge/content verification fails, do not delete anything. Update the backlog and selected canonical record with the observed merge and follow-up status.
5. **Remove only this PR's artifacts.** From the main checkout:
   - If the origin head ref matches the verified SHA, delete it with `git push --force-with-lease=refs/heads/<head-branch>:<verified-head-sha> origin :refs/heads/<head-branch>`. The explicit lease guards this deletion only. If absent, record it; if changed, stop.
   - If `<worktree>/event` is a symlink to the shared `event/`, run `unlink "<worktree>/event"` (no trailing slash) and verify the shared directory is intact. If absent, continue. Stop for a real directory or unexpected target; never traverse or delete it.
   - After preservation checks, run `git worktree remove "<worktree>"`, then `git branch -d -- "<head-branch>"`. Confirm the local tip still matches the verified head and is reachable from `develop` for merge-commit PRs. Skip already absent artifacts; report any refusal and obtain specific authorization before forcing.
6. **Prune and report.** Run `git fetch --prune origin` to clear stale remote-tracking refs. Inspect `git worktree prune --dry-run --verbose` first; run `git worktree prune` only if it would not prune unrelated entries. Verify `develop` still contains the merge; verify the exact remote, remote-tracking, and local branch refs are absent and that the worktree path and registration are gone. Report the PR URL, merge method and SHA, pull result, backlog path, preserved artifacts, deletion/prune results, and remaining work or blockers. Record completed steps so a retry resumes only unfinished operations.

## Verification

- Use `git ls-remote --exit-code --heads origin "refs/heads/<head-branch>"`: exit 2 means absent; other nonzero results do not prove deletion.
- Use `git show-ref --verify --quiet "refs/heads/<head-branch>"` and the same check for `refs/remotes/origin/<head-branch>`. Verify both refs are absent, and check both the filesystem and `git worktree list --porcelain` for the exact worktree path.
- Verify the backlog entry and its index link exist in the main checkout, and that neither file was staged. Distinguish an observed successful cleanup from a blocked or unverified step.
