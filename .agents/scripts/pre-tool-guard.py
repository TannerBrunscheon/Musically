#!/usr/bin/env python3
"""Lightweight PreToolUse guard for Musically.

Blocks accidental destructive pushes to main/develop or direct production DB
mutations unless explicitly confirmed by the user outside the hook.
"""
import json
import re
import sys


def main() -> int:
    try:
        payload = json.load(sys.stdin)
    except Exception:
        print("{}")
        return 0

    tool_input = payload.get("toolInput") or payload.get("tool_input") or {}
    cmd = str(tool_input.get("CommandLine") or tool_input.get("command") or "")

    blocked_patterns = [
        (
            r"\bgit\s+push\b(?=.*\s(?:--force\b|-[a-zA-Z]*f[a-zA-Z]*\b))",
            "Blocked force-push via agent hook.",
        ),
        (
            r"\bgit\s+push\b(?=.*\s--force-with-lease\b)(?=.*\b(main|master|develop)\b)",
            "Blocked force-push to protected branch (main/master/develop).",
        ),
        (
            r"\brailway\b(?=.*(?:--environment(?:=|\s+)|-e(?:=|\s+))(?:prod|production)\b)(?=.*\b(delete|down|psql|set|up|redeploy|restart|run|connect|ssh)\b)",
            "Blocked mutating Railway prod command via agent hook.",
        ),
    ]

    for pattern, reason in blocked_patterns:
        if re.search(pattern, cmd, re.IGNORECASE):
            print(json.dumps({"decision": "deny", "reason": reason}))
            return 0

    print("{}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
