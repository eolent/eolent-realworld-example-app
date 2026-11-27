#!/usr/bin/env bash
# Downloads the pinned RealWorld commit (build/realworld-ref.txt) into .cache/realworld and checks that the parts this repository uses are there.
# CI and the agent harness read the Hurl files and the end-to-end specs from here; nothing of RealWorld is copied into the repository itself.
# Usage: build/fetch-realworld.sh   (prints the folder)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
ref="$(tr -d '[:space:]' < "$root/build/realworld-ref.txt")"
[[ "$ref" =~ ^[0-9a-f]{40}$ ]] || { echo "build/realworld-ref.txt must hold a 40 character commit."; exit 1; }
dest="$root/.cache/realworld"
if [[ ! -f "$dest/.ref" || "$(cat "$dest/.ref")" != "$ref" ]]; then
  rm -rf "$dest"; mkdir -p "$dest"
  curl -fsSL "https://codeload.github.com/realworld-apps/realworld/tar.gz/$ref" | tar xz -C "$dest" --strip-components=1
  echo "$ref" > "$dest/.ref"
fi
for f in specs/api/openapi.yml specs/api/hurl/auth.hurl specs/e2e/SELECTORS.md assets/theme/styles.css assets/media/default-avatar.svg docs/src/content/docs/specifications/backend/endpoints.md; do
  [[ -f "$dest/$f" ]] || { echo "The pinned RealWorld commit has no $f."; exit 1; }
done
echo "$dest"
