#!/usr/bin/env python3
"""Musically GitHub Repository Issue Board CLI helper for LFE sessions.

Synchronizes GitHub Issues, native repository Issue Statuses (Todo, In progress,
In review, Done), status:* labels, and LFE slices using standard `gh` / `GITHUB_TOKEN`
authentication (zero separate Project V2 PAT required).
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

DEFAULT_REPO = os.environ.get("GH_REPO", "TannerBrunscheon/Musically")

# Maps LFE status keys -> (Native PlanningStatus name, status:* label)
STATUS_MAP: dict[str, tuple[str, str | None]] = {
    "todo": ("Todo", "status:todo"),
    "in-progress": ("In progress", "status:in-progress"),
    "in_progress": ("In progress", "status:in-progress"),
    "in-test": ("In review", "status:in-test"),
    "in_test": ("In review", "status:in-test"),
    "in-review": ("In review", "status:in-test"),
    "in_review": ("In review", "status:in-test"),
    "done": ("Done", None),
}

ALL_STATUS_LABELS = ("status:todo", "status:in-progress", "status:in-test")


def run_gh(args: list[str], *, input_text: str | None = None) -> str:
    res = subprocess.run(
        ["gh", *args],
        input=input_text,
        capture_output=True,
        text=True,
        env=os.environ.copy(),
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
    data = graphql(query, {"owner": owner, "name": name})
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
    if not status_id:
        raise RuntimeError(f"Repository PlanningStatus '{native_status_name}' not found.")
    mut = """
    mutation($issueId: ID!, $statusId: ID!) {
      updateIssue(input: { id: $issueId, statusId: $statusId }) {
        issue { number status { name } }
      }
    }
    """
    data = graphql(mut, {"issueId": issue_node_id, "statusId": status_id})
    return (((data.get("updateIssue") or {}).get("issue") or {}).get("status") or {}).get("name")


def list_repo_issues(repo: str, *, include_closed: bool = False) -> list[dict[str, Any]]:
    owner, _, name = repo.partition("/")
    if not owner or not name:
        raise RuntimeError(f"Invalid repo slug '{repo}'.")
    states = ["OPEN", "CLOSED"] if include_closed else ["OPEN"]
    query = """
    query($owner: String!, $name: String!, $states: [IssueState!], $cursor: String) {
      repository(owner: $owner, name: $name) {
        issues(first: 100, states: $states, after: $cursor, orderBy: { field: UPDATED_AT, direction: DESC }) {
          pageInfo { hasNextPage endCursor }
          nodes {
            number
            title
            state
            status { name category { name } }
            labels(first: 20) { nodes { name } }
          }
        }
      }
    }
    """
    collected: list[dict[str, Any]] = []
    cursor: str | None = None
    while True:
        data = graphql(query, {"owner": owner, "name": name, "states": states, "cursor": cursor})
        conn = ((data.get("repository") or {}).get("issues")) or {}
        nodes = conn.get("nodes") or []
        for node in nodes:
            if not node:
                continue
            status_obj = node.get("status") or {}
            status_name = status_obj.get("name") or ("Done" if node.get("state") == "CLOSED" else "Backlog")
            labels = [lbl["name"] for lbl in ((node.get("labels") or {}).get("nodes") or []) if lbl]
            collected.append(
                {
                    "number": int(node["number"]),
                    "title": node.get("title") or "(untitled)",
                    "state": node.get("state") or "OPEN",
                    "status": status_name,
                    "category": ((status_obj.get("category") or {}).get("name")) or "",
                    "labels": labels,
                }
            )
        page_info = conn.get("pageInfo") or {}
        if not page_info.get("hasNextPage"):
            break
        cursor = page_info.get("endCursor")
    return collected


def sync_issue_labels(repo: str, issue_num: int, target_label: str | None) -> None:
    cmd = ["issue", "edit", str(issue_num), "--repo", repo]
    if target_label:
        cmd.extend(["--add-label", target_label])
    for lbl in ALL_STATUS_LABELS:
        if lbl != target_label:
            cmd.extend(["--remove-label", lbl])
    subprocess.run(["gh", *cmd], capture_output=True, text=True, env=os.environ.copy(), check=False)


def move_issue_status(repo: str, issue_num: int, status_key: str) -> dict[str, Any]:
    normalized = status_key.strip().lower()
    if normalized not in STATUS_MAP:
        raise RuntimeError(f"Unknown status '{status_key}'. Use: todo, in-progress, in-test, done.")

    native_name, label_name = STATUS_MAP[normalized]
    issue = json.loads(run_gh(["api", f"repos/{repo}/issues/{issue_num}"]))
    if "pull_request" in issue:
        raise RuntimeError(f"#{issue_num} is a Pull Request, not an Issue.")

    native_statuses = load_native_statuses(repo)
    applied_native = set_native_issue_status(issue["node_id"], native_statuses, native_name)
    sync_issue_labels(repo, issue_num, label_name)
    return {
        "issue": issue_num,
        "status": applied_native or native_name,
        "label": label_name,
    }


def cmd_board(args: argparse.Namespace) -> int:
    wanted_keys = {s.lower() for s in (args.status or [])}
    include_closed = "done" in wanted_keys
    items = list_repo_issues(args.repo, include_closed=include_closed)
    wanted = {STATUS_MAP[s][0] for s in wanted_keys if s in STATUS_MAP} if wanted_keys else None

    grouped: dict[str, list[dict[str, Any]]] = {
        "In progress": [],
        "Todo": [],
        "In review": [],
        "Backlog": [],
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

    print(f"# GitHub Repository Issue Board ({args.repo})")
    for col in ("In progress", "Todo", "In review", "Backlog", "Done", "Other"):
        col_items = grouped.get(col, [])
        if not col_items:
            continue
        print(f"\n## {col} ({len(col_items)})")
        for it in sorted(col_items, key=lambda x: x["number"]):
            labels = ", ".join(it.get("labels") or [])
            suffix = f" [{labels}]" if labels else ""
            print(f"- #{it['number']}: {it['title']}{suffix}")
    return 0


def cmd_view(args: argparse.Namespace) -> int:
    owner, _, name = args.repo.partition("/")
    query = """
    query($owner: String!, $name: String!, $num: Int!) {
      repository(owner: $owner, name: $name) {
        issue(number: $num) {
          number
          title
          state
          url
          body
          status { name category { name } }
          labels(first: 20) { nodes { name } }
        }
      }
    }
    """
    data = graphql(query, {"owner": owner, "name": name, "num": args.issue})
    issue = (data.get("repository") or {}).get("issue")
    if not issue:
        raise RuntimeError(f"Issue #{args.issue} not found in {args.repo}.")

    status_obj = issue.get("status") or {}
    payload = {
        "number": issue["number"],
        "title": issue["title"],
        "state": issue["state"],
        "status": status_obj.get("name") or "Backlog",
        "category": ((status_obj.get("category") or {}).get("name")) or "",
        "labels": [lbl["name"] for lbl in ((issue.get("labels") or {}).get("nodes") or []) if lbl],
        "url": issue["url"],
        "body": issue.get("body") or "",
    }
    if args.json:
        print(json.dumps(payload, indent=2))
        return 0

    print(f"#{payload['number']}: {payload['title']}")
    print(f"State: {payload['state']} | Board Status: {payload['status']} ({payload['category']})")
    print(f"Labels: {', '.join(payload['labels']) or '(none)'}")
    print(f"URL: {payload['url']}\n")
    print(payload["body"])
    return 0


def cmd_move(args: argparse.Namespace) -> int:
    result = move_issue_status(args.repo, args.issue, args.status)
    print(json.dumps(result))
    return 0


def cmd_create(args: argparse.Namespace) -> int:
    body = args.body or ""
    if args.body_file:
        body = Path(args.body_file).read_text(encoding="utf-8")

    norm_status = args.status.strip().lower()
    if norm_status not in STATUS_MAP:
        raise RuntimeError(f"Unsupported initial status '{args.status}'.")
    _, status_label = STATUS_MAP[norm_status]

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
    moved = move_issue_status(args.repo, issue_num, norm_status)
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
    items = list_repo_issues(args.repo, include_closed=False)
    in_review_by_num: dict[int, str] = {}
    for it in items:
        if it["status"].lower() == "in review" or "status:in-test" in it.get("labels", []):
            in_review_by_num[it["number"]] = it["title"]

    commit_nums = _collect_commit_issue_numbers(args.base, args.head)
    release_issues: dict[int, str] = dict(in_review_by_num)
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
        changelog_lines.append("- *(No open In Review / In-Test issues detected between refs.)*")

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
        pr_body_lines.append("- *(No open In Review / In-Test issues detected.)*")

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

    print("=== Suggested docs/quality/CHANGELOG.md Section ===\n")
    print(payload["changelog_section"])
    print("\n=== Suggested Release PR Body (gh pr create --base main --head develop) ===\n")
    print(payload["pr_body"])
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Musically GitHub Repository Issue Board CLI for LFE")
    parser.add_argument("--repo", default=DEFAULT_REPO)

    sub = parser.add_subparsers(dest="command", required=True)

    p_board = sub.add_parser("board", help="List Issues grouped by native repository Issue Board Status")
    p_board.add_argument("--status", action="append", help="Filter: todo, in-progress, in-test, done")
    p_board.add_argument("--json", action="store_true")
    p_board.set_defaults(func=cmd_board)

    p_view = sub.add_parser("view", help="Inspect one issue with its native Issue Board Status")
    p_view.add_argument("issue", type=int)
    p_view.add_argument("--json", action="store_true")
    p_view.set_defaults(func=cmd_view)

    p_move = sub.add_parser("move", help="Move an issue on the native Issue Board and sync status:* labels")
    p_move.add_argument("issue", type=int)
    p_move.add_argument("--status", required=True)
    p_move.set_defaults(func=cmd_move)

    p_create = sub.add_parser("create", help="Create a GitHub Issue and place it on the native Issue Board")
    p_create.add_argument("--title", required=True)
    p_create.add_argument("--body", default="")
    p_create.add_argument("--body-file")
    p_create.add_argument("--area", action="append", help="Area labels, e.g. api,web")
    p_create.add_argument("--status", default="todo")
    p_create.set_defaults(func=cmd_create)

    p_sync = sub.add_parser("sync-slices", help="Summarize/sync .agents/plans/03_slices.md to parent issue")
    p_sync.add_argument("--plan", default=".agents/plans/03_slices.md")
    p_sync.add_argument("--parent", type=int)
    p_sync.set_defaults(func=cmd_sync_slices)

    p_rollup = sub.add_parser(
        "release-rollup",
        help="Summarize In-Review/In-Test issues & commits between main and develop for a production PR",
    )
    p_rollup.add_argument("--base", default="origin/main")
    p_rollup.add_argument("--head", default="origin/develop")
    p_rollup.add_argument("--release-label", default="")
    p_rollup.add_argument("--json", action="store_true")
    p_rollup.set_defaults(func=cmd_release_rollup)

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
