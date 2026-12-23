#!/bin/bash
# Saves your Bakong Open API token in .env after testing it. The token is never shown on the screen.
#   bash tools/bakong-token.sh          paste the token from Bakong's email (it stays hidden)
#   bash tools/bakong-token.sh check    test the token that is in .env (uses 1 of the 100 requests a day)
#
# Getting a token: https://api-bakong.nbc.gov.kh/register the first time, https://api-bakong.nbc.gov.kh/renew after
# that. Bakong sends it by email, up to 24 hours after you verify. The short code in the first email is not the token.
set -euo pipefail
cd "$(dirname "$0")/.."
base="${BAKONG_BASE_URL:-https://api-bakong.nbc.gov.kh}"
[ -f .env ] || { echo "There is no .env file here."; exit 1; }

is_token() { case "$1" in eyJ*.*.*) return 0 ;; *) return 1 ;; esac; }

# Asks about a payment that does not exist. "Not found" (error code 1) means the token works.
works() {
  local out status answer message code
  if ! out=$(printf 'Authorization: Bearer %s\n' "$1" | curl -sS -m 25 -H @- -H 'Content-Type: application/json' \
      -w '\n%{http_code}' -d '{"md5":"00000000000000000000000000000000"}' "$base/v1/check_transaction_by_md5"); then
    echo "Bakong could not be reached. Check your internet connection, and turn off any VPN."
    return 1
  fi
  status=$(printf '%s' "$out" | tail -1)
  answer=$(printf '%s' "$out" | sed '$d' | tr -d '\r\n')
  message=$(printf '%s' "$answer" | sed -nE 's/.*"responseMessage"[[:space:]]*:[[:space:]]*"([^"]*)".*/\1/p')
  code=$(printf '%s' "$answer" | sed -nE 's/.*"errorCode"[[:space:]]*:[[:space:]]*([0-9]+).*/\1/p')
  [ "$status" = "200" ] && [ "$code" = "1" ] && return 0
  echo "Bakong did not accept the token: ${message:-no message} (HTTP $status, error code ${code:-none})."
  return 1
}

case "${1:-}" in
  check)
    saved=$(sed -n 's/^BAKONG_TOKEN=//p' .env | tail -1 | tr -d ' \r')
    is_token "$saved" || { echo "BAKONG_TOKEN in .env is not a token: a real one is long, starts with eyJ and has two dots."; exit 1; }
    works "$saved" && echo "The token in .env works."
    exit ;;
  ""|paste) ;;
  *) echo "Use: bash tools/bakong-token.sh   or   bash tools/bakong-token.sh check"; exit 1 ;;
esac

read -r -s -p "Paste the token from Bakong's email (it stays hidden), then press Return: " token
echo
token=$(printf '%s' "$token" | tr -d ' \r')
if ! is_token "$token"; then
  echo "That is not a token: a real one is long, starts with eyJ and has two dots."
  echo "No email yet? Open $base/renew and enter the email you registered."
  exit 1
fi
works "$token" || exit 1
new=$(TOKEN="$token" awk '/^BAKONG_TOKEN=/ { if (!done) print "BAKONG_TOKEN=" ENVIRON["TOKEN"]; done = 1; next } { print } END { if (!done) print "BAKONG_TOKEN=" ENVIRON["TOKEN"] }' .env)
printf '%s\n' "$new" > .env
echo "The token works and is saved in .env. Now run: docker compose up -d --build api"
