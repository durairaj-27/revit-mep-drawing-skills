---
name: sheets-from-list
description: Creates Revit sheets from a sheet list the user gives (text or Excel – sheet number and name), places one plan view per sheet by matching the sheet name to a discipline view, and puts the discipline legend in the top-right corner. Title block, sheet size and viewport types follow the project's existing sheets. Use when asked to create sheets, set up drawing sheets from a list, or place views and legends on sheets.
---

# Sheets from a list

Creates only the sheets the user lists – views that don't need a sheet are
left alone. One plan view per sheet, plus its legend.

Works best after the `plumbing-plan-views` skill, whose views
(`SV_<level>_<Discipline>`) and templates (`SV_<nn>_Plan_*`) it matches.

## Requirements

- Revit with the model open, and an MCP bridge that runs C# inside Revit
  (e.g. `send_code_to_revit` with `query` / `modify` modes and dry run).
  The script is the body of an `Execute` method with `document` in scope
  that returns a string.

## Ask the user

| Input | Default if no answer within 60 s (or "default") |
|---|---|
| **Sheet list** – number + name, optional view and legend, as text or an Excel file | **none – required. Stop and say so.** |
| Title block (`Family : Type`) | the one on most existing sheets |
| Reference sheet for size / title block switches | an existing sheet with that title block that holds a discipline plan |

Ask in one message and show the defaults. If no answer comes within
**60 seconds** (where the client supports a timeout) or the user answers
"default", use the defaults and say so in the report.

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
- Title block type: as above. Every **non-text instance parameter** of the
  reference sheet's title block (sheet width/height, north arrow and other
  yes/no switches) is copied to the new sheets, so they match the project.
- Viewport types: the type most used for plan views / legends on existing
  sheets (override with `VIEW_VP_TYPE` / `LEGEND_VP_TYPE`).
- Plan view: centred in the drawing area = title block minus `MARGIN_MM`
  around and `RIGHT_COLUMN_MM` at the right (legend / schedules / title
  text column).
- Legend: box left edge `LEGEND_FROM_RIGHT_MM` (200) from the title block's
  right edge, top `LEGEND_FROM_TOP_MM` (2) below its top edge.
- A sheet number that already exists is skipped, never overwritten.

## Steps

1. **Connect** – pick the Revit instance; pass the model path as
   `expectedDocumentPath` on every call.
2. **Ask** for the sheet list, title block and reference sheet (defaults
   after 60 s, except the sheet list).
3. **Fill** the INPUTS of [scripts/create_sheets.cs](scripts/create_sheets.cs).
4. **Dry run** – show the user, per sheet: view, legend, sheet size, and any
   SKIP / WARN lines.
5. **Apply** with the returned `planId`; quote the bridge's change counts.
6. **Verify** – the report gives sheet size, view box vs. drawing area, and
   legend per sheet. A view larger than the drawing area is reported, not
   moved or scaled.
7. **Save** only when the user asks.

## Pitfalls

- A new title block instance starts with the family's default size (often
  A3) – that's why the reference sheet's parameters are copied.
- Plan views without a crop region include elevation markers and other far
  annotation, so they can be much wider than the building. Crop the views
  (or turn on annotation crop) before placing them.
- A plan view can be on only one sheet.
- Revit adds a revision schedule with some title blocks – expected.

## Not covered yet

- Cropping views to the building before placing them.
- Picking the smallest title block size that fits (size-named families).
- Several views per sheet, sections, 3D, schedules.

## Tested with

- Revit 2026, masked MEP test model: 4 sheets from a list, A1 size and
  title block switches copied from a reference sheet, legends placed
  top-right; two wide uncropped views reported as not fitting.
