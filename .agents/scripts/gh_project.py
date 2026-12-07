#!/usr/bin/env python3
"""GitHub Project V2 (#1 - Musically) CLI helper for LFE sessions.

Synchronizes GitHub Issues, Project #1 Status columns (Todo, In Progress,
In Test, Done), status:* labels, and LFE .plans/03_slices.md slices cleanly.
Uses existing `gh` authentication (or PROJECT_PAT if exported).
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
from pathlib import Path
from typing import Any

DEFAULT_OWNER = os.environ.get("GH_PROJECT_OWNER", "TannerBrunscheon")
DEFAULT_NUMBER = int(os.environ.get("GH_PROJECT_NUMBER", "1"))
DEFAULT_REPO = os.environ.get("GH_REPO", "TannerBrunscheon/Musically")

STATUS_MAP: dict[str, tuple[str, str | None, str]] = {
    "todo": ("Todo", "status:todo", "Todo"),
    "in-progress": ("In Progress", "status:in-progress", "In progress"),
    "in_progress": ("In Progress", "status:in-progress", "In progress"),
    "in-test": ("In Test", "status:in-test", "In review"),
    "in_test": ("In Test", "status:in-test", "In review"),
    "done": ("Done", None, "Done"),
}

ALL_STATUS_LABELS = ("status:todo", "status:in-progress", "status:in-test")


def load_native_statuses(repo: str) -> dict[str, str]:
    owner, _, name = repo.partition("/")
    if not owner or not name:
        return {}
    query = """
    query($owner: String!, $name: String!) {
      repository(owner: $owner, name: $name) {
        planningStatuses(first: 20) {
          nodes { id name }
        }
      }
    }
    """
    try:
        data = graphql(query, {"owner": owner, "name": name})
    except RuntimeError:
        return {}
    nodes = (((data.get("repository") or {}).get("planningStatuses") or {}).get("nodes")) or []
    return {
        str(node["name"]).strip().lower(): str(node["id"])
        for node in nodes
        if node and node.get("name") and node.get("id")
    }


def set_native_issue_status(
    issue_node_id: str,
    native_statuses: dict[str, str],
    native_status_name: str,
) -> str | None:
    status_id = native_statuses.get(native_status_name.strip().lower())
    if not status_id or not issue_node_id:
        return None
    mut = """
    mutation($issueId: ID!, $statusId: ID!) {
      updateIssue(input: { id: $issueId, statusId: $statusId }) {
        issue { number status { name } }
      }
    }
    """
    data = graphql(mut, {"issueId": issue_node_id, "statusId": status_id})
    return (((data.get("updateIssue") or {}).get("issue") or {}).get("status") or {}).get("name")


def _gh_env() -> dict[str, str]:
    env = os.environ.copy()
    pat = env.get("PROJECT_PAT", "").strip()
    if pat:
        env["GH_TOKEN"] = pat
    return env


def run_gh(args: list[str], *, input_text: str | None = None) -> str:
    res = subprocess.run(
        ["gh", *args],
        input=input_text,
        capture_output=True,
        text=True,
        env=_gh_env(),
    )
    if res.returncode != 0:
        msg = res.stderr.strip() or res.stdout.strip() or f"gh {' '.join(args)} failed"
        raise RuntimeError(msg)
    return res.stdout


def graphql(query: str, variables: dict[str, Any]) -> dict[str, Any]:
    raw = run_gh(
        ["api", "graphql", "--input", "-"],
        input_text=json.dumps({"query": query, "variables": variables}),
    )
    payload = json.loads(raw)
    if payload.get("errors"):
        raise RuntimeError(f"GitHub GraphQL error: {payload['errors']}")
    return payload["data"]


def load_project_meta(owner: str, number: int) -> dict[str, Any]:
    query = """
    query($owner: String!, $number: Int!) {
      user(login: $owner) {
        projectV2(number: $number) {
          id
          title
          field(name: "Status") {
            ... on ProjectV2SingleSelectField {
              id
              options { id name }
            }
          }
        }
      }
    }
    """
    data = graphql(query, {"owner": owner, "number": number})
    project = (data.get("user") or {}).get("projectV2")
    if not project or not project.get("field"):
        raise RuntimeError(f"Project #{number} or Status field not found for '{owner}'.")
    options = {opt["name"]: opt["id"] for opt in project["field"]["options"]}
    return {
        "project_id": project["id"],
        "title": project["title"],
        "status_field_id": project["field"]["id"],
        "options": options,
    }


def list_board_items(owner: str, number: int) -> list[dict[str, Any]]:
    raw = run_gh(
        [
            "project",
            "item-list",
            str(number),
            "--owner",
            owner,
            "--limit",
            "100",
            "--format",
            "json",
        ]
    )
    data = json.loads(raw)
    return data.get("items", [])


def sync_issue_labels(repo: str, issue_num: int, target_label: str | None) -> None:
    cmd = ["issue", "edit", str(issue_num), "--repo", repo]
    if target_label:
        cmd.extend(["--add-label", target_label])
    for lbl in ALL_STATUS_LABELS:
        if lbl != target_label:
            cmd.extend(["--remove-label", lbl])
    subprocess.run(["gh", *cmd], capture_output=True, text=True, env=_gh_env(), check=False)


def move_issue_status(
    repo: str,
    owner: str,
    number: int,
    issue_num: int,
    status_key: str,
    *,
    native_statuses: dict[str, str] | None = None,
) -> dict[str, Any]:
    normalized = status_key.strip().lower()
    if normalized not in STATUS_MAP:
        raise RuntimeError(f"Unknown status '{status_key}'. Use: todo, in-progress, in-test, done.")

    col_name, label_name, native_name = STATUS_MAP[normalized]
    issue = json.loads(run_gh(["api", f"repos/{repo}/issues/{issue_num}"]))
    if "pull_request" in issue:
        raise RuntimeError(f"#{issue_num} is a Pull Request, not an Issue.")

    meta = load_project_meta(owner, number)
    option_id = meta["options"].get(col_name)
    if not option_id:
        raise RuntimeError(f"Column '{col_name}' does not exist in Project #{number}.")

    add_mut = """
    mutation($projectId: ID!, $contentId: ID!) {
      addProjectV2ItemById(input: { projectId: $projectId, contentId: $contentId }) {
        item { id }
      }
    }
    """
    added = graphql(add_mut, {"projectId": meta["project_id"], "contentId": issue["node_id"]})
    item_id = added["addProjectV2ItemById"]["item"]["id"]

    upd_mut = """
    mutation($projectId: ID!, $itemId: ID!, $fieldId: ID!, $optionId: String!) {
      updateProjectV2ItemFieldValue(input: {
        projectId: $projectId,
        itemId: $itemId,
        fieldId: $fieldId,
        value: { singleSelectOptionId: $optionId }
      }) {
        projectV2Item { id }
      }
    }
    """
    graphql(
        upd_mut,
        {
            "projectId": meta["project_id"],
            "itemId": item_id,
            "fieldId": meta["status_field_id"],
            "optionId": option_id,
        },
    )
    sync_issue_labels(repo, issue_num, label_name)
    resolved_native = native_statuses if native_statuses is not None else load_native_statuses(repo)
    applied_native = set_native_issue_status(issue["node_id"], resolved_native, native_name)
    return {
        "issue": issue_num,
        "column": col_name,
        "label": label_name,
        "native_status": applied_native,
        "item_id": item_id,
    }


def cmd_board(args: argparse.Namespace) -> int:
    items = list_board_items(args.owner, args.number)
    wanted = None
    if args.status:
        wanted = {STATUS_MAP[s.lower()][0] for s in args.status if s.lower() in STATUS_MAP}

    grouped: dict[str, list[dict[str, Any]]] = {
        "In Progress": [],
        "Todo": [],
        "In Test": [],
        "Done": [],
        "Other": [],
    }
    for item in items:
        col = item.get("status") or "Other"
        if wanted and col not in wanted:
            continue
        grouped.setdefault(col, []).append(item)

    if args.json:
        print(json.dumps(grouped, indent=2))
        return 0

    print(f"# GitHub Project #{args.number} ({args.owner})")
    for col in ("In Progress", "Todo", "In Test", "Done", "Other"):
        col_items = grouped.get(col, [])
        if not col_items:
            continue
        print(f"\n## {col} ({len(col_items)})")
        for it in col_items:
            content = it.get("content") or {}
            num = content.get("number")
            title = it.get("title") or content.get("title") or "(untitled)"
            labels = ", ".join(it.get("labels") or [])
            prefix = f"#{num}" if num else "draft"
            suffix = f" [{labels}]" if labels else ""
            print(f"- {prefix}: {title}{suffix}")
    return 0


def cmd_view(args: argparse.Namespace) -> int:
    issue = json.loads(run_gh(["api", f"repos/{args.repo}/issues/{args.issue}"]))
    items = list_board_items(args.owner, args.number)
    col = next(
        (
            it.get("status")
            for it in items
            if (it.get("content") or {}).get("number") == args.issue
        ),
        "(not on Project #1)",
    )
    payload = {
        "number": issue["number"],
        "title": issue["title"],
        "state": issue["state"],
        "project_status": col,
        "labels": [lbl["name"] for lbl in issue.get("labels", [])],
        "url": issue["html_url"],
        "body": issue.get("body") or "",
    }
    if args.json:
        print(json.dumps(payload, indent=2))
        return 0

    print(f"#{payload['number']}: {payload['title']}")
    print(f"State: {payload['state']} | Project #{args.number}: {col}")
    print(f"Labels: {', '.join(payload['labels']) or '(none)'}")
    print(f"URL: {payload['url']}\n")
    print(payload["body"])
    return 0


def cmd_move(args: argparse.Namespace) -> int:
    result = move_issue_status(args.repo, args.owner, args.number, args.issue, args.status)
    print(json.dumps(result))
    return 0


def cmd_create(args: argparse.Namespace) -> int:
    body = args.body or ""
    if args.body_file:
        body = Path(args.body_file).read_text(encoding="utf-8")

    norm_status = args.status.strip().lower()
    if norm_status not in STATUS_MAP:
        raise RuntimeError(f"Unsupported initial status '{args.status}'.")
    _, status_label, _ = STATUS_MAP[norm_status]

    labels: list[str] = []
    if status_label:
        labels.append(status_label)
    for area in args.area or []:
        for part in area.split(","):
            cleaned = part.strip()
            if cleaned:
                labels.append(cleaned if cleaned.startswith("area:") else f"area:{cleaned}")

    create_cmd = ["issue", "create", "--repo", args.repo, "--title", args.title, "--body", body]
    for lbl in labels:
        create_cmd.extend(["--label", lbl])
    url = run_gh(create_cmd).strip()
    m = re.search(r"/issues/(\d+)$", url)
    if not m:
        raise RuntimeError(f"Could not parse created issue URL: {url}")
    issue_num = int(m.group(1))
    moved = move_issue_status(args.repo, args.owner, args.number, issue_num, norm_status)
    print(json.dumps({"url": url, **moved}))
    return 0


def parse_slices(plan_path: Path) -> list[dict[str, str]]:
    text = plan_path.read_text(encoding="utf-8")
    sections = re.split(r"(?m)^##\s+(Slice\s+\d+:.*)$", text)
    slices: list[dict[str, str]] = []
    for idx in range(1, len(sections), 2):
        heading = sections[idx].strip()
        body = sections[idx + 1] if idx + 1 < len(sections) else ""
        linked = re.search(r"#(\d+)", heading + "\n" + body)
        slices.append(
            {
                "heading": heading,
                "body": body.strip(),
                "issue": linked.group(1) if linked else "",
            }
        )
    return slices


def cmd_sync_slices(args: argparse.Namespace) -> int:
    plan_path = Path(args.plan)
    if not plan_path.exists():
        raise RuntimeError(f"Slice plan file not found: {plan_path}")

    slices = parse_slices(plan_path)
    if not slices:
        print(f"No '## Slice N:' headings found in {plan_path}.")
        return 0

    lines = ["<!-- lfe-slices-sync -->", f"**LFE Slices (`{plan_path}`):**"]
    for sl in slices:
        ref = f" (Issue #{sl['issue']})" if sl["issue"] else ""
        lines.append(f"- [ ] {sl['heading']}{ref}")
    comment_body = "\n".join(lines)

    if args.parent:
        existing_id = run_gh(
            [
                "api",
                f"repos/{args.repo}/issues/{args.parent}/comments",
                "--jq",
                '[.[] | select(.body | contains("<!-- lfe-slices-sync -->"))][0].id // ""',
            ]
        ).strip()
        if existing_id:
            run_gh(
                [
                    "api",
                    "--method",
                    "PATCH",
                    f"repos/{args.repo}/issues/comments/{existing_id}",
                    "-f",
                    f"body={comment_body}",
                ]
            )
        else:
            run_gh(["issue", "comment", str(args.parent), "--repo", args.repo, "--body", comment_body])
        print(f"Synced {len(slices)} slice(s) to parent issue #{args.parent}.")
    else:
        print(comment_body)
    return 0


def _collect_commit_issue_numbers(base_ref: str, head_ref: str) -> list[int]:
    try:
        log_out = subprocess.run(
            ["git", "log", "--format=%s%n%b", f"{base_ref}..{head_ref}"],
            check=True,
            capture_output=True,
            text=True,
        ).stdout
    except subprocess.CalledProcessError:
        return []

    found: list[int] = []
    for raw in re.findall(r"(?:(?<=^)|(?<=[\s(/\[,;]))#(\d+)", log_out):
        num = int(raw)
        if num not in found:
            found.append(num)
    return found


def cmd_release_rollup(args: argparse.Namespace) -> int:
    items = list_board_items(args.owner, args.number)
    in_test_by_num: dict[int, str] = {}
    for it in items:
        content = it.get("content") or {}
        num = content.get("number")
        if not num:
            continue
        if (it.get("status") or "").lower() == "in test":
            in_test_by_num[int(num)] = it.get("title") or content.get("title") or "(untitled)"

    commit_nums = _collect_commit_issue_numbers(args.base, args.head)
    release_issues: dict[int, str] = dict(in_test_by_num)
    for num in commit_nums:
        if num in release_issues:
            continue
        try:
            issue = json.loads(run_gh(["api", f"repos/{args.repo}/issues/{num}"]))
            if "pull_request" not in issue and issue.get("state") == "open":
                release_issues[num] = issue.get("title") or "(untitled)"
        except RuntimeError:
            continue

    sorted_nums = sorted(release_issues.keys())
    title_date = args.release_label or "Release Rollup"
    changelog_lines = [f"## [{title_date}] — Production Rollup (`{args.head}` -> `{args.base}`)"]
    changelog_lines.append("### Included Issues")
    for num in sorted_nums:
        changelog_lines.append(f"- **#{num}:** {release_issues[num]}")
    if not sorted_nums:
        changelog_lines.append("- *(No open In-Test issues detected between refs.)*")

    pr_body_lines = [
        f"## Release Rollup (`{args.head}` -> `{args.base}`)",
        "",
        "Promotes tested changes from integration (`develop`) into production (`main`).",
        "",
        "### Included Issues",
    ]
    for num in sorted_nums:
        pr_body_lines.append(f"- Closes #{num} — {release_issues[num]}")
    if not sorted_nums:
        pr_body_lines.append("- *(No open In-Test issues detected.)*")

    payload = {
        "base": args.base,
        "head": args.head,
        "issue_numbers": sorted_nums,
        "changelog_section": "\n".join(changelog_lines),
        "pr_body": "\n".join(pr_body_lines),
    }
    if args.json:
        print(json.dumps(payload, indent=2))
        return 0

    print("=== Suggested .docs/quality/CHANGELOG.md Section ===\n")
    print(payload["changelog_section"])
    print("\n=== Suggested Release PR Body (gh pr create --base main --head develop) ===\n")
    print(payload["pr_body"])
    return 0


def cmd_sync_native(args: argparse.Namespace) -> int:
    native_statuses = load_native_statuses(args.repo)
    if not native_statuses:
        raise RuntimeError(f"Repository '{args.repo}' does not expose native planningStatuses.")

    items = list_board_items(args.owner, args.number)
    col_to_native = {col.lower(): native for col, _, native in STATUS_MAP.values()}
    synced: list[dict[str, Any]] = []

    for it in items:
        content = it.get("content") or {}
        num = content.get("number")
        col = (it.get("status") or "").strip().lower()
        target_native = col_to_native.get(col)
        if not num or not target_native:
            continue

        issue = json.loads(run_gh(["api", f"repos/{args.repo}/issues/{num}"]))
        if "pull_request" in issue:
            continue
        applied = set_native_issue_status(issue["node_id"], native_statuses, target_native)
        synced.append({"issue": int(num), "project_status": it.get("status"), "native_status": applied})

    if args.json:
        print(json.dumps(synced, indent=2))
        return 0

    for entry in synced:
        print(f"#{entry['issue']}: {entry['project_status']} -> native '{entry['native_status']}'")
    print(f"Synced {len(synced)} issue(s) to native repository PlanningStatus.")
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Musically GitHub Project #1 helper for LFE")
    parser.add_argument("--owner", default=DEFAULT_OWNER)
    parser.add_argument("--number", type=int, default=DEFAULT_NUMBER)
    parser.add_argument("--repo", default=DEFAULT_REPO)

    sub = parser.add_subparsers(dest="command", required=True)

    p_board = sub.add_parser("board", help="List Project #1 cards grouped by Status")
    p_board.add_argument("--status", action="append", help="Filter: todo, in-progress, in-test, done")
    p_board.add_argument("--json", action="store_true")
    p_board.set_defaults(func=cmd_board)

    p_view = sub.add_parser("view", help="Inspect one issue with its Project #1 Status")
    p_view.add_argument("issue", type=int)
    p_view.add_argument("--json", action="store_true")
    p_view.set_defaults(func=cmd_view)

    p_move = sub.add_parser("move", help="Move an issue on Project #1 and sync status:* labels")
    p_move.add_argument("issue", type=int)
    p_move.add_argument("--status", required=True)
    p_move.set_defaults(func=cmd_move)

    p_create = sub.add_parser("create", help="Create a GitHub Issue and place it on Project #1")
    p_create.add_argument("--title", required=True)
    p_create.add_argument("--body", default="")
    p_create.add_argument("--body-file")
    p_create.add_argument("--area", action="append", help="Area labels, e.g. api,web")
    p_create.add_argument("--status", default="todo")
    p_create.set_defaults(func=cmd_create)

    p_sync = sub.add_parser("sync-slices", help="Summarize/sync .plans/03_slices.md to parent issue")
    p_sync.add_argument("--plan", default=".plans/03_slices.md")
    p_sync.add_argument("--parent", type=int)
    p_sync.set_defaults(func=cmd_sync_slices)

    p_rollup = sub.add_parser(
        "release-rollup",
        help="Summarize In-Test issues & commits between main and develop for a production PR",
    )
    p_rollup.add_argument("--base", default="origin/main")
    p_rollup.add_argument("--head", default="origin/develop")
    p_rollup.add_argument("--release-label", default="")
    p_rollup.add_argument("--json", action="store_true")
    p_rollup.set_defaults(func=cmd_release_rollup)

    p_sync_native = sub.add_parser(
        "sync-native",
        help="Backfill native repository PlanningStatus for all Project #1 issues",
    )
    p_sync_native.add_argument("--json", action="store_true")
    p_sync_native.set_defaults(func=cmd_sync_native)

    return parser


def main() -> int:
    parser = build_parser()
    args = parser.parse_args()
    try:
        return args.func(args)
    except Exception as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
