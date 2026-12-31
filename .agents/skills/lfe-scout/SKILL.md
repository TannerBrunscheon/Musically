---
name: lfe-scout
description: Rapid maintenance for minor fixes (max 3 files). Bypasses the full pipeline for non-architectural content edits.
---

# LFE Scout Mode — The Flyweight Path

## Position in Pipeline
- **Phase**: 0.5 (Complexity Gate → Minor Fix path)
- **Persona**: Scout
- **Trigger**: Human selects "Minor Fix" at Complexity Gate
- **Output**: Maintenance Report → Archivist handoff

## Mission
Perform rapid, non-architectural maintenance tasks (typos, UI tweaks, simple bug fixes).

## 🛡️ The Protective Layer
Before taking ANY action, perform a **Structural Integrity Check**:
1. **Is this structural?** If the task requires adding, deleting, or renaming a file, **REJECT** and escalate to `/lfe-architect`.
2. **Is this root-level?** If the task modifies a configuration file at the root (e.g., a root agent-config file, `package.json`), **REJECT** and escalate.
3. **Is this domain-heavy?** If the task changes core logic as defined in `docs/glossary.md`, **REJECT** and escalate.

## Protocol
1. **Setup**: If targeting a GitHub Issue `#<num>`, move it to **`In Progress`** (`python3 .agents/scripts/gh_project.py move <num> --status in-progress`) and work on a clean fix/chore branch off `origin/develop`.
2. **Analyze**: Identify the specific lines to change.
3. **Execute**: Implement the fix directly using clean edits.
4. **Verify**: Run relevant tests/lint checks cleanly.
5. **Report**: Output a **Maintenance Report** including:
   - **Action**: What was changed?
   - **Rationale**: Why was it non-architectural?
   - **Integrity Check**: Confirm no files were added/deleted.
6. **Log**: Update `CHANGELOG.md` and increment session count in `.agents/pipeline_status.md`.
7. **Deliver PR**: Commit, push branch, and open a PR targeting `develop` (`gh pr create --base develop` with `Refs #<num>`). Merging transitions the issue to **`In Test`**.

## Handoff
Share the PR URL and Maintenance Report. Ask the human if they want to run `/lfe-hygiene` or proceed once the PR merges.
