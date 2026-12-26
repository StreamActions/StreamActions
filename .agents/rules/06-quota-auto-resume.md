---
trigger: always_on
description: Automatically manages background auto-resume timers for 5-hour and weekly quota resets.
---

# Quota Auto-Resume Protocol

- **Scope:** Applies ONLY to the top-level main agent (`orchestrator` or standalone main agent). Delegated subagents must NEVER start or modify background timers.
- **Operator-Provided Quota Time:** Whenever the operator states the time remaining on either the **5-hour quota** or the **weekly quota**, calculate `stated_time + 5 minutes` and immediately start a background auto-resume timer for that duration.
  - Set the timer's resume message to include the marker `QUOTA_RESUME` along with a 1-line summary of the current task/phase to continue.
- **On `QUOTA_RESUME` Wake-Up:**
  1. Check if there is still unfinished, actionable work in the current plan/task.
  2. **If work remains:** Immediately arm a new background auto-resume timer for **5 hours and 5 minutes (305 minutes)** with the `QUOTA_RESUME` marker *before* resuming execution, then continue the task.
  3. **If all work is complete or blocked on operator input:** Do **not** arm another timer. Report final status and stop.
- **Checkpoint:** before arming any timer, and on wake-up after re-arming, follow "Quota-pause checkpoint" in `orchestrator.md`. Delete `.agents/quota-checkpoint.md` when no timer is armed