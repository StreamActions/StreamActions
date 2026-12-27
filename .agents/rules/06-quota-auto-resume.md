---
trigger: always_on
description: Automatically manages background auto-resume timers for 5-hour and weekly quota resets.
---

# Quota Auto-Resume Protocol

- **Scope:** Applies ONLY to the top-level main agent (`orchestrator` or standalone main agent). Delegated subagents must NEVER start or modify background timers
- **Timers are one-shot:** Use the `schedule` tool with `DurationSeconds` only (no cron, no `IsDaemon`). Duration is `(stated time + 5 minutes)` converted to whole seconds, rounded up. Example: `1h 47m` becomes 112 minutes, or 6720 seconds
- **Labels:** Every timer's prompt starts with `QUOTA_RESUME:5H` or `QUOTA_RESUME:WEEKLY`, followed by a 1-line summary of the task/phase to continue

## Arming (operator states remaining quota time)
- Applies whenever the operator states the time remaining on the **5-hour quota**, the **weekly quota**, or both
- Perform these steps in order:
  1. Write the checkpoint (see "Quota-pause checkpoint" in `orchestrator.md`; the standalone main agent follows the same format)
  2. List background tasks with `manage_task` and cancel every existing `QUOTA_RESUME` timer that has the same label as one you are about to arm (never leave two timers with the same label)
  3. Arm one timer per stated quota, each with its own label. When both are stated, arm both
  4. Confirm the timers exist with `manage_task` `list`. If arming failed, tell the operator
  5. If the operator says the quota is exhausted, end the turn immediately. Do not continue working into an exhausted quota. If the operator does not say so, or it is unclear, keep working on the task with the timers armed, and end the turn only when a quota error occurs
- If both quotas are exhausted, the `WEEKLY` timer is the authoritative wake. The `5H` wake may fail while the weekly quota is exhausted, which is expected and is not an error

## On `QUOTA_RESUME` wake-up
- **Autonomous resume:** a wake is operator-authorized. Start with a one-line "resumed from checkpoint" status, then continue from the checkpoint's "next action" without asking for confirmation or restating the plan
- Stop and ask only for: a `NEEDS_DECISION` result, work blocked on the operator, a command not on the allowlist in `05-sandbox-execution.md` (skip it and list it under `SKIPPED (permission)`), or a destructive action
- The checkpoint records the acting identity (`orchestrator`, or `Override: Main Agent`), which satisfies `01-main-agent-guard.md` on the resumed turn
- If a quota error recurs on resume, re-arm per the rules below using the stated or 305-minute duration, update the checkpoint, and end the turn

1. Read `.agents/quota-checkpoint.md` and restore the ledger. If it is missing, treat the work as complete
2. Decide whether actionable work remains in the checkpointed task/phase
3. **Work remains:**
   - `QUOTA_RESUME:5H`: cancel any other `QUOTA_RESUME:5H` timer, then arm a new `QUOTA_RESUME:5H` timer for **305 minutes** (18300 seconds)
   - `QUOTA_RESUME:WEEKLY`: the weekly window has reset, so arm a new `QUOTA_RESUME:5H` timer for **305 minutes** (18300 seconds) for the 5-hour quota, cancelling any existing one first. Do not re-arm a `WEEKLY` timer unless the operator provides a new time
   - Update the checkpoint, then continue from its "next action"
4. **All work is complete, or blocked on operator input:** cancel every `QUOTA_RESUME` timer, delete `.agents/quota-checkpoint.md`, report final status, and stop

## Completion
- When the task or phase finishes or stops for any reason, cancel all `QUOTA_RESUME` timers and then delete `.agents/quota-checkpoint.md`. Never delete the checkpoint while a `QUOTA_RESUME` timer remains armed

## Limits
- Timers are background tasks tied to the app and conversation. Closing the app, rebooting, or the machine sleeping may lose them. Mention this to the operator when arming a weekly timer
