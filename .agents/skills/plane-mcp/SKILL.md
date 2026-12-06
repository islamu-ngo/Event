---
name: plane-mcp
description: "Load when operating ISLAMU Event (`EVENT`) work items directly through the Plane MCP server: PQL queries, retrieving EVENT-NNN, Version Module membership (v0.1.0/v1.0.0), comments, links, attachments, Intake triage, epics/parent nesting, or deletions. Do not use for YAML authoring, ID minting, or `plane push`/`pull` (use plane-compose)."
type: pattern
enforcement: suggest
priority: high
---

# Plane MCP

## Required project data

Read [ISLAMU Event project IDs](resources/islamu-event-project.md) before the first mutating call in a turn. It holds the project, state, label, type, and Version Module UUIDs; never copy them into this router. Sizing and hierarchy rules come from the [work-item taxonomy standard](../../../docs/internal/project-management/work-item-taxonomy-and-granularity-report.md).

## Sync state first

Before any mutating call, and before reporting an item's status, run the [sync-state gate](../plane-compose/resources/sync-state-gate.md). Plane MCP is its Cloud reader: whenever this server is available, use it, not `plane diff` or `plane pull`.

- Read the item with `retrieve_by_identifier` (sparse `fields`, always including `updated_at`). Compare it with its `.plane/state.json` baseline (`last_synced`) and the local YAML.
- If Cloud is newer, list the changes with `workitem_activity` before you edit anything.
- Touch only items the active plan owns. An item from another programme is read-only to you, whatever its local draft says.
- A general go-ahead ("do what's best", "you are free") never authorizes overwriting a Cloud edit or acting on foreign items.

## Boundary with plane-compose

- `plane-compose` owns YAML truth: fields, schema, and `EVENT-XXX` minting through `id:` write-back. MCP owns what YAML cannot express: Version Module membership, comments, links, attachments, activity, Intake, PQL, deletions.
- Never create an item through MCP and then hand-write its `id:` into `event/work/*.yaml`. `plane push` tracks items through `.plane/state.json` and would create a duplicate. To bring an existing Plane-only item under YAML, add its state entry first ([plan-tracking](../plane-compose/resources/plan-tracking.md) stage 1, step 5).
- Ordering: finish `plane push`, then MCP mutations. Never change a YAML-held field (state, labels, parent, priority, assignees, description) of a YAML-tracked item through MCP; then routine work needs no `plane pull`, which takes about `items ÷ 50` minutes on `EVENT`.
- `EVENT` uses **Version Modules**, not Cycles. Release scope lives in modules `v0.1.0` and `v1.0.0`; there are no Event cycles.

## Rules

- Search or PQL-list before create; update a matching item instead of duplicating it.
- Resolve `EVENT-NNN` with `workitem` `retrieve_by_identifier` before any call that needs a UUID.
- Request sparse `fields` (for example `id,name,state,updated_at`) on reads; full payloads waste context.
- Derive state from evidence (merged PR, CI run, ADR), never from description text alone.
- An Epic is a work item whose `type_id` is the `Epic` type. An Epic never gets a `parent`; a Sub-item (child of a Work Item) never gets children.
- Epics are committed, bounded programs (`INV-TRACK-002`, [Epic quality bar](../plane-compose/resources/work-item-authoring.md#epic-quality-bar)). A `parent` is optional: never attach an item to a legacy area Epic or to the nearest Epic just to give it a home.
- New items use the types `Feature`, `Bug`, `Security` or `Chore`; `Refactor`, `Test`, `Docs`, `CI/CD` and `Config` are retired types, replaced by kind labels on a `Chore`.
- Items you create in an unstarted state (`Candidate`, `Backlog`, `Waiting Dependency`, `Todo`) carry `assignees=[]`. Never strip assignments a maintainer made on existing items. `priority` encodes functional criticality, not deadline.
- Touch only the items the active plan creates or binds ([plan-tracking](../plane-compose/resources/plan-tracking.md)). No opportunistic backlog clean-up; bulk changes are separate, explicitly requested tasks.
- Deletion, bulk mutation, or ambiguous targets need explicit maintainer confirmation of the exact ID set first. Never delete an ID cited in Git history, `docs/`, `.agents/`, or an ADR; mark it `Replaced` instead.
- Respect Plane Cloud's limit of about 60 requests per minute. Run bulk work in bounded sequential batches, checkpoint completed IDs, and resume from the checkpoint after HTTP 429.

## Tool map (live resource-action server)

| Need | Tool and action |
|---|---|
| Find / filter | `workitem` `search` (`query`) or `list` (`project_id`, `pql`, `per_page`, `cursor`, `fields`); read `get_pql_reference` before composing PQL |
| Count / audit | `workitem` `count` with `group_by` (`state_id`, `type_id`, `issue_module__module_id`, `assignees__id`) |
| Read one | `workitem` `retrieve_by_identifier` (`EVENT-NNN`) or `retrieve` |
| Create / edit / nest | `workitem` `create` / `update` (`parent`, `type_id`, `state`, `priority`, `assignees`, `labels`) |
| Labels / assignees delta | `workitem` `manage_label` / `manage_assignee` (merge, removals first) |
| Delete / archive | `workitem` `delete` (irreversible) / `archive` (completed or cancelled only) |
| Version Module membership | `module` `manage_workitems` (`add_ids`, `remove_ids`), read back with `list_workitems` |
| Epic type / children | `workitem_type` `resolve` (`name="Epic"`); children via PQL `childOf("EVENT-NNN")` |
| Epic audit (read-only) | `list` with `pql: type = "<Epic type UUID>"`, `fields: sequence_id,name,state,created_at`; flag titles with `&`/`and`/comma lists, open longer than a quarter, more than 3 started; then `count` `childOf("EVENT-NNN")` per open Epic and flag more than 12 |
| Comments / links / files | `workitem_comment`, `workitem_link`, `workitem_attachment` |
| History / relations | `workitem_activity` (per-field `old_value`/`new_value`: drift check and overwrite recovery), `workitem_relation` |
| Community intake | `intake` |
| Schema reads | `state`, `label`, `workitem_type`, `module`, `milestone` |

## Workflow

### Single item

1. Search or retrieve; compare any match and its `updated_at` with the local baseline (sync-state gate step 3).
2. Create or update only the requested fields.
3. For release scope, add the item to its Version Module.
4. Read back and report `EVENT-NNN`, title, state, labels, priority, and module.

### Bulk change

1. Build the exact ID set with paginated PQL and dedupe it. Record it in the task ledger before mutating.
2. Remove protected (Git/ADR/docs-cited) IDs from any delete set and confirm the remainder with the maintainer.
3. Execute in bounded batches, logging completed and remaining IDs after each batch.
4. Verify with `count` or `list_workitems` read-back. If the batch changed YAML-held fields, mirror them in `event/work/*.yaml` before the next push that touches those items ([conflict resolution](../plane-compose/resources/conflict-resolution.md#default-targeted-cloud-read-then-a-local-field-merge)). A full pull is a separately scheduled maintenance resync, not the fix.

## Verification

- Every mutation has a read-back; bulk runs report per-batch success, failure, and the exact IDs safe to retry.
- After MCP changes, `cd event && plane validate --offline` shows no errors and `plane push --work-only --dry-run` shows no unexpected diffs.
