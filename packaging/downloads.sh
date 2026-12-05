#!/usr/bin/env bash
# How many times each release was downloaded from GitHub, split by what the file is for (docs/adr/0049):
#   apps     installers and portables: someone getting the app
#   updates  -delta.nupkg (from the version just before) and -full.nupkg (from an older one)
#   checks   releases.<channel>.json: an app looking for updates, at most once a day each
# Downloads, not people. release.yml's own downloads are taken off: every run (tag or dry run) fetches, for each
# channel, the feed and the full package of the release that was latest then, to build deltas.
#   packaging/downloads.sh [owner/repo]      (needs gh, logged in or not: the repository is public)
set -euo pipefail

repo="${1:-$(gh repo view --json nameWithOwner -q .nameWithOwner)}"
data="$(mktemp -d)"
trap 'rm -rf "$data"' EXIT
gh api "repos/$repo/releases?per_page=100" --paginate --slurp > "$data/releases.json"
# No runs yet (or no workflow file on the default branch): nothing to take off.
gh api "repos/$repo/actions/workflows/release.yml/runs?per_page=100" --paginate --slurp > "$data/runs.json" 2>/dev/null \
  || echo '[]' > "$data/runs.json"

python3 -I - "$data/releases.json" "$data/runs.json" <<'EOF'
import json, re, sys

with open(sys.argv[1]) as f:
    releases = [r for page in json.load(f) for r in page if not r["draft"] and r.get("published_at")]
with open(sys.argv[2]) as f:
    runs = [r["created_at"] for page in json.load(f) for r in page.get("workflow_runs", [])]
releases.sort(key=lambda r: r["published_at"])

APP = re.compile(r"(\.pkg|\.exe|\.AppImage|-macos-arm64\.zip|-portable\.zip)$")
DELTA = re.compile(r"-delta\.nupkg$")
FULL = re.compile(r"-full\.nupkg$")
CHECK = re.compile(r"^releases\..+\.json$")

rows = []
totals = [0, 0, 0, 0]
for i, release in enumerate(releases):
    # Runs while this release was the latest: each downloaded its full package and feed once per channel.
    until = releases[i + 1]["published_at"] if i + 1 < len(releases) else "9999"
    ours = sum(1 for created in runs if release["published_at"] <= created < until)
    apps = delta = full = checks = 0
    for asset in release["assets"]:
        name, count = asset["name"], asset["download_count"]
        if APP.search(name):
            apps += count
        elif DELTA.search(name):
            delta += count
        elif FULL.search(name):
            full += max(count - ours, 0)
        elif CHECK.search(name):
            checks += max(count - ours, 0)
    values = [apps, delta, full, checks]
    totals = [a + b for a, b in zip(totals, values)]
    rows.append([release["tag_name"], release["published_at"][:10], *map(str, values), str(ours)])

head = ["release", "published", "apps", "updates-delta", "updates-full", "checks", "workflow-runs"]
rows.append(["total", "", *map(str, totals), ""])
widths = [max(len(row[c]) for row in [head, *rows]) for c in range(len(head))]
for row in [head, *rows]:
    print("  ".join(cell.ljust(width) if c < 2 else cell.rjust(width) for c, (cell, width) in enumerate(zip(row, widths))))
if not releases:
    print("(no published release yet)")
EOF
