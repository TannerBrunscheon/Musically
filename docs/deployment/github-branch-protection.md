# GitHub Branching & Branch Protection Walkthrough

> **Repository:** `TannerBrunscheon/Musically`  
> **Default Branch:** `develop` (Integration / Railway `test`)  
> **Production Branch:** `main` (Releases / Railway `production`)

---

## 1. Branching Workflow

```text
feature/<slug>  ──(PR)──▶  develop (Railway test)  ──(PR)──▶  main (Railway production)
```

* **`develop`** is the **default/base branch** on GitHub. All feature branches branch off `develop` and open PRs back into `develop` (referencing the GitHub Issue with `Refs #<issue>` so `.github/workflows/issue-lifecycle.yml` marks it `status:in-test`).
* **`main`** receives releases only via Pull Requests from `develop` (closing shipped issues via `Closes #<issue>` / `.github/workflows/issue-lifecycle.yml`).

---

## 2. Active Repository Rulesets Configured on GitHub

Just like `TeeTimeTally` uses GitHub **Repository Rulesets**, `TannerBrunscheon/Musically` is configured with two rulesets:

| Ruleset Name | Target | Rules Enforced | Solo-Developer Note |
| :--- | :--- | :--- | :--- |
| **`Develop`** | `~DEFAULT_BRANCH` (`develop`) | Prevent branch deletion; block force-pushes (`non_fast_forward`). | Allows direct commits during early solo work or PR merges into `develop` without blocking on a second reviewer. |
| **`Main`** | `refs/heads/main` (`main`) | Prevent branch deletion; block force-pushes (`non_fast_forward`); **require Pull Request before merging**. | `required_approving_review_count` is set to `0` so you can merge your own reviewed PRs (`develop` -> `main`) without needing another GitHub user to approve. |

> **Why Rulesets instead of Classic Branch Protection?** GitHub Rulesets support dynamic `~DEFAULT_BRANCH` matching, cleaner status-check management, and match the exact setup in `TannerBrunscheon/TeeTimeTally`.

---

## 3. Walkthrough: Inspecting or Customizing Rules in GitHub UI

Follow these steps if you want to review the rulesets, require CI checks, or tighten rules later:

1. Open **`https://github.com/TannerBrunscheon/Musically/settings/rules`**.
2. Click **`Main`** (or **`Develop`**) under **Rulesets**.
3. **Recommended Upgrade After Milestone 1 (`Card 002`) — Require Status Checks:**
   * Scroll to **Branch protections** -> check **Require status checks to pass**.
   * Click **+ Add checks** and add the CI jobs from `.github/workflows/build.yml`:
     * `validate-config`
     * `dotnet`
     * `web`
   * *(Note: Only add `dotnet` and `web` as required checks once `Musically.sln` and `Musically.Web/package.json` exist on `main`, or keep `validate-config` required during docs-only PRs, because GitHub leaves skipped jobs pending if required before they run.)*
4. **Optional — Require Linear History / Squash Merges:**
   * Check **Require linear history** if you prefer clean squash/rebase merges on `main`.
5. **Optional — Bypass List:**
   * Currently `bypass_actors` is empty (consistent with `TeeTimeTally`), meaning even repository admins follow the PR rule on `main`. You can add **Repository admin** under **Bypass list** at any time if you need emergency hotfix push access.
6. Click **Save changes**.

---

## 4. Verifying Rulesets via GitHub CLI

```bash
gh api repos/TannerBrunscheon/Musically/rulesets --jq '.[] | {id, name, enforcement}'
```
