#!/usr/bin/env bash
# Safe compatibility entry point. Inspect a plan before applying it; SDKs/caches stay untouched.
set -euo pipefail
ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [[ "${1:-}" == "--apply-plan" ]]; then
  [[ $# -eq 2 ]] || { echo 'Usage: sync_isolated_projects.sh --apply-plan /absolute/plan.json' >&2; exit 2; }
  exec python3 "${ROOT_DIR}/Tools/verify_minigames.py" apply-sync --plan "$2"
fi
if [[ "${1:-}" == "--dry-run" || "${1:-}" == "-n" ]]; then shift; fi
TARGET="${1:-all}"
PLAN="$(mktemp "${TMPDIR:-/tmp/}hcgf-sync.XXXXXX")"
python3 "${ROOT_DIR}/Tools/verify_minigames.py" plan-sync --target "$TARGET" --plan "$PLAN"
echo "Review the plan above, then apply its exact hashes: $0 --apply-plan '$PLAN'"
