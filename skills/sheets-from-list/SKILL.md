---
name: sheets-from-list
description: Creates Revit sheets from a sheet list the user gives (text or Excel – sheet number and name) – it always asks for the list first, and without one proposes a list (one sheet per discipline plan) that the user must confirm – places one plan view per sheet by matching the sheet name to a discipline view, and puts the discipline legend in the top-right corner. Title block, sheet size and viewport types follow the project's existing sheets. Use when asked to create sheets, set up drawing sheets from a list, or place views and legends on sheets.
---

# Sheets from a list

Creates only the sheets the user lists – views that don't need a sheet are
left alone. One plan view per sheet, plus its legend.

Step 2 of the drawing workflow: **plan views (`plumbing-plan-views`) →
sheets → annotation (`sheet-annotation`)**. It matches the views
(`SV_<level>_<Discipline>`) and templates (`SV_<nn>_Plan_*`) that
`plumbing-plan-views` creates. Annotate after the views are on their sheets.

## Requirements

- Revit with the model open, and an MCP bridge that runs C# inside Revit
  (e.g. `send_code_to_revit` with `query` / `modify` modes and dry run).
  The script is the body of an `Execute` method with `document` in scope
  that returns a string.

## Ask the user

| Input | Default if no answer within 60 s (or "default") |
|---|---|
| **Sheet list** – number + name, optional view and legend, as text or an Excel file | **a proposed list** (see "Default sheet list") – shown to the user, and used only after they say OK |
| Title block – `Family : Type`, or just `Family` | **size-based**: the family with most size-named types (`TB 4x2`, …), **A1 if the view fits, else A0** (`SHEET_SIZES_MM`); no such family → the title block on most existing sheets |
| Reference sheet (only for a fixed `Family : Type`) | an existing sheet with that title block that holds a discipline plan |

**Always ask for the sheet list first**, in the same message as the other
inputs, and show the defaults. If no answer comes within **60 seconds**
(where the client supports a timeout) or the user answers "default", use
the defaults and say so in the report – except the sheet list: a default
list is only a proposal. Show it in full and **wait for the user's OK**
(or their changes) before making any sheet. Sheet numbers and names
usually come from the project's drawing list, so never make sheets from a
list the user has not seen.

### Default sheet list

Built only when the user gives no list:
- One sheet per discipline plan `SV_<level>_<Discipline>` that is not on a
  sheet yet, for the disciplines the user names (none named → every
  discipline that has plans). Combined VVS and working views are left out.
- Name: `<Discipline>, <level name>` (the view's discipline word and the
  level name exactly as in the model), so the normal view matching finds
  the view.
- Number: `<PREFIX><nn>-1<ll>` – `nn` the discipline code (50, 52, 53, 56),
  `ll` the level's position counted from the lowest level used, from 01
  (e.g. `V53-101`, `V53-102`, …). `PREFIX` defaults to `V`; ask for the
  project's pattern in the same message.
- Show the list as a table (number, name, view) and ask: "Make these
  sheets?"

### Sheet list format

| Sheet Number | Sheet Name | View (optional) | Legend (optional) |
|---|---|---|---|
| V56-101 | Heating, Level 1 | | |
| V53-101 | Domestic Water, Level 1 | SV_Level 1_Domestic Water | 53_Water_100 |

- Text: one sheet per line, columns separated by `|`, `;` or tab.
- Excel: read the first sheet; header row with the column names above
  (any order, case-insensitive). Read it on the agent side and fill the
  `SHEETS` input – the Revit bridge does not read files.

## Rules

### Which view goes on a sheet
1. The **View** column, if filled in (exact view name).
2. Otherwise the **discipline word + level name** in the sheet name:
   Heating/Varme → 56, Domestic Water/Brugsvand/Tappevann → 53,
   Sewage/Afløb/Avløp → 50, Drainage/Regnvand/Overvann → 52, VVS → combined.
   The view must be on that level, use that discipline's template, and not
   be on another sheet. If several match, the one whose name contains the
   discipline word wins.
3. No match or still several → the sheet is **skipped and listed**; never
   guess. Ask the user for the view name.

### Which legend
1. The **Legend** column, if filled in.
2. Otherwise a legend named `<nn>_…_<scale>` (e.g. `56_Heating_Plan_100`),
   preferring names containing `Plan`, and ignoring names containing
   `Automatic`, `Diagram`, `Section`, `Apartments`, `Roof`, `(In Use)`,
   `Udvidet` (project-specific or other drawing types).
3. None or several → sheet made without legend; list the candidates and
   ask the user.
4. VVS (combined) sheets get no legend unless the list names one – the
   combined view is normally a working view, not a sheet.

### Title block and layout
- **Ask the user first.** Three forms:
  - `Family : Type` – exactly that type. Every **non-text instance
    parameter** of a reference sheet's title block of the same type (sheet
    width/height, north arrow, other yes/no switches) is copied, so the new
    sheets match the project's existing ones.
  - `Family` – a size of that family from `SHEET_SIZES_MM`, tried in
    order: **A1 (840 × 594), then A0 (1189 × 841)**. Types must be named
    with a size like `TB 4x2`; the script measures the smallest type to
    learn the module (e.g. 210 × 297) and works out each type's size from
    its name. If the family has no exact A0, it uses the smallest type that
    is at least A0 (e.g. `TB 6x3`, 1260 × 891) and says so. If none of the
    listed sizes exist, the smallest type that fits is used.
  - no answer within 60 s – the same, using the family with the most
    size-named types; if the model has none, the title block on most
    existing sheets (with reference-sheet settings).
- Fit = drawing width ≤ sheet width − `RIGHT_COLUMN_MM` − `MARGIN_MM` and
  drawing height + `LABEL_SPACE_MM` ≤ sheet height − 2 × `MARGIN_MM`. If
  even the largest size is too small, the largest is used and the sheet is
  reported.
- **Drawing size = the view's crop region** at the view scale (crop width ÷
  scale), not the viewport box. Linked models can draw things past the
  crop (grid heads, datums) that make the viewport box wider: in testing,
  615 mm plans had a 643 mm box and were wrongly sized up to A0. Such
  overhang is reported as a NOTE, not used to pick the size. An uncropped
  view uses its viewport box.
- Viewport types: plans get the type most used for plan views on existing
  sheets (`VIEW_VP_TYPE`). If no plan is on a sheet yet, there is nothing to
  copy: list the model's viewport types and ask the user which one to use. **Legends get no view title**: a viewport type
  with the title switched off, preferring one named `No Title`
  (`LEGEND_VP_TYPE` overrides; if the model has none, the type most used
  for legends, with a warning).
- Plan view: centred in the drawing area = title block minus `MARGIN_MM`
  around and `RIGHT_COLUMN_MM` at the right (legend / schedules / title
  text column), with `LABEL_SPACE_MM` (20) kept under it for the title.
- View title text: the sheet name, written to the view's *Title on Sheet*
  parameter if that is empty (`TITLE_FROM_SHEET_NAME`). Otherwise Revit
  prints the internal view name (`SV_…`).
- View title: Revit's default position just under the box; the title line
  is made **as long as the title text** (shrink to 1 mm, measure the
  label, set the length) – not the full view width.
- Measure positions from the title block's **bounding box**, not the sheet
  origin: some title block families draw the sheet away from their origin.
- Legend: box left edge `LEGEND_FROM_RIGHT_MM` (200) from the title block's
  right edge, top `LEGEND_FROM_TOP_MM` (2) below its top edge. A wider
  legend moves left so its right edge stays `LEGEND_FROM_TOP_MM` inside the
  sheet (tested: a 221 mm legend ran 21 mm off an A1 sheet before this).
- A sheet number that already exists is skipped, never overwritten.

### Phases (`PHASE`)
Use `all`: it makes complete sheets, `MAX_SHEETS_PER_CALL` (3) per call, and
reports `left: N -> run again` until every sheet is made. While a sheet is
made, the plan's template is taken off and its links are hidden; both are
put back at the end. That keeps a sheet at about 5-15 s with large links.

The other phases are for sheets that already exist, or for a model where one
complete sheet still goes past the bridge's time limit:

| `PHASE` | Does |
|---|---|
| `place` | makes new sheets with title block, plan and legend, **no layout** |
| `position` | for every sheet in `SHEETS` that exists: sets the title block to the smallest allowed size the drawing fits (up **or down**), centres the plan, moves the legend top-right |
| `titles` | moves a title that sits left of its view back under it (`LABEL_OFFSET_X_MM`), fits every plan title line to its text, warns when a title is outside the title block |

`position` and `titles` read the plans with their links showing. After a
Revit restart that can take 20-60 s per sheet: give them a few sheets at a
time.

## Steps

1. **Connect** – pick the Revit instance; pass the model path as
   `expectedDocumentPath` on every call.
2. **Ask** for the sheet list (first), title block, reference sheet and
   number pattern (defaults after 60 s). No list → build the default
   sheet list, show it, and **wait for the user's OK** before going on.
3. **Fill** the INPUTS of [scripts/create_sheets.cs](scripts/create_sheets.cs).
   Keep `PHASE = "all"` (see "Phases").
4. **Dry run** – show the user, per sheet: view, legend, sheet size, and any
   SKIP / WARN lines.
5. **Apply** with the returned `planId`; quote the bridge's change counts.
   Repeat until `left: 0`.
6. **Verify** – the report gives sheet size, view box vs. drawing area, and
   legend per sheet. A view larger than the drawing area is reported, not
   moved or scaled.
7. **Save** only when the user asks.

## Pitfalls

- A new title block instance starts with the family's default size (often
  A3) – that's why the reference sheet's parameters are copied.
- Plan views without a crop region include elevation markers and other far
  annotation, so they can be much wider than the building (tested: 765 mm
  wide uncropped, 621 mm after cropping to the grids). If a view doesn't
  fit, run `plumbing-plan-views/scripts/crop_views.cs` on it first.
- Cropping a view **after** it is on a sheet moves its title label (it
  stays where it was on the sheet while the box shrinks) and leaves the
  long title line. `crop_views.cs` handles this: it keeps the label offset,
  re-centres the viewport and fits the title line.
- Anything else that makes the viewport box narrower does the same –
  e.g. hiding linked grids whose heads stuck out past the crop: the box
  lost 22 mm on the left, the title stayed, and it ended up 19 mm outside
  the title block. After such a change run `PHASE = "position"`, then
  `"titles"`: it moves titles left of their view back (to the offset the
  other plans on these sheets use, else `LABEL_OFFSET_X_MM`) and warns when
  a title is still outside the title block.
- With large links showing, reading a new plan viewport's size takes 20-60 s,
  so one sheet can go past the bridge's time limit. The script hides the
  links while it works. Don't read the plan's viewport after the links are
  shown again in the same call: that one read cost 24 s in testing.
- Plan viewports carry their level in the **Z** of `GetBoxCenter()`. Keep
  that Z when moving them, and compare only X/Y when checking a position.
- Don't position plans with `Viewport.GetProjectionToSheetTransform()`: in
  testing it gave points far from the viewport and moved the plan off the
  sheet. Centre the viewport box instead.
- Changing a title block type replaces its revision schedule graphics:
  the bridge counts them as deletes and Revit asks the user to Allow.
- After Revit restarts, the views aren't cached: reading a viewport's box
  regenerates its view with the links. Check or change about 4 sheets per
  call, not all at once.
- A plan view can be on only one sheet.
- Revit adds a revision schedule with some title blocks – expected.

## Not covered yet

- Several views per sheet, sections, 3D, schedules.

## Tested with

- Revit 2026, masked MEP test model: 4 sheets from a list with a fixed
  title block (A1 size and switches copied from a reference sheet), legends
  placed top-right; with the size-based default, a 597 mm view → A1
  (`TB 4x2`) and a 765 mm uncropped view → A0 option (`TB 6x3`); title
  lines fitted to the text and labels inside the sheet. Cropping to grids + 2 m
  brought the wide views from 765 to 621 mm.
- Same model with 5 large links loaded, no plans on sheets before: 4 complete
  sheets in one call, 3-12 s each, with links hidden while placing. Without
  that, a single sheet took 62 s and timed out. The plan's box was 621 x 193
  mm with links hidden and with links shown.
- Before links were hidden, same model with 5 large links loaded: 16 sheets (2 disciplines × 8
  levels) from a confirmed default list – `place` one per call (15–55 s
  each), `position` and `titles` for all 16 in about 0 s each; legends
  with `No Title`. All 16 plans are 615 mm wide (crop) and sit on A1; the
  heating views' boxes are 643 mm because a linked model draws 28 mm past
  the crop, which first sent them to A0 until the size check used the crop.
