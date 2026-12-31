# Revit MEP Drawing Skills

Reusable **agent skills** for producing MEP drawings from Autodesk Revit models:
sheets, plan views, view templates, tags, legends, title blocks, schedules and
PDF-ready sheet sets for HVAC (ventilation, heating), plumbing and sanitary
disciplines.

Each skill follows the open [Agent Skills](https://agentskills.io) format: a
folder with a `SKILL.md` (YAML front matter + instructions) and optional
scripts or reference files. Any agent that understands the format can use
them: Claude Code, Claude apps, or other SKILL.md-compatible agents.

The skills drive Revit through an MCP bridge that can run **C#** against the
Revit API inside Revit (e.g. `send_code_to_revit` with `query` / `modify`
modes and dry run).

## Skills

| Skill | What it does |
|---|---|
| [plumbing-plan-views](skills/plumbing-plan-views/SKILL.md) | Sewage, Drainage, Domestic Water, Heating and combined VVS plan views plus a working view on every level, with templates, view types and browser folders |
| [sheets-from-list](skills/sheets-from-list/SKILL.md) | Sheets from a user's list (text or Excel), one plan per sheet matched by name, legend top-right, title block and size from existing sheets |
| [sheet-annotation](skills/sheet-annotation/SKILL.md) | Pipe tags `<System>-ø<OD>` once per size zone, 100–500 mm from the size change; stacked labels for parallel pipes in a fixed system order, level shoulders, no clashes, image self-check; riser, fixture and equipment (radiator, meter) tags, lined up in columns per bathroom or shaft |

## Workflow

Run the skills step by step, in this order:

1. **Plan views**: `plumbing-plan-views` creates and crops the plans.
2. **Sheets**: `sheets-from-list` puts the plans on sheets.
3. **Annotation**: `sheet-annotation` tags the plans on the sheets.

Check the result of each step before starting the next.

## Repository layout

```
skills/
  _template/            # copy this to start a new skill
    SKILL.md
  <skill-name>/
    SKILL.md            # required: front matter + instructions
    scripts/            # optional: Revit API C# the skill runs
    reference/          # optional: naming rules, standards, examples
```

## Using the skills

### Claude Code
Copy (or symlink) a skill folder into one of:

- `~/.claude/skills/<skill-name>/` – available in every project
- `<project>/.claude/skills/<skill-name>/` – available in one project

```powershell
git clone https://github.com/durairaj-27/revit-mep-drawing-skills.git
Copy-Item -Recurse revit-mep-drawing-skills\skills\<skill-name> $HOME\.claude\skills\
```

### Other agents
Point the agent at the `skills/` folder, or paste the `SKILL.md` content into
its instructions. Scripts are plain Revit API C# (the body of an
`Execute` method with `document` in scope) and are not tied to one agent.

## Writing a skill

1. Copy `skills/_template` to `skills/<kebab-case-name>`.
2. Fill in `name` and `description` in the front matter. The description is
   what an agent uses to decide when to load the skill, so say *what* it does
   and *when* to use it.
3. Keep `SKILL.md` focused (under ~500 lines); move long material into
   `reference/` and link to it.
4. Make scripts safe to re-run: dry-run first, one transaction per change,
   no hard-coded element IDs.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the rules.

## Public repository – no project data

This repository is **public**. Do not commit client or project data: no
`.rvt`/`.rfa` files, model paths, project or client names, sheet lists,
drawing numbers, people's names or internal server paths. Skills must be
generic; put project-specific values in parameters or a local config file
that is git-ignored.

## License

[MIT](LICENSE)
