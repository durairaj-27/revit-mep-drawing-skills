---
name: plumbing-plan-views
description: Creates plumbing (VVS) plan views on every building level of a Revit MEP model – Sewage (50), Drainage (52), Domestic Water (53), Heating (56), a combined VVS view, and one working view per level for the user – each with the right view template, view type and Project Browser folder, and with grids from linked models turned off. Use when asked to set up plumbing/VVS views, create drainage, heating and water plans for all levels, or prepare a new MEP model's views before modelling starts.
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
   **Required, no default**: ask whoever is running the skill, every time,
   and wait for their answer. Never fill them in from the Revit username,
   an earlier run, existing `WV_` views or an example.
2. **View-name language**: English (default), Danish or Norwegian.
3. **View scale**: 1:100 (default), or e.g. 1:50 / 1:200. Applied to every
   new view. If a view template controls View Scale, the template's scale
   wins and the script reports how many views kept it.

Do **not** ask about levels: every real building level is used (see Levels).

### No answer within 60 seconds → defaults for language and scale only

Ask all three questions in one message and show the defaults. If the user
gives no answer within **60 seconds** (where the client supports a timeout),
or answers "default":

| Input | Default |
|---|---|
| Initials | **none – stop and wait.** "Default" doesn't answer this one: ask again for the initials. Create nothing until you have them |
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
3. **Ask** initials, language and scale (default 1:100). Wait for the
   initials; for the other two, use the defaults after 60 s.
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
   - **turns linked grids off** (`HIDE_LINKED_GRIDS`, on by default) – see
     "Linked grids" below;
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

## Linked grids

The host model has its own grids; linked models (architect, structure, other
MEP files) usually bring the same grids again. Linked grids double up the
grid lines and their heads can sit past the crop region, which makes the
viewport wider on the sheet. So the plan views show only the host's grids:

- One view filter, `Linked grids - hidden` (`LINKED_GRID_FILTER`): category
  Grids, rule "IfcGUID does not equal …" for every host grid. A grid that
  passes is not a host grid, so it comes from a link.
- The filter is added **unticked (hidden)** to the four discipline templates
  and the combined template, so every view using them – new or existing –
  gets it. Working views (`DV_Plan_…`, shared with other users) are left
  alone.
- Re-running the script updates the filter's rules to the current host
  grids (needed after grids are added: a new host grid is hidden until then).
- Why not other rules: the Revit API can't switch off a category inside a
  link (`RevitLinkGraphicsSettings` has no category settings), and the grid
  **type name** is not enough – a link often uses the same grid type as the
  host (tested: one of two links kept its grids). The **workset** rule hid
  nothing.
- WARN lines: host model without grids (filter skipped – the linked grids
  are then the only grids); host grids without an IfcGUID (they'd be hidden
  too); a template that doesn't control Filters; links shown "By linked
  view" (host filters don't reach them).

## Skip rules (safe to re-run)

A view is skipped when either is true:
- a view with the same name exists, or
- a plan view on the same level already uses the same discipline template
  (catches older views with other names or languages).

Working views are matched by name only (other users have their own).
Re-running after levels are added creates only the missing views.

## Never

- Rename or delete existing views or templates (the combined template is
  only created, or reused by name). The only change to existing templates is
  adding the linked-grid filter and the combined template's settings above.
- Set folder/browser parameters on individual views – templates own them.
- Put project, client or person names into this skill or its scripts.

## Pitfalls

- `View.Duplicate()` fails on view templates – copy them with
  `ElementTransformUtils.CopyElements`.
- Setting `CropBox` on a new view is slow with large links loaded (3–8 s per
  view), whatever the order of the calls. The script therefore crops one
  view per level with the links category hidden (~1 s), shows the links
  again, copies that view for the other disciplines, and applies types and
  templates last. Keep that order: copying after a template is applied
  would carry its settings over to the next discipline.
- Very large models can still push a run past the bridge's time limit
  (~60 s). A timed-out call may still finish: check the instance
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
- Same model with 5 large links loaded, from scratch: all 48 views (8 levels
  × 6) previewed and created in one call each, within the time limit.
  Before the crop change the same preview took 129 s and timed out.
- Same model, 19 host grids and two links with 19 grids each: the linked-grid
  filter left 19 host grids and 0 linked grids in the views; the heating
  viewports went from 643 to 621 mm wide (same as the other disciplines).
  Views already on sheets: re-centre them and move their titles back
  afterwards (`sheets-from-list`, `PHASE = "position"`, then `"titles"`):
  the box shrinks on one side and the title stays behind, outside the
  title block.
