---
name: plumbing-plan-views
description: Creates plumbing (VVS) plan views on every building level of a Revit MEP model – Sewage (50), Drainage (52), Domestic Water (53), Heating (56), a combined VVS view, and one working view per level for the user – each with the right view template, view type and Project Browser folder. Use when asked to set up plumbing/VVS views, create drainage, heating and water plans for all levels, or prepare a new MEP model's views before modelling starts.
---

# Plumbing plan views

Sets up the plan views a plumbing project needs **before modelling starts**:
one sheet view per discipline per level, one combined VVS view per level, and
one working view per level for the current user. Views get their graphics and
Project Browser folder from view templates, so the skill applies templates and
never sets graphics or folder values on individual views.

Step 1 of the drawing workflow: **plan views → sheets (`sheets-from-list`)
→ annotation (`sheet-annotation`)**. Views are cropped here, before they go
on sheets.

## Requirements

- Revit with the model open, and an MCP bridge that runs C# inside Revit
  (e.g. a `send_code_to_revit` tool with `query` / `modify` modes and dry run).
  The scripts are written as the body of an `Execute` method that has
  `document` in scope and returns a string.
- The model's view template naming follows `SV_<nn>_Plan_*` (sheet views) and
  `DV_Plan_*` (design views). If it doesn't, ask the user to pick the
  templates and put their names in the script's INPUTS block.

## Ask the user (only these three)

1. **Initials** for the working views, e.g. `ABC` → `WV_<level>_ABC`.
   Always ask; don't shorten the Revit username into initials yourself
   (usernames often contain machine or ID suffixes). It is only the
   no-answer fallback, used as-is.
2. **View-name language**: English (default), Danish or Norwegian.
3. **View scale**: 1:100 (default), or e.g. 1:50 / 1:200. Applied to every
   new view. If a view template controls View Scale, the template's scale
   wins and the script reports how many views kept it.

Do **not** ask about levels: every real building level is used (see Levels).

### No answer within 60 seconds → use the defaults

Ask all three questions in one message and show each default. If the user
gives no answer within **60 seconds** (where the client supports a timeout),
or answers "default", continue with:

| Input | Default |
|---|---|
| Initials | the Revit username, used as-is – flag it in the report so the user can rename the working views |
| Language | English |
| Scale | 1:100 |

Say in the report which values were defaults.

## What gets created

| Discipline | Template (found by prefix) | View type | EN | DA | NO |
|---|---|---|---|---|---|
| 50 Sewage | `SV_50_Plan_` | `Sheet View - 50_…` | Sewage | Afløb | Avløp |
| 52 Drainage | `SV_52_Plan_` | `Sheet View - 52_…` | Drainage | Regnvand | Overvann |
| 53 Domestic water | `SV_53_Plan_` | `Sheet View - 53_…` | Domestic Water | Brugsvand | Tappevann |
| 56 Heating | `SV_56_Plan_` | `Sheet View - 56_…` | Heating | Varme | Varme |
| Combined | `SV_Plan_VVS` | 53 type | VVS | VVS | VVS |
| Working view | `DV_Plan_…` (input) | `Design View - …` (input) | `WV_<level>_<initials>` | same | same |

- Sheet view name: `SV_<level name>_<label>`, e.g. `SV_Level 1_Heating`.
- Level names are used exactly as they are in the model.
- Browser folder names stay in English: they come from the templates
  (`<nn>_<Discipline> › M1 Plans`; combined: `VVS › M1 Plans`).
- Apartment templates (`SV_Apartments_*`) and the apartments subfolder are
  never used.

## Levels

- Use every level of the host model, ordered by elevation.
- Skip helper levels: names starting with `WORK`, `REF` or `TEMP`
  (`SKIP_LEVEL_PREFIXES`). Warn if two used levels share an elevation.
- Linked-model levels can't host plans. If the host has no levels, stop and
  tell the user.
- Show the level list in the plan (step 4) so the user can exclude one
  (`SKIP_LEVELS`), but don't ask a separate question.

## Steps

1. **Connect** – list Revit instances, pick the one with the user's model,
   pass the model path as `expectedDocumentPath` on every call.
2. **Inspect (read-only)** – run [scripts/inspect.cs](scripts/inspect.cs) in
   `query` mode. It reports levels (used / skipped), the discipline templates
   and view types it found, the combined template, working-view template
   candidates, folder parameters, and plumbing views that already exist.
   If a discipline template is missing, ask the user which template to use.
3. **Ask** initials, language and scale (default 1:100); after 60 s
   without an answer, use the defaults above.
4. **Plan** – fill in the INPUTS block of
   [scripts/create_views.cs](scripts/create_views.cs) and run it with
   `dryRun: true`. Show the user the plan: levels × views, template, type,
   what will be skipped, and any view type / template that will be created.
5. **Apply** – run the same code with the returned `planId`. It:
   - creates a missing `Sheet View - <nn>_<Discipline>` type by duplicating
     an existing sheet-view type;
   - creates the combined template `SV_Plan_VVS` if missing (copy of
     `COMBINED_SOURCE`, or the 53 template), sets its folder to `VVS`,
     switches on every filter that is visible in the 50/52/53/56 templates,
     and leaves View Scale to each view (like the discipline templates);
   - creates the views, skipping any that already exist;
   - crops each new view to the grid extents + 2 m (fallback: extents of
     pipes/ducts/equipment/walls), hides the crop frame and turns
     annotation crop on – so elevation markers don't make the view too
     wide for a sheet. Before anything is modelled there may be nothing to
     crop to; the views are then left uncropped and reported.
     [scripts/crop_views.cs](scripts/crop_views.cs) crops existing views
     the same way (run it later, or before making sheets).
6. **Verify** – the script prints each view with level, scale, view type,
   template and folder / subfolder, read back from the model. Quote the bridge's
   own change counts, not your own.
7. **Save** – only when the user asks (Revit asks them to Allow).

## Skip rules (safe to re-run)

A view is skipped when either is true:
- a view with the same name exists, or
- a plan view on the same level already uses the same discipline template
  (catches older views with other names or languages).

Working views are matched by name only (other users have their own).
Re-running after levels are added creates only the missing views.

## Never

- Rename or delete existing views or templates (the combined template is
  only created, or reused by name).
- Set folder/browser parameters on individual views – templates own them.
- Put project, client or person names into this skill or its scripts.

## Pitfalls

- `View.Duplicate()` fails on view templates – copy them with
  `ElementTransformUtils.CopyElements`.
- Large models can push a run past the bridge's time limit (~60 s); dry
  runs that create many views are the slowest, because the preview has to
  roll them back. A timed-out call may still finish: check the instance
  status and read back the result before running anything again; never
  blindly repeat it. If a full dry run keeps timing out, preview one level
  (`SKIP_LEVELS` = all others), then apply level by level.
- Views on levels with nothing modelled look empty – expected before
  modelling starts; don't report it as an error.
- Template-controlled parameters are read-only on views; change them on the
  template.

## Tested with

- Revit 2026, masked MEP test model: 8 levels × 6 views, 43 created, 5
  existing skipped, Drainage view type created, combined template with 19
  extra filters switched on.
