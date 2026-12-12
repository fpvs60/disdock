#!/bin/sh
# End-to-end test on a real Linux server with systemd or OpenRC (the CI runs it as root on a
# throwaway VM, and in an Alpine container with OpenRC).
# Installs the agent from a local build, drives it over HTTP like the app does, then removes it.
set -eu

BIN="${1:?usage: sudo sh e2e.sh ./disdockd}"
API="http://127.0.0.1:7745"
HERE="$(cd "$(dirname "$0")" && pwd)"
OUT="$(mktemp)"
trap 'rm -f "$OUT"' EXIT

step() { echo "== $*"; }
# systemd reports "active" slightly before the agent listens: wait until it answers.
wait_api() {
  for i in $(seq 1 50); do
    curl -fsS -o /dev/null "$API/" 2>/dev/null && return 0
    sleep 0.2
  done
  fail "the agent does not answer on $API"
}
fail() { echo "FAIL: $*" >&2; agent_logs >&2; exit 1; }

# What differs between systemd and the built-in supervisor (OpenRC).
if [ -d /run/systemd/system ]; then INIT=systemd; else INIT=openrc; fi
SUP=/var/lib/disdock/supervisor/units
agent_logs() { if [ "$INIT" = systemd ]; then journalctl -u disdockd -n 50 --no-pager || true; else tail -n 50 /var/log/disdockd.log 2>/dev/null || true; fi; }
agent_restart() { if [ "$INIT" = systemd ]; then systemctl restart disdockd; else rc-service disdockd restart >/dev/null; fi; }
agent_active() { if [ "$INIT" = systemd ]; then systemctl is-active --quiet disdockd; else rc-service disdockd status >/dev/null 2>&1; fi; }
bot_enabled() { if [ "$INIT" = systemd ]; then systemctl is-enabled --quiet "disdock-bot-$1.service"; else [ -e "$SUP/disdock-bot-$1.service.enabled" ]; fi; }
bot_unit() { [ -e "/etc/systemd/system/disdock-bot-$1.service" ] || [ -e "$SUP/disdock-bot-$1.service" ]; }
bot_process() { pgrep -u "dd-$1" >/dev/null 2>&1; }

step "install"
sh "$HERE/install.sh" --binary "$BIN" --runtimes git,python > "$OUT"
python3 -c "import venv, ensurepip" || fail "--runtimes python did not install venv support"
cat "$OUT"
ID="$(sed -n 's/^DISDOCK_CLIENT_ID=//p' "$OUT")"
SECRET="$(sed -n 's/^DISDOCK_CLIENT_SECRET=//p' "$OUT")"
[ -n "$ID" ] && [ -n "$SECRET" ] || fail "no client printed"
[ "$(stat -c %a /etc/disdock/disdockd.json)" = 600 ] || fail "config readable by others"
grep -q "$SECRET" /etc/disdock/disdockd.json && fail "secret stored in clear"
wait_api

step "re-install keeps the access"
sh "$HERE/install.sh" --binary "$BIN" > "$OUT"
grep -q DISDOCK_CLIENT_SECRET "$OUT" && fail "update created a new access"
wait_api

step "auth"
code="$(curl -s -o /dev/null -w '%{http_code}' "$API/api/servers")"
[ "$code" = 401 ] || fail "unauthenticated request got $code"
TOKEN="$(curl -fsS -d grant_type=client_credentials -d "client_id=$ID" -d "client_secret=$SECRET" "$API/oauth2/token" | sed -n 's/.*"access_token":"\([0-9a-f]*\)".*/\1/p')"
[ -n "$TOKEN" ] || fail "no token"
call() { curl -fsS -H "Authorization: Bearer $TOKEN" "$@"; }

step "second access for another PC (what the setup guide does when the agent is already installed)"
disdockd client add -name 'Disdock PC2' > "$OUT" && agent_restart
ID2="$(sed -n 's/^DISDOCK_CLIENT_ID=//p' "$OUT")"
SECRET2="$(sed -n 's/^DISDOCK_CLIENT_SECRET=//p' "$OUT")"
[ -n "$ID2" ] && [ -n "$SECRET2" ] && [ "$ID2" != "$ID" ] || fail "client add did not print a new access"
wait_api
for pair in "$ID:$SECRET" "$ID2:$SECRET2"; do
  curl -fsS -o /dev/null -d grant_type=client_credentials -d "client_id=${pair%%:*}" -d "client_secret=${pair#*:}" "$API/oauth2/token" || fail "an access stopped working after client add"
done
TOKEN="$(curl -fsS -d grant_type=client_credentials -d "client_id=$ID" -d "client_secret=$SECRET" "$API/oauth2/token" | sed -n 's/.*"access_token":"\([0-9a-f]*\)".*/\1/p')"

step "create bot"
BOT="$(call -H 'Content-Type: application/json' -d '{"name":"E2E bot","runtime":"custom","start":"sh main.sh","install":"echo installing as $(id -un) && touch installed.flag"}' "$API/api/servers" | sed -n 's/.*"id":"\([a-z0-9]*\)".*/\1/p')"
[ -n "$BOT" ] || fail "no bot id"
id "dd-$BOT" >/dev/null || fail "bot user missing"

step "files and variables"
cat > /tmp/e2e-main.sh <<'BOTSCRIPT'
echo "bot ready as $(id -un) token=${DISCORD_TOKEN:-none} prefix=$PREFIX"
if cat /etc/disdock/disdockd.json >/dev/null 2>&1; then echo "LEAK config readable"; else echo "config protected"; fi
if touch /usr/local/bin/x 2>/dev/null; then echo "LEAK system writable"; else echo "system read-only"; fi
if cat ../env >/dev/null 2>&1; then echo "LEAK env readable"; else echo "env protected"; fi
touch data.txt && echo "app folder writable"
sleep 3600
BOTSCRIPT
call -X PUT --data-binary @/tmp/e2e-main.sh "$API/api/servers/$BOT/file/main.sh" >/dev/null
call -H 'Content-Type: application/json' -d '{"DISCORD_TOKEN":"e2e-token","PREFIX":"!"}' "$API/api/servers/$BOT/data" >/dev/null
call "$API/api/servers/$BOT/file/" | grep -q '"name":"main.sh"' || fail "file not listed"
[ "$(stat -c %U /var/lib/disdock/bots/$BOT/app/main.sh)" = "dd-$BOT" ] || fail "file not owned by the bot user"
code="$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $TOKEN" "$API/api/servers/$BOT/file/..%2Fenv")"
[ "$code" != 200 ] || fail "path traversal returned 200"
ln -s /etc/disdock/disdockd.json "/var/lib/disdock/bots/$BOT/app/leak"
code="$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $TOKEN" "$API/api/servers/$BOT/file/leak")"
[ "$code" != 200 ] || fail "symlink escape returned 200"
rm "/var/lib/disdock/bots/$BOT/app/leak"

step "install command"
call -X POST "$API/api/servers/$BOT/install" >/dev/null
for i in $(seq 1 30); do
  call "$API/api/servers/$BOT/status" | grep -q '"installing":false' && break
  sleep 1
done
[ -f "/var/lib/disdock/bots/$BOT/app/installed.flag" ] || fail "install command did not run"
[ "$(stat -c %U /var/lib/disdock/bots/$BOT/app/installed.flag)" = "dd-$BOT" ] || fail "install did not run as the bot user"

step "start"
call -X POST "$API/api/servers/$BOT/start" >/dev/null
for i in $(seq 1 20); do
  call "$API/api/servers/$BOT/console?time=0" > "$OUT"
  grep -q "app folder writable" "$OUT" && break
  sleep 1
done
cat "$OUT"; echo
call "$API/api/servers/$BOT/status" | grep -q '"running":true' || fail "bot not running"
grep -q "bot ready as dd-$BOT token=e2e-token prefix=!" "$OUT" || fail "bot did not get its user or variables"
grep -q "installing as dd-$BOT" "$OUT" || fail "install output missing from the console"
grep -q "LEAK" "$OUT" && fail "sandbox leak"
grep -q "config protected" "$OUT" && grep -q "system read-only" "$OUT" && grep -q "env protected" "$OUT" || fail "sandbox checks incomplete"
bot_enabled "$BOT" || fail "started bot not enabled at boot"
bot_process "$BOT" || fail "no process runs as the bot user"
if [ "$INIT" = openrc ] && [ -d /sys/fs/cgroup/disdock ]; then
  [ "$(cat "/sys/fs/cgroup/disdock/disdock-bot-$BOT/memory.max")" = 536870912 ] || fail "512M memory limit not applied"
  grep -q "^100000 100000" "/sys/fs/cgroup/disdock/disdock-bot-$BOT/cpu.max" || fail "100% CPU limit not applied"
  echo "cgroup limits applied"
fi
sleep 2
call "$API/api/servers/$BOT/stats" | grep -q '"memory":[1-9]' || fail "no memory figure"

step "template: Node.js bot installed in its sandbox"
call "$API/api/templates" > "$OUT"
for t in node typescript python go rust; do grep -q "\"id\":\"$t\"" "$OUT" || fail "template $t not listed"; done
TPL="$(call -H 'Content-Type: application/json' -d '{"template":"node","name":"Template bot"}' "$API/api/servers" | sed -n 's/.*"id":"\([a-z0-9]*\)".*/\1/p')"
[ -n "$TPL" ] || fail "no template bot id"
[ -f "/var/lib/disdock/bots/$TPL/app/package-lock.json" ] || fail "template files not copied"
call "$API/api/servers/$TPL/data" | grep -q GUILD_ID || fail "template variables missing"
if command -v npm >/dev/null 2>&1; then
  call -X POST "$API/api/servers/$TPL/install" >/dev/null
  for i in $(seq 1 120); do
    call "$API/api/servers/$TPL/status" | grep -q '"installing":false' && break
    sleep 1
  done
  [ -d "/var/lib/disdock/bots/$TPL/app/node_modules/discord.js" ] || { call "$API/api/servers/$TPL/console?time=0"; fail "npm ci did not install discord.js"; }
  call -X POST "$API/api/servers/$TPL/start" >/dev/null
  for i in $(seq 1 20); do
    call "$API/api/servers/$TPL/console?time=0" > "$OUT"
    grep -q "DISCORD_TOKEN is not set" "$OUT" && break
    sleep 1
  done
  grep -q "DISCORD_TOKEN is not set" "$OUT" || { cat "$OUT"; fail "template bot did not start"; }
  call -X POST "$API/api/servers/$TPL/stop" >/dev/null
else
  echo "npm not installed: install step skipped"
fi
call -X DELETE "$API/api/servers/$TPL" >/dev/null

step "GitHub deployment from a real public repository"
GH="$(call -H 'Content-Type: application/json' -d '{"name":"GitHub bot","start":"sleep 3600"}' "$API/api/servers" | sed -n 's/.*"id":"\([a-z0-9]*\)".*/\1/p')"
[ -n "$GH" ] || fail "no bot id"
call -X PUT -H 'Content-Type: application/json' -d '{"repo":"fpvs60/disdock","branch":"main","auto":false}' "$API/api/servers/$GH/source" | grep -q '"linked":true' || fail "link refused"
call -X POST "$API/api/servers/$GH/deploy" >/dev/null
for i in $(seq 1 90); do
  call "$API/api/servers/$GH/source" > "$OUT"
  grep -q '"deploying":false' "$OUT" && grep -q '"status":"success"' "$OUT" && break
  grep -q '"status":"failed"' "$OUT" && { cat "$OUT"; fail "deployment failed"; }
  sleep 1
done
EXPECTED="$(git ls-remote https://github.com/fpvs60/disdock refs/heads/main | cut -f1)"
grep -q "\"deployed\":\"$EXPECTED\"" "$OUT" || { cat "$OUT"; fail "deployed commit is not the branch head"; }
[ -f "/var/lib/disdock/bots/$GH/app/daemon/go.mod" ] || fail "repository files not written"
[ "$(stat -c %U /var/lib/disdock/bots/$GH/app/daemon/go.mod)" = "dd-$GH" ] || fail "deployed files not owned by the bot user"
[ ! -e "/var/lib/disdock/bots/$GH/app/.git" ] || fail ".git written into the bot folder"
[ "$(stat -c %a /var/lib/disdock/bots/$GH/github-token 2>/dev/null || echo none)" = none ] || fail "token file created for a public repository"
call -X DELETE "$API/api/servers/$GH" >/dev/null

step "metrics"
disdockd metrics -once | grep -q '"schema":1' || fail "metrics"

step "stop and delete"
call -X POST "$API/api/servers/$BOT/stop" >/dev/null
sleep 2
call "$API/api/servers/$BOT/status" | grep -q '"running":false' || fail "bot still running"
call -X DELETE "$API/api/servers/$BOT" >/dev/null
[ ! -e "/var/lib/disdock/bots/$BOT" ] || fail "bot folder kept"
bot_unit "$BOT" && fail "unit kept"
id "dd-$BOT" >/dev/null 2>&1 && fail "bot user kept"

step "uninstall keeps bot files, purge removes everything"
KEEP="$(call -H 'Content-Type: application/json' -d '{"name":"Kept bot","start":"sleep 3600"}' "$API/api/servers" | sed -n 's/.*"id":"\([a-z0-9]*\)".*/\1/p')"
call -X POST "$API/api/servers/$KEEP/start" >/dev/null
sleep 2
bot_process "$KEEP" || fail "bot to keep did not start"
sh "$HERE/install.sh" --uninstall
agent_active && fail "agent still running after uninstall"
sleep 1; bot_process "$KEEP" && fail "bot still running after uninstall"
[ ! -e /usr/local/bin/disdockd ] && [ ! -e "/etc/systemd/system/disdock-bot-$KEEP.service" ] && [ ! -e /etc/init.d/disdockd ] || fail "agent or bot unit left after uninstall"
[ -d "/var/lib/disdock/bots/$KEEP/app" ] && [ -f /etc/disdock/disdockd.json ] && id "dd-$KEEP" >/dev/null 2>&1 || fail "uninstall removed data that should be kept"
sh "$HERE/install.sh" --uninstall --purge
[ ! -e /var/lib/disdock ] && [ ! -e /etc/disdock ] || fail "purge left data behind"
id "dd-$KEEP" >/dev/null 2>&1 && fail "purge left the bot user"

echo "PASS: disdockd end-to-end on $(uname -sr) ($INIT)"
