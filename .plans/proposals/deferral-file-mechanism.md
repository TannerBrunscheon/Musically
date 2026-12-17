# Proposal — Deferral-file mechanism (apply-ready patches)

> **Owner:** Architect (drafted) · **Applies to:** `.agents/skills/**` — outside the Architect write lane, so the Brain applies these.
> **Already applied in-lane:** `.docs/protocol/COORDINATION_FILES.md` (registry row for `deferrals.md`, cleanup-tier keep rule, and the `### deferrals.md` policy section) and `.plans/deferrals.md` (seeded with Slice 2 items).

Policy being mechanized: **no standalone deferral cards unless structural (Brain-approved)**. Whoever surfaces a deferral appends to `.plans/deferrals.md`; the Architect (orchestrator) reads it at each slice start and triages into the current slice or the trailing Deferral Sweep slice.

---

## 1. `.agents/skills/lfe-builder/SKILL.md` — add a "Deferral Recording" section

Insert after the implementation/verification section:

```markdown
## Deferral Recording (append-only)
If you leave a known non-blocking finding unfixed (rather than cleaning it up in-slice), append it to `.plans/deferrals.md` under a `## Slice N` heading:

`- [ ] <item> — <file refs> — surfaced by Builder (<ISO-8601>) — reason: <why deferred>`

Flag structural changes with `structural: yes` — those are the ONLY cases eligible to become a separate GitHub issue, and only with Brain approval. Everything else stays in `deferrals.md` and rolls into the trailing Deferral Sweep slice of the same issue. Never drop a finding silently.
```

---

## 2. `.agents/skills/lfe-inspector/SKILL.md` — add a "Deferral sync" step

Insert after the step that aggregates/writes `critique.md`:

```markdown
### Deferral sync
After writing `critique.md`, copy every non-blocking advisory/deferred finding into `.plans/deferrals.md` (append-only, `## Slice N` section, file refs, `surfaced by Inspector (<ISO-8601>)`). Deferrals must never live only in PR prose or an Inspector report — the running file is the single source the Architect triages. Do not create new GitHub issues for non-structural deferrals.
```

---

## 3. `.agents/skills/lfe-archivist/SKILL.md` — replace the follow-up instruction

Replace `7. **Archivist Follow-ups:** Create deferred follow-up items with \`create --status todo\` so nothing stays orphaned in prose.` (in the Pipeline Binding Points of `lfe-github-project`) — and any analogous line in `lfe-archivist` — with:

```markdown
7. **Deferrals:** never create a standalone deferral issue. Non-blocking findings live in `.plans/deferrals.md` (append if a prior slice missed one) and are resolved by the trailing **Deferral Sweep** slice of the same issue. Create a new GitHub issue ONLY for a `structural` item the Brain approves as its own card. Keep `deferrals.md` across Partial Cleanups (deleted at Full Cleanup); the PR body may carry a one-line pointer to `.plans/deferrals.md` instead of a full Deferred list.
```

---

## 4. `.agents/skills/lfe-architect/SKILL.md` — add "Deferral Triage (orchestrator pickup)"

Insert as a step near Step 1 (Issue Status & Branch Prep):

```markdown
### Deferral Triage (orchestrator pickup)
At each slice start, read `.plans/deferrals.md`. Triage every item:
(a) cheap + in-slice → fold into the current `active_plan.md`;
(b) otherwise → append to the trailing **Slice 5: Deferral Sweep** checklist in `.plans/03_slices.md` and re-run `python3 .agents/scripts/gh_project.py sync-slices --parent <num>`;
(c) `structural` → propose a separate issue to the Brain (the only path to a new card).
The issue may not close until every checkbox in the running deferral checklist is checked.
```

---

## After applying
Restart/reload Kilo. Slice 3 planning (currently awaiting approval) proceeds unchanged; Slice 5 of `#123` will consume `.plans/deferrals.md` when it runs.
