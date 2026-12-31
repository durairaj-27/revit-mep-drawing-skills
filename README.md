# Revit MEP Drawing Skills

Skills that let an AI agent set up plumbing and heating drawings in Autodesk
Revit: it creates the plan views, puts them on sheets and tags the pipes. You
review each step before the next one starts.

```mermaid
flowchart LR
    A[Revit model] --> B[1. Plan views] --> C[2. Sheets] --> D[3. Tags] --> E[Drawings to review]
```

## The skills

| Step | Skill | What you get |
|---|---|---|
| 1 | [plumbing-plan-views](skills/plumbing-plan-views/SKILL.md) | Sewage, drainage, domestic water, heating and combined plans for every level, cropped and with the right view template |
| 2 | [sheets-from-list](skills/sheets-from-list/SKILL.md) | A sheet for each line in your sheet list, with title block, plan and legend in place |
| 3 | [sheet-annotation](skills/sheet-annotation/SKILL.md) | Pipe, riser, fixture and equipment tags, placed to avoid overlapping text |

Run them in this order. Each skill works on what the previous one made.

## What you need

- **Autodesk Revit.** The skills are tested with Revit 2026.
- **An AI agent that reads skills**, such as Claude Code. The skills use the
  open [Agent Skills](https://agentskills.io) format.
- **A Revit MCP server that can run C# code** in the open model, with a
  preview (dry run) mode. It is not included here.
- **View templates, legends, title blocks and tag families** in your model.
  Each skill lists the names it looks for, and you can change them.

## Install

For Claude Code on Windows, run these in PowerShell:

```powershell
git clone https://github.com/durairaj-27/revit-mep-drawing-skills.git
cd revit-mep-drawing-skills
New-Item -ItemType Directory -Force $HOME\.claude\skills
Copy-Item -Recurse -Force skills\plumbing-plan-views, skills\sheets-from-list, skills\sheet-annotation $HOME\.claude\skills\
```

Then start a new Claude Code session. For other agents, point them at the
`skills/` folder.

## Use

Open a **copy** of your model in Revit, then ask in your own words:

1. *"Create the plumbing plan views for all levels."*
2. *"Create sheets from this list"*, then paste your sheet numbers and names.
3. *"Tag the pipes on the heating plan for level 1."*

The agent asks for what it needs, such as your initials or the sheet list.
It then shows you what will change before it changes the model. It saves the
model only when you ask.

## Good to know

- Large linked models make some steps slower, so the agent may work through a
  long sheet list a few sheets at a time.
- Always check the drawings yourself before you issue them.
- Not covered yet: ventilation, valve tags, sections, 3D views and schedules.

## Contributing

Copy [`skills/_template`](skills/_template/SKILL.md) to start a new skill, and
read [CONTRIBUTING.md](CONTRIBUTING.md) first. This repository is public, so
never add Revit files, project or client names, drawing numbers or people's
names.

## License

[MIT](LICENSE)
