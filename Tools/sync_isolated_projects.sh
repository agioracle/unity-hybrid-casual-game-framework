#!/usr/bin/env bash
# ==============================================================================
# HCGF Isolated Mini-Game Workspace Synchronizer
# ------------------------------------------------------------------------------
# One-way syncs authoritative trunk code, configs, settings, and UPM framework
# into IsolatedProjects/{WeChatMiniGame,DouyinMiniGame} while strictly preserving
# each workspace's platform-exclusive SDKs (WX-WASM-SDK-V2, WebGLTemplates,
# com.bytedance.starksdk, MiniGameVerification, and Library caches).
#
# Usage:
#   ./Tools/sync_isolated_projects.sh [wechat|douyin|all]
#   ./Tools/sync_isolated_projects.sh --dry-run [wechat|douyin|all]
# ==============================================================================

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ISOLATED_ROOT="${ROOT_DIR}/IsolatedProjects"

DRY_RUN=0
if [[ "${1:-}" == "--dry-run" || "${1:-}" == "-n" ]]; then
  DRY_RUN=1
  shift
fi

TARGET="${1:-all}"

RSYNC_FLAGS=(-a --delete)
if [[ "${DRY_RUN}" -eq 1 ]]; then
  RSYNC_FLAGS+=(-n -v)
  echo "[HCGF Sync] Running in DRY-RUN mode (no files will be modified)."
fi

sync_workspace() {
  local name="$1"
  local dest="${ISOLATED_ROOT}/${name}"

  if [[ ! -d "${dest}" ]]; then
    echo "[HCGF Sync] Skipping '${name}': directory '${dest}' does not exist."
    return 0
  fi

  echo "[HCGF Sync] Syncing trunk -> IsolatedProjects/${name} ..."

  # 1. Sync Tier 1 Framework if embedded under Packages/com.hcgf.framework
  if [[ -d "${dest}/Packages/com.hcgf.framework" && ! -L "${dest}/Packages/com.hcgf.framework" ]]; then
    rsync "${RSYNC_FLAGS[@]}" "${ROOT_DIR}/Packages/com.hcgf.framework/" "${dest}/Packages/com.hcgf.framework/"
  fi

  # 2. Sync Tier 2 Template, Tier 3 Game, and Multi-Platform Settings (never touching SDK folders)
  for dir in Game Template Settings; do
    if [[ -d "${ROOT_DIR}/Assets/${dir}" ]]; then
      mkdir -p "${dest}/Assets/${dir}"
      rsync "${RSYNC_FLAGS[@]}" "${ROOT_DIR}/Assets/${dir}/" "${dest}/Assets/${dir}/"
      if [[ "${DRY_RUN}" -eq 0 && -f "${ROOT_DIR}/Assets/${dir}.meta" ]]; then
        cp "${ROOT_DIR}/Assets/${dir}.meta" "${dest}/Assets/${dir}.meta"
      fi
    fi
  done

  # 3. Sync Assets/link.xml
  if [[ "${DRY_RUN}" -eq 0 && -f "${ROOT_DIR}/Assets/link.xml" ]]; then
    cp "${ROOT_DIR}/Assets/link.xml" "${dest}/Assets/link.xml"
    [[ -f "${ROOT_DIR}/Assets/link.xml.meta" ]] && cp "${ROOT_DIR}/Assets/link.xml.meta" "${dest}/Assets/link.xml.meta"
  fi

  echo "[HCGF Sync] Completed '${name}'."
}

case "${TARGET}" in
  wechat)
    sync_workspace "WeChatMiniGame"
    ;;
  douyin)
    sync_workspace "DouyinMiniGame"
    ;;
  all)
    sync_workspace "WeChatMiniGame"
    sync_workspace "DouyinMiniGame"
    ;;
  *)
    echo "Usage: $0 [--dry-run] [wechat|douyin|all]" >&2
    exit 1
    ;;
esac
