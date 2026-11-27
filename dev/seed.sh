#!/usr/bin/env bash
# The cross-user fixtures of the Playwright suite, through the public API only (no database, no code in the host): the account `johndoe` with two tagged articles and one comment on the first of them.
# Idempotent: what exists is kept (johndoe signs in instead of registering, articles and the comment are added only while missing). For a development database only: the password is a development value
# (SEED_PASSWORD overrides it). The API is SEED_API_URL (default http://localhost:8000/api). Needs curl and jq.
# When a `johndoe` exists whose password is not this one (made by hand on an old development database), the seed signs in as the bootstrap moderator (the development credentials of
# appsettings.Development.json; SEED_MODERATOR_EMAIL and SEED_MODERATOR_PASSWORD override them) and sets johndoe's password through the native PATCH /api/v1/accounts/{id}, still only through the API.
set -euo pipefail

API="${SEED_API_URL:-http://localhost:8000/api}"
NAME="johndoe"
EMAIL="johndoe@example.com"
PASSWORD="${SEED_PASSWORD:-johndoe-development-only}"

call() { # method path [body] [token] -> prints "<status>\n<body>"
  local method="$1" path="$2" body="${3:-}" token="${4:-}"
  local args=(-sS -X "$method" -H "Content-Type: application/json" -w '\n%{http_code}')
  [[ -n "$token" ]] && args+=(-H "Authorization: Token $token")
  [[ -n "$body" ]] && args+=(--data "$body")
  curl "${args[@]}" "$API$path"
}
status() { tail -n1 <<<"$1"; }
body() { sed '$d' <<<"$1"; }

# johndoe exists with another password: a moderator sets the seed's password (native API, If-Match), then johndoe signs in with the address the account has.
recover() {
  local moderator mtoken cursor="" page account id version patched
  moderator="$(call POST /users/login "$(jq -nc --arg e "${SEED_MODERATOR_EMAIL:-moderator@conduit.invalid}" --arg p "${SEED_MODERATOR_PASSWORD:-development-moderator}" '{user:{email:$e,password:$p}}')")"
  [[ "$(status "$moderator")" == 200 ]] || { echo "seed: $NAME exists with another password, and the moderator cannot sign in to reset it" >&2; return 1; }
  mtoken="$(body "$moderator" | jq -r .user.token)"
  account=""
  while :; do
    page="$(curl -sS -H "Authorization: Bearer $mtoken" "${API%/api}/api/v1/accounts?limit=100${cursor:+&cursor=$cursor}")"
    account="$(jq -c --arg u "$NAME" '.items[] | select(.username == $u)' <<<"$page")"
    cursor="$(jq -r '.nextCursor // empty' <<<"$page" | jq -sRr @uri | sed 's/%0A$//')"
    [[ -n "$account" || -z "$cursor" ]] && break
  done
  [[ -n "$account" ]] || { echo "seed: $NAME is taken but was not found in the accounts" >&2; return 1; }
  id="$(jq -r .id <<<"$account")"; version="$(jq -r .version <<<"$account")"
  patched="$(curl -sS -o /dev/null -w '%{http_code}' -X PATCH -H "Authorization: Bearer $mtoken" -H "Content-Type: application/merge-patch+json" -H "If-Match: \"$version\"" \
    --data "$(jq -nc --arg p "$PASSWORD" --arg e "$EMAIL" '{password:$p,email:$e}')" "${API%/api}/api/v1/accounts/$id")"
  [[ "$patched" == 200 ]] || { echo "seed: the reset of $NAME's password was refused ($patched)" >&2; return 1; }
  call POST /users/login "$(jq -nc --arg e "$EMAIL" --arg p "$PASSWORD" '{user:{email:$e,password:$p}}')"
}

credentials="$(jq -nc --arg e "$EMAIL" --arg p "$PASSWORD" '{user:{email:$e,password:$p}}')"
answer="$(call POST /users/login "$credentials")"
if [[ "$(status "$answer")" != 200 ]]; then
  answer="$(call POST /users "$(jq -nc --arg u "$NAME" --arg e "$EMAIL" --arg p "$PASSWORD" '{user:{username:$u,email:$e,password:$p}}')")"
  if [[ "$(status "$answer")" == 409 ]]; then
    answer="$(recover)"
  fi
  if [[ "$(status "$answer")" != 201 && "$(status "$answer")" != 200 ]]; then
    echo "seed: could not sign in or register $NAME ($(status "$answer")): $(body "$answer")" >&2
    exit 1
  fi
fi
token="$(body "$answer" | jq -r .user.token)"

list="$(call GET "/articles?author=$NAME&limit=100")"
[[ "$(status "$list")" == 200 ]] || { echo "seed: could not list the articles of $NAME" >&2; exit 1; }
count="$(body "$list" | jq '.articles | length')"

articles=(
  '{"article":{"title":"Welcome to Conduit","description":"What this place is for","body":"Conduit is a place to **share your knowledge**.\n\nWrite an article, tag it, and see what others think.","tagList":["welcome","introduction"]}}'
  '{"article":{"title":"How to train your dragon","description":"Ever wonder how?","body":"It takes a *lot* of patience.\n\n- Feed it\n- Fly with it\n- Never anger it","tagList":["dragons","training"]}}'
)
while [[ "$count" -lt 2 ]]; do
  created="$(call POST /articles "${articles[$count]}" "$token")"
  [[ "$(status "$created")" == 201 || "$(status "$created")" == 200 ]] || { echo "seed: could not create an article ($(status "$created")): $(body "$created")" >&2; exit 1; }
  count=$((count + 1))
done

# The oldest of johndoe's articles carries the comment.
slug="$(call GET "/articles?author=$NAME&limit=100" | sed '$d' | jq -r '.articles | last | .slug')"
comments="$(call GET "/articles/$slug/comments")"
mine="$(body "$comments" | jq --arg u "$NAME" '[.comments[] | select(.author.username == $u)] | length')"
if [[ "$mine" -eq 0 ]]; then
  posted="$(call POST "/articles/$slug/comments" '{"comment":{"body":"Thanks for reading! Questions are welcome below."}}' "$token")"
  [[ "$(status "$posted")" == 201 || "$(status "$posted")" == 200 ]] || { echo "seed: could not post the comment ($(status "$posted"))" >&2; exit 1; }
fi
echo "Seeded: $NAME with $count article(s) and a comment on $slug"
