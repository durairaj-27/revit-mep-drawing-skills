# Contributing

## Skill checklist

- [ ] Folder name is kebab-case and matches `name:` in the front matter.
- [ ] `description:` states what the skill does **and** when to use it.
- [ ] Instructions say which Revit versions were tested.
- [ ] Scripts read first and change second (query → dry run → modify).
- [ ] Every model change is one named transaction.
- [ ] No hard-coded element IDs, file paths, project names or client names.
- [ ] Family, type, parameter and view-template names that vary by office or
      project are inputs, not constants.

## No project data (public repo)

Never commit:

- Revit files (`.rvt`, `.rfa`, `.rte`, `.rft`) or exports (`.pdf`, `.dwg`, `.ifc`)
- Model or server paths, project numbers, client or building names
- Real sheet lists, drawing numbers or people's names/initials
- Credentials, tokens or `.env` files

`.gitignore` blocks the common file types, but you still have to check the
text of a skill yourself before committing.

## Commit style

Short imperative subject, e.g. `Add sheet-setup skill` or
`Fix tag offset in duct-tagging script`.
