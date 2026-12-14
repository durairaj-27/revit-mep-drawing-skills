---
name: sheet-annotation
description: Tags pipes, risers, plumbing fixtures and mechanical equipment in Revit MEP plan views the way a drafter would. Pipe tags `<System>-ø<OD>` go once per size zone, close to the size change; parallel pipes share one stack in a fixed system order. Riser, fixture and meter tags are lined up in tidy columns per bathroom or shaft, and radiators get a centred tag with a straight leader. Every run is checked on an exported image. Use when asked to tag pipes, annotate heating, domestic water or sewage plans, add riser or fixture tags, tag radiators, or tidy up existing tags.
---

# Sheet annotation

Puts the tags on a plumbing or heating plan so it reads like a hand-drawn
drawing: one label per size, close to where the size changes; parallel pipes
labelled together; no text on text, on pipes or on grid bubbles; leaders
that never cross.

Works best after `plumbing-plan-views` (one discipline per view) and before
`sheets-from-list`.

## Requirements

- Revit with the model open, and an MCP bridge that runs C# inside Revit
  (e.g. `send_code_to_revit` with `query` / `modify` modes, dry run and
  plans). Each script is the body of an `Execute` method with `document` in
  scope that returns a report string.
- The tag families are loaded in the model (pipe, plumbing fixture and
  mechanical equipment tags). The script inputs name them; the names in the
  scripts are examples.
- For the image check: the bridge can export images, and the agent can crop
  and read a PNG (e.g. with Pillow).

## Ask the user

| Input | Default if no answer within 60 s (or "default") |
|---|---|
| Plan views to tag | the active view |
| Pipe tag family | the pipe tag used most in the model |
| Fixture tag family, equipment tag family | the inputs in the script; skip a category if its tag is not loaded |
| Stack order of systems (top row first) | `SYSTEM_ORDER` in the script (e.g. `VF, VR` for heating, `BK, BV, BC` for domestic water) |
| Replace existing tags in the view? | no: already tagged elements are skipped |

Show the defaults in one message. Use them if there is no answer within
**60 seconds** (where the client supports a timeout) or the user answers
"default", and say so in the report.

## Scripts

| Script | What it does | Changes the model |
|---|---|---|
| [scripts/tag_pipes.cs](scripts/tag_pipes.cs) | Tags horizontal pipes: one tag per size zone, near the size change, stacks for parallel pipes | adds tags |
| [scripts/tag_risers_fixtures.cs](scripts/tag_risers_fixtures.cs) | Tags risers (vertical pipes), plumbing fixtures and mechanical equipment | adds tags |
| [scripts/align_tag_columns.cs](scripts/align_tag_columns.cs) | Moves existing riser, fixture and equipment tags into columns per cluster | moves tags only |
| [scripts/check_tags_image.cs](scripts/check_tags_image.cs) | Exports the view to PNG for the visual check | no (export only) |

## Rules

### Pipe tags (`tag_pipes.cs`)
- **Size zone**: connected pipes of one system and one size, through
  fittings and accessories. Each zone gets **one** tag. A branch that keeps
  the size is not tagged again. Zones shorter than `MIN_ZONE_MM` are skipped.
- **Size change**: a reducer, or a smaller branch leaving a tee (that is a
  change for the branch, not for the main that runs on).
- **Position**: on the new size, `NEAR_CHANGE_MM` from the change, tried in
  order (300, 200, 400, 150, 450, 100, 500 mm). Only when no spot in that
  band is free does the tag move further along the pipe; the report lists
  every tag further than 500 mm.
- **Stacks**: pipes of other systems running parallel within `PAIR_MM` share
  one stack (at most `MAX_STACK` lines), each line with its own leader. Rows
  read top-down in `SYSTEM_ORDER` (e.g. VF above VR, BK–BV–BC) **always**.
  Positions that keep that order are tried everywhere before any other order.
- **Pipes running up/down the sheet**: text beside the pipes, straight level
  leaders; past the pipe ends the leader bends once into its row.
- **Pipes running across**: rows above or below. The leader of the row nearest
  the pipes is the one nearest the text, so leaders never cross whatever the
  order of the pipes.
- **Free space**: no text on other text, tags, equipment, fixtures,
  accessories, risers, grid bubbles or pipes; no leader through text. If a
  zone has no free spot, a retry pass allows longer leaders, more positions
  and shorter host pipes.

### Riser, fixture and equipment tags (`tag_risers_fixtures.cs`)
- **Risers**: one tag per riser position and system; risers of different
  systems within `STACK_MM` share one stack.
- **Fixtures**: one tag each (only families containing
  `FIXTURE_FAMILY_CONTAINS`), nearest free spot with a straight leader.
- **Mechanical equipment** (radiators, meters): text **centred above** the
  element with a short straight leader, below if above is taken; equipment
  taller than wide gets the text beside it. The attached leader ends at the
  element's **insertion point**, so the text is centred on that point plus
  `EQUIP_DX_MM` (measured once per tag family, see Calibration).
- No free spot: the tag goes where it clashes least and is listed as
  "check by eye".

### Columns (`align_tag_columns.cs`)
- Tags whose elements lie within `CLUSTER_MM` of each other (one bathroom, one
  shaft) form a cluster. Elements on the left of the cluster get a column on
  the left (text right-aligned), the rest a column on the right (text
  left-aligned).
- Rows are evenly spaced (`ROW_MM`) and follow the elements top-down; rows
  whose leaders would cross are swapped. Each leader is a slanted line from
  the element to an elbow, then a short level shoulder into the text.
- Run it after tagging, and again after adding tags to a view (e.g. meters),
  so the new tags join the columns.

## Steps

1. **Connect**: pick the Revit instance. Pass the model path as
   `expectedDocumentPath` on every call.
2. **Ask** for views, tag families and system order (defaults after 60 s).
3. **Inspect**: count pipes, risers, fixtures, equipment and existing tags per
   view (query mode), and report the counts.
4. **Fill** the script INPUTS: `VIEW_NAME`, tag names, `SYSTEM_ORDER`. Set
   `MAX_TAGS` high (e.g. 200) when you dry-run first; otherwise keep it at
   44 so one call stays under the 50-change limit.
5. **Replace existing tags** (only if the user wants it): put the delete
   before the script in the same call, e.g. delete every tag of the pipe tag
   family in that view. Then old and new tags are one undo step. Deletes need
   the user's approval in Revit.
6. **Dry run** and tell the user what it would do: tags added and deleted,
   stacks, tags further than 500 mm, "check by eye" lines.
7. **Apply** with the `planId` and a new request id; quote the bridge's
   change counts and the undo name.
8. **Check the image**: run `check_tags_image.cs` (mode modify, no
   transaction), crop the PNG into tiles and read each one. Look for text on
   text, leaders through text, crossing leaders, text on grid bubbles, and
   stacks out of order. Fix the inputs and run again if needed.
9. **Columns**: for riser, fixture and equipment tags run
   `align_tag_columns.cs` (dry run, apply), then check the image again.
10. **Save** only when the user asks.

## Calibration (once per tag family)

Measure on an exported image, not on the tag bounding box: Revit's bounding
box for tags is wrong, and Revit **centres** the text on the tag head.
- `CHAR_MM`, `TEXT_H_MM`: text width per character and height in paper mm.
  Measure a tag's text in pixels against two gridlines whose distance you
  know.
- `ATTACH_DY_MM`: Revit attaches the leader slightly above the tag head; the
  head is set this much lower so shoulders are level (0.51 mm in testing).
- `EQUIP_DX_MM`: how far left of the leader point the equipment tag head
  must sit for a vertical leader. Read it from one tag placed by hand with a
  straight leader (−0.19 mm in testing).

## Pitfalls

- More than 50 changes in one call need a dry run first; apply with the
  returned `planId`, the same code, and a **new** request id. Plans expire
  after 30 minutes: dry-run again if the user comes back later.
- Deletes show an Allow/Deny box in Revit. If nobody answers within about 2
  minutes the bridge reports "no answer" and nothing is done: ask the user
  before sending again.
- A call that runs longer than about 60 s reports "still running" and its
  result is lost. Check the Revit status, then resend with a new request id.
  Tagging a full basement plan takes 10–15 s.
- Query mode undoes every change, so a probe that sets a property (e.g. to
  read a free leader end) fails there. Use a dry run instead.
- A `foreach (var c in list.OrderBy(c => …))` lambda that reuses the loop
  variable's name does not compile in the bridge: give the lambda parameter
  another name.
- Attached leaders end where Revit decides (equipment: the insertion point,
  which can be at the front face, not the centre). Centre text on that point,
  not on the bounding box.
- Two tag families can draw text at slightly different heights from the head,
  so mixed columns (fixture and pipe tags) can show uneven gaps of about 0.1 mm.

## Not covered yet

- Pipe accessory tags (valves).
- Sections, 3D views and drainage slopes / flow arrows.
- Choosing the tag family per system automatically.

## Tested with

- Revit 2026, masked MEP test model, 1:100 plans:
  - heating basement: 82 pipe tags in 41 stacks, every stack VF above VR,
    35 of 39 hosts within 500 mm of the size change, no clashes in the image;
  - domestic water basement: 39 pipe tags in 14 stacks, all BK–BV–BC,
    10 of 12 hosts within 500 mm;
  - upper-floor domestic water: 18 riser, 40 fixture and 6 meter tags lined
    up in 18 columns over 9 clusters;
  - heating: 39 radiator tags, centred with straight leaders.
