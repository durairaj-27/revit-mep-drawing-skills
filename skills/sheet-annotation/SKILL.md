---
name: sheet-annotation
description: Tags pipes, risers, plumbing fixtures and mechanical equipment in Revit MEP plan views the way a drafter would. Pipe tags `<System>-ø<OD>` go once per size zone, close to the size change; parallel pipes share one stack in a fixed system order. Riser, fixture and meter tags are lined up in tidy columns per bathroom or shaft, and radiators get a centred tag with a straight leader. Every run is checked on an exported image. Use when asked to tag pipes, annotate heating, domestic water or sewage plans, add riser or fixture tags, tag radiators, or tidy up existing tags.
---

# Sheet annotation

Puts the tags on a plumbing or heating plan so it reads like a hand-drawn
drawing: one label per size, close to where the size changes; parallel pipes
labelled together; no text on text, on pipes or on grid bubbles; leaders
that never cross.

Step 3 of the drawing workflow: **plan views (`plumbing-plan-views`) →
sheets (`sheets-from-list`) → annotation**. Tag the views once they are on
their sheets: crop and scale are then final, so tags are placed inside the
sheet's view and checked as they will print.

## Requirements

- Revit with the model open, and an MCP bridge that runs C# inside Revit
  (e.g. `send_code_to_revit` with `query` / `modify` modes, dry run and
  plans). Each script is the body of an `Execute` method with `document` in
  scope that returns a report string.
- The tag families are loaded in the model (pipe, plumbing fixture and
  mechanical equipment tags). The script inputs name them; the names in the
  scripts are examples.
- For the image check: the bridge can export images, and the agent can crop
  and read a PNG (e.g. with Pillow, or System.Drawing in PowerShell).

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
| [scripts/check_link_clashes.cs](scripts/check_link_clashes.cs) | After models are linked: lists tags whose text sits on a linked wall, column, door, window or stair; optionally deletes the clashing pipe tags (with their stack) for re-tagging | only with `DELETE_PIPE_TAGS = true` |
| [scripts/grid_filters_for_links.cs](scripts/grid_filters_for_links.cs) | Two view filters: the linked models' grids off, the model's own grids halftone | adds 2 filters to the view template |
| [scripts/check_tags_image.cs](scripts/check_tags_image.cs) | Exports the view to PNG for the visual check | no (export only) |

## Rules

### Pipe tags (`tag_pipes.cs`)
- **Size zone**: connected pipes of one system and one size, through
  fittings and accessories. Each zone gets **one** tag. Zones shorter than
  `MIN_ZONE_MM` are skipped.
- **Every branch is tagged**: a branch that leaves a tee in the same size is a
  zone of its own from `BRANCH_MIN_MM` (0 = tag size changes only).
- **Main pipes** (`MAIN_FROM_MM` and larger) get a tag only where a full
  supply/return stack fits; the others are skipped and listed in the report.
- **Size change**: a reducer, or a smaller branch leaving a tee (that is a
  change for the branch, not for the main that runs on).
- **Position**: on the new size, `NEAR_CHANGE_MM` from the change, tried in
  order (300, 200, 400, 150, 450, 100, 500 mm). Only when no spot in that
  band is free does the tag move further along the pipe; the report lists
  every tag further than 500 mm. A stack further along beats two lone tags at
  the change.
- **Stacks**: pipes of other systems running parallel within `PAIR_MM` share
  one stack (at most `MAX_STACK` lines), each line with its own leader. Rows
  read top-down in `SYSTEM_ORDER` (e.g. VF above VR, BK–BV–BC) **always**.
  Positions that keep that order are tried everywhere before any other order.
- **Pipes running up/down the sheet**: text beside the pipe it names, straight
  level leaders. Never past the pipe end: that leader starts at the joint and
  runs over the main (`PAST_ENDS = true` allows it as a last resort).
- **Pipes running across**: rows above or below. The leader of the row nearest
  the pipes is the one nearest the text, so leaders never cross whatever the
  order of the pipes.
- **Leaders stay readable**: a leader does not run along a pipe (it cannot be
  told from it), and each leader starts on the pipe piece it names, not past
  its end (Revit then pulls it slanted). Both rules give way only when the
  section would otherwise get no tag, so check those spots on the image.
- **Repeated labels**: a stack can repeat the label of a section that is
  already tagged elsewhere, to name every pipe beside the new one.
- **Free space**: no text on other text, tags, equipment, fixtures,
  accessories, risers, grid bubbles or pipes; no leader through text or
  across another leader. If a
  zone has no free spot, a retry pass allows longer leaders, more positions
  and shorter host pipes.

### Riser, fixture and equipment tags (`tag_risers_fixtures.cs`)
- **Risers**: one tag per riser position and system; risers of different
  systems within `STACK_MM` share one stack, supply above return. The order
  is swapped only where the leaders would cross or no free spot is left (e.g.
  return standing above supply on the plan); the image check shows which.
- **Riser size**: the tag goes on the pipe piece this plan's cut plane cuts,
  because a riser can change size between floors.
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

### Linked models (architecture, structure)
- All placing scripts read the linked models visible in the view (`AVOID_LINKS`,
  `LINK_CATEGORIES`). Walls count as their two face lines; columns, doors,
  windows and stairs as boxes. Only elements the view's cut plane cuts and
  the crop region shows count. Leaders may cross walls, as on a hand-drawn
  plan.
- Riser, fixture and equipment tags accept a wall under the text before a
  real clash. Pipe tags try to stay off linked elements first;
  if it would push the tag away from its size change, the text may cross a
  wall or door swing (`TEXT_OVER_LINKS`, set it to false to forbid). **Columns stay
  tight against the shaft**, as on a hand-drawn plan: in
  `align_tag_columns.cs` a linked wall under the text is only a small cost
  (`LINK_COST`). A column moves out at most `ELBOW_EXTRA_MM` (6 mm) and
  `SHIFT_ROWS` (2 rows); text over a wall is accepted, but text on text
  never is (`TEXT_COST`). Do not widen the search to dodge walls: it gives
  long leaders and columns far from their shaft.
- Every report starts with a "linked models:" line that names the links and
  says how many walls and other elements were used. "none visible" means
  there were no links, they are unloaded, or they are hidden in the view.

## Steps

1. **Connect**: pick the Revit instance. Pass the model path as
   `expectedDocumentPath` on every call.
2. **Ask** for views, tag families and system order (defaults after 60 s).
3. **Inspect**: count pipes, risers, fixtures, equipment and existing tags per
   view (query mode), and report the counts.
4. **Fill** the script INPUTS: `VIEW_NAME`, tag names, `SYSTEM_ORDER`. Set
   `MAX_TAGS` high (e.g. 200) when you dry-run first; otherwise keep it at
   44 so one call stays under the 50-change limit.
5. **Replace existing tags** (only if the user wants it): `REPLACE_TAGS =
   true` in `tag_pipes.cs` deletes this tag type's tags in the view, also ones
   moved by hand, and places new ones in one undo step. Deletes need the
   user's approval in Revit.
6. **Dry run** and tell the user what it would do: tags added and deleted,
   stacks, tags further than 500 mm, "check by eye" lines.
7. **Apply** with the `planId` and a new request id; quote the bridge's
   change counts and the undo name.
8. **Check the image**: run `check_tags_image.cs` (mode modify, no
   transaction), crop the PNG into tiles and read each one. Look for text on
   text, leaders through text, crossing leaders, text on grid bubbles, tags
   outside the building, branches or radiators without a tag, and stacks out
   of order. Fix the inputs and run again if needed.
9. **Columns**: for riser, fixture and equipment tags run
   `align_tag_columns.cs` (dry run, apply), then check the image again.
10. **Save** only when the user asks.

## Adapting tags to linked models

MEP plans are often tagged before the architecture and structure models
are linked, or the links change later. With the links loaded and visible in
the view, adapt the tags in each view:

1. **Grids**: `grid_filters_for_links.cs` hides the linked grids (duplicate
   bubbles) and makes the model's own grids halftone. Tell the user it
   changes the view template, so every view of that template gets it.
2. **Find clashes**: `check_link_clashes.cs` in query mode. Report the
   links found, then the tags whose text is on linked elements, split into
   pipe tags and riser/fixture/equipment tags.
3. **Screenshot before**: `check_tags_image.cs`, then crop and read the
   tiles. The links now show in the image. Note text on walls, door swings
   and columns that the script did not list (e.g. linked categories that
   are not in `LINK_CATEGORIES`).
4. **Pipe tags**: run `check_link_clashes.cs` again with
   `DELETE_PIPE_TAGS = true` (mode modify; the user approves the delete in
   Revit). It deletes only the clashing pipe tags and the other rows of
   their stacks. Then run `tag_pipes.cs`: it tags those size zones again
   clear of the links and leaves every other tag as it is.
5. **Align**: `align_tag_columns.cs` puts the riser, fixture and
   equipment tags back into tight columns beside their shaft. They are
   nudged off walls where a nearby spot is free, but not pushed far away.
   Text on text: never.
6. **Screenshot after**: `check_tags_image.cs` again. Compare with the
   first image and report what moved and what still needs a look.

## Calibration (once per tag family)

Measure on an exported image, not on the tag bounding box: Revit's bounding
box for tags is wrong, and Revit **centres** the text on the tag head.
- `CHAR_MM`, `TEXT_H_MM`: text width per character and height in paper mm.
  Measure a tag's text in pixels against two gridlines whose distance you
  know.
- `ATTACH_DY_MM`: Revit attaches the leader slightly above the tag head; the
  head is set this much lower so shoulders are level (0.51 mm in testing for
  the pipe tag). It differs per tag family: `ATTACH_DY_FIXTURE_MM` is the
  value for fixture and equipment tags (0 in testing). Zoom in on one tag of
  each family: a shoulder that slopes beside the text means a wrong value.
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
  Tagging a full basement plan takes 1–10 s.
- With large models linked, every redraw of the view can take 20 s or more.
  The tagging scripts therefore take the view template off and hides the links
  while they work, and put both back at the end. Do the same in any small
  extra edit, and switch the links only once per call.
- The first call on a plan with links visible costs about 20 s extra, so
  handle **one plan per call**: two plans in one call passed the time limit.
- Reading an element's outline in a view right after a change also redraws.
  Read all outlines first, then create or move the tags.
- Do not copy tags to save time: the bridge can refuse it, because copying
  also deletes helper elements that were not in the approved plan.
- Revit can list pipes of other floors for a plan view, seen right after a
  dry run was undone (77 pipes became 214). The tagging scripts keep only
  pipes inside the view range. Without that filter the apply is refused with
  PLAN_MISMATCH. `align_tag_columns.cs` has the same filter and reports how
  many elements it ignored.
- If columns of the same room type come out differently right after tagging,
  run `align_tag_columns.cs` once more: it only moves tags.
- Reading `TagText` right after creating each tag redraws the model every
  time: create all tags first, regenerate once, then read the texts.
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
  - heating basement with linked models: 84 pipe tags in 42 pairs, VF above
    VR, every branch tagged, one main size skipped, no text on text in the
    image. Most were placed by an earlier version, the last pairs by hand-
    written calls; the final rules were only calculated read-only (same
    sections, 84 tags, 2 of them unpaired);
  - domestic water basement with linked models: 38 pipe tags placed by the
    script in 3 s. The image showed leaders on top of pipes and slanted
    leaders, which led to the leader rules above. Their layout was calculated
    read-only and 17 tags were moved and 5 added to match by a hand-written
    call. The final script then replaced all of them in one step (2 s): 40
    tags in 15 stacks, straight leaders, no text on text, all stacks
    BK–BV–BC. Three short pieces have no tag (no free space);
  - upper-floor domestic water: 18 riser, 40 fixture and 6 meter tags lined
    up in 18 columns over 9 clusters. A later run with linked models placed 40
    fixture and 6 meter tags (3 of the meters in a second call, because the
    first ran out of time; the script now reads all outlines first) and
    lined them up in 18 columns, no text on text. Their shoulders sloped
    0.5 mm because the pipe tag's offset was used; a hand-written call
    levelled all 46;
  - heating: 39 radiator tags, centred with straight leaders;
  - upper-floor heating with linked models: 72 riser tags in 36 pairs and 36
    radiator tags in 2 to 9 s. One overlap in the first image led to the
    wider search; 4 tags were then moved, no text on text. 7 pairs have
    return above supply.
  - after the last changes the scripts were compiled against the Revit API;
    `tag_pipes.cs` ran for real in its final form. So did the fixture and
    meter part of `tag_risers_fixtures.cs`: on the upper-floor domestic water
    plan it placed 40 fixture and 6 meter tags in one call (5 s).
    `align_tag_columns.cs` then made 18 columns with level shoulders, but
    placed some columns differently in equal bathrooms. A second run, with
    the view range filter added, moved 12 tags and made them equal; no text
    on text. That run ignored 0 elements, so the filter is a precaution and
    the cause of the first result is not proven.
- Same model with an architecture model linked (walls, doors,
  windows, stairs, plus nested bathroom and kitchen pods; 317 walls and 94
  other elements in the upper-floor view):
  - 31 of 64 riser/fixture/meter tags had text on a linked element;
  - after aligning: 18 tight columns, no text on text, 15 columns partly
    over walls (accepted, as on a hand-drawn plan);
  - the grid filters left one halftone bubble per grid, linked grids off.
