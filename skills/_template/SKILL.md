---
name: skill-name
description: One or two sentences on what this skill does for Revit MEP drawings and when an agent should use it, e.g. "Creates ventilation plan views per level from a view template. Use when asked to set up or regenerate ventilation plans."
---

# Skill title

## When to use
- Trigger phrases or situations.

## Inputs
| Input | Example | Required |
|-------|---------|----------|
| View template name | `M_Ventilation_Plan` | yes |

## Steps
1. **Inspect** – query the model for what exists (levels, views, sheets,
   families) and report it.
2. **Plan** – list what will be created or changed; dry-run if supported.
3. **Apply** – make the change in one named transaction.
4. **Verify** – re-query and report counts; capture the view if possible.

## Scripts
- `scripts/example.py` – what it does, its inputs, and whether it modifies the model.

## Notes and pitfalls
- Revit version differences, API gotchas, things that commonly fail.

## Tested with
- Revit 20xx
