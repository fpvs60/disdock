#!/bin/sh
# Install or update disdockd, the Disdock agent, on a Linux server with systemd.
#
#   curl -fsSLO https://github.com/fpvs60/disdock/releases/latest/download/install.sh
#   sudo sh install.sh                 # latest release
#   sudo sh install.sh --version v0.2.0
#   sudo sh install.sh --binary ./disdockd   # local build, no download
#   sudo sh install.sh --runtimes git,node,python,go,rust   # also install bot languages (apt or dnf)
#   sudo sh install.sh --uninstall           # remove the agent and bot services, keep bot files and settings
#   sudo sh install.sh --uninstall --purge   # also delete bot files, bot users and the agent settings
#
# On first install it prints DISDOCK_CLIENT_ID / DISDOCK_CLIENT_SECRET: paste them in Disdock → Settings.
set -eu

REPO="fpvs60/disdock"
VERSION="latest"
BINARY=""
LISTEN="127.0.0.1:7745"
RUNTIMES=""
UNINSTALL=""
PURGE=""

while [ $# -gt 0 ]; do
  case "$1" in
    --version) VERSION="$2"; shift 2 ;;
    --binary) BINARY="$2"; shift 2 ;;
    --listen) LISTEN="$2"; shift 2 ;;
    --runtimes) RUNTIMES="$2"; shift 2 ;;
    --uninstall) UNINSTALL=1; shift ;;
    --purge) PURGE=1; shift ;;
    -h|--help) sed -n '2,13p' "$0"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

fail() { echo "disdockd install: $*" >&2; exit 1; }

[ "$(id -u)" -eq 0 ] || fail "run it with sudo"
command -v systemctl >/dev/null 2>&1 || fail "systemd is required"
command -v useradd >/dev/null 2>&1 || fail "useradd is required"
[ -z "$PURGE" ] || [ -n "$UNINSTALL" ] || fail "--purge only goes with --uninstall"

if [ -n "$UNINSTALL" ]; then
  echo "Stopping the agent and the bots…"
  systemctl disable --now disdockd >/dev/null 2>&1 || true
  for unit in /etc/systemd/system/disdock-bot-*.service; do
    [ -e "$unit" ] || continue
    name="$(basename "$unit")"
    systemctl disable --now "$name" >/dev/null 2>&1 || true
    rm -f "$unit"
  done
  rm -f /etc/systemd/system/disdockd.service /usr/local/bin/disdockd
  systemctl daemon-reload
  if [ -n "$PURGE" ]; then
    for dir in /var/lib/disdock/bots/*/; do
      [ -d "$dir" ] || continue
      user="dd-$(basename "$dir")"
      id "$user" >/dev/null 2>&1 && userdel "$user" >/dev/null 2>&1 || true
    done
    rm -rf /var/lib/disdock /etc/disdock
    echo "disdockd removed, with all bot files, bot users and settings."
  else
    echo "disdockd removed. Bot files are kept in /var/lib/disdock and settings in /etc/disdock (delete them with --uninstall --purge)."
  fi
  exit 0
fi

# Languages for the bot templates, from the distribution packages.
if [ -n "$RUNTIMES" ]; then
  if command -v apt-get >/dev/null 2>&1; then PM=apt; elif command -v dnf >/dev/null 2>&1; then PM=dnf; else fail "no apt-get or dnf: install the languages yourself"; fi
  PKGS=""
  for r in $(echo "$RUNTIMES" | tr ',' ' '); do
    case "$PM:$r" in
      *:git) PKGS="$PKGS git" ;;
      apt:node) PKGS="$PKGS nodejs npm" ;;
      dnf:node) PKGS="$PKGS nodejs npm" ;;
      apt:python) PKGS="$PKGS python3 python3-venv" ;;
      dnf:python) PKGS="$PKGS python3 python3-pip" ;;
      apt:go) PKGS="$PKGS golang-go" ;;
      dnf:go) PKGS="$PKGS golang" ;;
      *:rust) PKGS="$PKGS cargo" ;;
      *) fail "unknown runtime $r (expected git, node, python, go, rust)" ;;
    esac
  done
  echo "Installing:$PKGS"
  if [ "$PM" = apt ]; then
    DEBIAN_FRONTEND=noninteractive apt-get update -qq
    DEBIAN_FRONTEND=noninteractive apt-get install -y -qq $PKGS >/dev/null
  else
    dnf install -y -q $PKGS
  fi
  echo "Languages installed."
fi

case "$(uname -m)" in
  x86_64|amd64) ARCH=amd64 ;;
  aarch64|arm64) ARCH=arm64 ;;
  *) fail "unsupported architecture $(uname -m)" ;;
esac

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

if [ -n "$BINARY" ]; then
  cp "$BINARY" "$WORK/disdockd"
else
  command -v curl >/dev/null 2>&1 || fail "curl is required"
  if [ "$VERSION" = "latest" ]; then
    BASE="https://github.com/$REPO/releases/latest/download"
  else
    BASE="https://github.com/$REPO/releases/download/$VERSION"
  fi
  echo "Downloading disdockd ($ARCH)…"
  curl -fsSL "$BASE/disdockd-linux-$ARCH" -o "$WORK/disdockd"
  curl -fsSL "$BASE/disdockd-linux-$ARCH.sha256" -o "$WORK/disdockd.sha256"
  EXPECTED="$(cut -d' ' -f1 "$WORK/disdockd.sha256")"
  ACTUAL="$(sha256sum "$WORK/disdockd" | cut -d' ' -f1)"
  [ -n "$EXPECTED" ] && [ "$EXPECTED" = "$ACTUAL" ] || fail "checksum mismatch: download refused"
fi

chmod 0755 "$WORK/disdockd"
"$WORK/disdockd" version >/dev/null || fail "the binary does not run on this server"
install -m 0755 "$WORK/disdockd" /usr/local/bin/disdockd.new
mv -f /usr/local/bin/disdockd.new /usr/local/bin/disdockd

install -d -m 0700 /etc/disdock
install -d -m 0711 /var/lib/disdock

if [ ! -f /etc/disdock/disdockd.json ]; then
  echo "First install: creating the app access."
  /usr/local/bin/disdockd init -listen "$LISTEN"
fi

cat > /etc/systemd/system/disdockd.service <<'UNIT'
# Managed by the disdockd installer.
[Unit]
Description=Disdock agent (Discord bots)
Documentation=https://github.com/fpvs60/disdock
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
ExecStart=/usr/local/bin/disdockd serve
Restart=always
RestartSec=3
# Runs as root to create bot users and services; it only listens on 127.0.0.1.
ProtectHome=yes
PrivateTmp=yes
ProtectKernelModules=yes
ProtectKernelLogs=yes
ProtectClock=yes
LockPersonality=yes

[Install]
WantedBy=multi-user.target
UNIT

systemctl daemon-reload
systemctl enable disdockd >/dev/null 2>&1
systemctl restart disdockd

for i in 1 2 3 4 5 6 7 8 9 10; do
  if systemctl is-active --quiet disdockd; then
    echo "disdockd $(/usr/local/bin/disdockd version | cut -d" " -f2) is running."
    exit 0
  fi
  sleep 1
done
journalctl -u disdockd -n 20 --no-pager >&2 || true
fail "the service did not start"
