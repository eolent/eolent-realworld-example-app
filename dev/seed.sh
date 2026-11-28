#!/usr/bin/env bash
# The cross-user fixtures of the e2e suite, made through the public API (not the database, not code in the host): the account johndoe with two tagged articles and a comment.
# Idempotent: what exists is kept. The password is a development value (SEED_PASSWORD); the API is SEED_API_URL (default http://localhost:8000/api).
set -euo pipefail
api="${SEED_API_URL:-http://localhost:8000/api}"
password="${SEED_PASSWORD:-johndoe-dev-password}"
json() { node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>{const v=JSON.parse(s);console.log(eval("v"+process.argv[1])??"")})' "$1"; }
post() { curl -sS -X "$1" "$api$2" -H 'content-type: application/json' ${3:+-H "authorization: Token $3"} ${4:+-d "$4"}; }

status=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$api/users" -H 'content-type: application/json' \
  -d "{\"user\":{\"username\":\"johndoe\",\"email\":\"johndoe@example.com\",\"password\":\"$password\"}}")
[[ "$status" == 201 || "$status" == 409 ]] || { echo "seed: registering johndoe answered $status"; exit 1; }
token=$(post POST /users/login "" "{\"user\":{\"email\":\"johndoe@example.com\",\"password\":\"$password\"}}" | json '.user.token')
[[ -n "$token" ]] || { echo "seed: johndoe cannot sign in (another password?)"; exit 1; }

count=$(curl -sS "$api/articles?author=johndoe&limit=1" | json '.articlesCount')
if [[ "${count:-0}" -lt 2 ]]; then
  post POST /articles "$token" '{"article":{"title":"Welcome to Conduit","description":"What this place is about","body":"Conduit is a place to **share your knowledge**.\n\nWrite an article, tag it, and follow the authors you like.","tagList":["welcome","conduit"]}}' >/dev/null
  post POST /articles "$token" '{"article":{"title":"Markdown in Conduit","description":"How an article body is written","body":"Article bodies are *markdown*:\n\n- lists\n- `code`\n- [links](https://example.com)","tagList":["markdown","conduit"]}}' >/dev/null
fi
slug=$(curl -sS "$api/articles?author=johndoe&limit=1" | json '.articles[0].slug')
comments=$(curl -sS "$api/articles/$slug/comments" | json '.comments.length')
if [[ "${comments:-0}" -lt 1 ]]; then
  post POST "/articles/$slug/comments" "$token" '{"comment":{"body":"Thanks for reading! Comments are welcome."}}' >/dev/null
fi
echo "seed: johndoe has $(curl -sS "$api/articles?author=johndoe&limit=1" | json '.articlesCount') articles; the newest has $(curl -sS "$api/articles/$slug/comments" | json '.comments.length') comment(s)."
