#!/usr/bin/env bash
# The oracle of a stage: starts the application with dev/up.sh (unless --running), runs the Hurl files the stage names against it, stops it, and records the run.
# Usage: oracle [--running] [--app <folder>] [file ...]   (file: name without extension, e.g. auth errors_auth; none: the stage's files)
# Environment: ORACLE_APP (the application folder, default: the current folder), ORACLE_FILES (the stage's files, default: all), ORACLE_LOG (a jsonl file to append to), RW_INPUTS (the Hurl files' folder)
set -uo pipefail
running=0
app="${ORACLE_APP:-$PWD}"
files=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    --running) running=1 ;;
    --app) app="$2"; shift ;;
    *) files+=("$1") ;;
  esac
  shift
done
hurl_dir="${RW_INPUTS:?RW_INPUTS is not set}/specs/api/hurl"
if [[ ${#files[@]} -eq 0 ]]; then read -r -a files <<< "${ORACLE_FILES:-$(cd "$hurl_dir" && ls *.hurl | sed 's/\.hurl$//' | tr '\n' ' ')}"; fi
export HOST="${HOST:-http://localhost:8000}"
paths=()
for f in "${files[@]}"; do paths+=("$hurl_dir/${f%.hurl}.hurl"); done
start=$(date +%s)
if [[ $running -eq 0 ]]; then
  if ! (cd "$app" && bash dev/up.sh); then echo "oracle: dev/up.sh failed"; (cd "$app" && bash dev/down.sh) >/dev/null 2>&1; record_status=startup-failed; fi
fi
out=$(mktemp)
status="${record_status:-}"
if [[ -z "$status" ]]; then
  hurl --test --jobs 1 --error-format long --variable "host=$HOST" --variable "uid=$(date +%s)$$" "${paths[@]}" >"$out" 2>&1
  code=$?
  status=$([[ $code -eq 0 ]] && echo green || echo red)
  cat "$out"
fi
if [[ $running -eq 0 ]]; then (cd "$app" && bash dev/down.sh) >/dev/null 2>&1; fi
if [[ -n "${ORACLE_LOG:-}" ]]; then
  python3 - "$ORACLE_LOG" "$status" "$start" "$out" "${files[*]}" <<'PY'
import json, re, sys, time
log, status, start, out, files = sys.argv[1:6]
text = open(out, errors="replace").read() if status != "startup-failed" else ""
m = re.search(r"Executed files:\s+(\d+).*?Succeeded files:\s+(\d+).*?Failed files:\s+(\d+)", text, re.S)
rec = {"at": time.strftime("%Y-%m-%dT%H:%M:%S%z"), "files": files.split(), "status": status, "seconds": int(time.time()) - int(start)}
if m: rec.update(executed=int(m[1]), succeeded=int(m[2]), failed=int(m[3]))
open(log, "a").write(json.dumps(rec) + "\n")
PY
fi
rm -f "$out"
[[ "$status" == green ]]
