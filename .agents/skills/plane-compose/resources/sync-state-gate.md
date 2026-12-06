# Sync-state gate: check local and Cloud before every Plane write

**Read when:** before any `plane push`, before any Plane MCP mutation, and before reporting an item's Plane status.
The gate is mandatory, including when the user has delegated Plane management or said "do what's best". Run it
from the Plane Compose project folder (`event/` in this repository).

## Why the gate exists

On 2026-12-04 an agent ran `plane push --work-only --force` for one programme. The push set also held 12 items from
other programmes' local `work/active-*.yaml` drafts (7 new, 5 updates). The conflict check found 5 items changed in Cloud since the last
sync (`EVENT-6890`–`EVENT-6894`), and `--force` accepted the overwrite without a prompt. The Plane activity history
showed that nothing human-authored was lost: the replaced descriptions were the same text in UI editor formatting,
or older versions of the local text. That was luck. Every rule below closes one step of that failure.

## Step 1 — Local state

```bash
cd event
plane status                          # offline: pending local changes against .plane/state.json
plane schema validate && plane validate --offline
plane push --work-only --dry-run      # the exact create/update set a push would send
```

`plane push` has no per-file filter: the dry run lists every pending change in every `work/*.yaml` file, yours or not.

## Step 2 — Ownership of every item in the push set

Mark each create and update in the dry run as **own** or **foreign**:

- **Own:** the item lives in the active task's `work/active-<task>.yaml`, or the active plan's Plane Tracking Plan
  creates or binds its `EVENT-N`.
- **Foreign:** anything else, such as another programme's active file or an unrelated block in `work/workitems.yaml`.

A foreign item never goes out in your push. Its unpublished draft belongs to that programme's owner, who decides
when to publish it. Hold its file back for the push: move it outside `work/` and restore it unchanged afterwards
([sync protocol](sync-protocol.md#hybrid-plane-compose--plane-mcp-batches)). Never edit a foreign file. Rerun the dry
run; it must now list only own items.

## Step 3 — Cloud state of every own update (Plane MCP first)

For each own item the dry run updates:

1. Read Cloud with Plane MCP `workitem` `retrieve_by_identifier`, with
   `fields=id,name,state,assignees,labels,priority,parent,updated_at`.
2. Read the item's baseline: `jq '.work_items["id:EVENT-N"]' .plane/state.json` (`remote_id`, `last_synced`,
   `content_hash`).
3. If Cloud `updated_at` is later than `last_synced`, someone changed the item in Cloud. List the changes with
   `workitem_activity` `list` (each entry gives `field`, `old_value`, `new_value`, actor and time). Continue at step 4.

Without Plane MCP, there is no cheap Cloud read: `plane diff` fetches every tracked item, which takes over an hour on
`EVENT`. Report the Cloud state as **unverified**, keep the push conflict check on, and treat any conflict it
reports as a stop.

## Step 4 — Decide per item

| Local change since sync | Cloud change since sync | Action |
|---|---|---|
| No | No | Nothing to do. |
| Yes | No | Push it with the conflict check on. |
| No | Yes | Mirror the Cloud values into YAML ([conflict resolution](conflict-resolution.md#default-targeted-cloud-read-then-a-local-field-merge)); push only if you also need a local change. |
| Yes, different fields | Yes | Merge: keep the Cloud fields and apply only the fields you changed. |
| Yes, same field | Yes | Stop. Show the owner both values and ask which wins. |
| Any | Any, foreign item | Don't push it. Cloud wins; the item's owner reconciles it. |

## Step 5 — Push

`plane push` asks for confirmation, and v0.5.2 has no `--yes`. `--force` removes every prompt, the conflict prompt
included. Choose the first option that applies:

1. **The user runs the push.** Ask them to type `! cd event && plane push --work-only` in the session, read the
   prompts and answer them. This is the default whenever your shell can't answer prompts.
2. **The agent pushes with `--force`** only when all three hold, and you record each proof in the task ledger:
   - the dry run lists only own items (step 2);
   - every own update passed step 3 with no Cloud change, or was reconciled in step 4;
   - the user approved this specific push after seeing the item list.

If a conflict table still appears in the output, the push raced another writer. Stop, report it, and recover
(below).

## What an approval covers

- "Do what's best", "you are free" or "send it to Plane" approve publishing **your own reviewed items**.
- None of them approves overwriting Cloud edits, pushing foreign items, or using `--force` with a reported conflict.
- Overriding a conflict needs the owner's decision per item, after they see the field-by-field comparison.
- When you are unsure, the answer is to hold back and ask. A delayed push costs minutes; an overwritten edit may be
  unrecoverable.

## Recovery after an overwrite

1. Name the items from the push output's conflict table, then resolve their `EVENT-N` from the local YAML.
2. For each item, `workitem_activity` `list` shows the overwrite as entries at the push time. Their `old_value` is the
   Cloud value that was replaced.
3. Restore a real loss with MCP `workitem` `update` (Cloud first), then mirror the same value into the owner's YAML.
   That keeps the next push from overwriting it again. Mirroring is the one exception to the rule against MCP edits of
   YAML-held fields.
4. Report each item with what was replaced and whether a restore was needed.

**Official:** https://developers.plane.so/dev-tools/plane-compose/sync-projects
