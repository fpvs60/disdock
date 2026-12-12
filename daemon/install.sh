#!/bin/sh
# Install or update disdockd, the Disdock agent, on a Linux server (systemd or OpenRC).
# Processors: x86-64, ARM64, ARMv7, ARMv6, x86 (32-bit), RISC-V 64.
#
#   curl -fsSLO https://github.com/fpvs60/disdock/releases/latest/download/install.sh   (or wget)
#   sudo sh install.sh                 # latest release
#   sudo sh install.sh --version v0.2.0
#   sudo sh install.sh --binary ./disdockd   # local build, no download
#   sudo sh install.sh --runtimes git,node,python,go,rust   # also install bot languages (apt, dnf, apk, pacman or zypper)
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
    -h|--help) sed -n '2,14p' "$0"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

fail() { echo "disdockd install: $*" >&2; exit 1; }

[ "$(id -u)" -eq 0 ] || fail "run it as root (sudo or doas)"
[ -z "$PURGE" ] || [ -n "$UNINSTALL" ] || fail "--purge only goes with --uninstall"

# Init system: systemd keeps each bot in a sandboxed unit; with OpenRC the agent supervises the bots.
if [ -d /run/systemd/system ] && command -v systemctl >/dev/null 2>&1; then
  INIT=systemd
elif command -v openrc-run >/dev/null 2>&1 || [ -x /sbin/openrc-run ]; then
  INIT=openrc
else
  fail "no supported init system: systemd or OpenRC is required"
fi
command -v useradd >/dev/null 2>&1 || command -v adduser >/dev/null 2>&1 || fail "useradd or adduser is required"

remove_users() {
  for dir in /var/lib/disdock/bots/*/; do
    [ -d "$dir" ] || continue
    user="dd-$(basename "$dir")"
    id "$user" >/dev/null 2>&1 || continue
    if command -v userdel >/dev/null 2>&1; then userdel "$user" >/dev/null 2>&1 || true
    else deluser "$user" >/dev/null 2>&1 || true; delgroup "$user" >/dev/null 2>&1 || true; fi
  done
}

if [ -n "$UNINSTALL" ]; then
  echo "Stopping the agent and the bots…"
  if [ "$INIT" = systemd ]; then
    systemctl disable --now disdockd >/dev/null 2>&1 || true
    for unit in /etc/systemd/system/disdock-bot-*.service; do
      [ -e "$unit" ] || continue
      name="$(basename "$unit")"
      systemctl disable --now "$name" >/dev/null 2>&1 || true
      rm -f "$unit"
    done
    rm -f /etc/systemd/system/disdockd.service
    systemctl daemon-reload
  else
    # The agent stops its bots when it stops.
    rc-service disdockd stop >/dev/null 2>&1 || true
    rc-update del disdockd default >/dev/null 2>&1 || true
    rm -f /etc/init.d/disdockd
  fi
  rm -f /usr/local/bin/disdockd
  if [ -n "$PURGE" ]; then
    remove_users
    rm -rf /var/lib/disdock /etc/disdock /var/log/disdockd.log
    echo "disdockd removed, with all bot files, bot users and settings."
  else
    echo "disdockd removed. Bot files are kept in /var/lib/disdock and settings in /etc/disdock (delete them with --uninstall --purge)."
  fi
  exit 0
fi

# Languages for the bot templates, from the distribution packages.
if [ -n "$RUNTIMES" ]; then
  if command -v apt-get >/dev/null 2>&1; then PM=apt
  elif command -v dnf >/dev/null 2>&1; then PM=dnf
  elif command -v apk >/dev/null 2>&1; then PM=apk
  elif command -v pacman >/dev/null 2>&1; then PM=pacman
  elif command -v zypper >/dev/null 2>&1; then PM=zypper
  else fail "no supported package manager (apt, dnf, apk, pacman, zypper): install the languages yourself"; fi
  PKGS=""
  for r in $(echo "$RUNTIMES" | tr ',' ' '); do
    case "$PM:$r" in
      *:git) PKGS="$PKGS git" ;;
      zypper:node) PKGS="$PKGS nodejs-default npm-default" ;;
      *:node) PKGS="$PKGS nodejs npm" ;;
      apt:python) PKGS="$PKGS python3 python3-venv" ;;
      dnf:python) PKGS="$PKGS python3 python3-pip" ;;
      apk:python) PKGS="$PKGS python3 py3-pip" ;;
      pacman:python) PKGS="$PKGS python python-pip" ;;
      zypper:python) PKGS="$PKGS python3 python3-pip" ;;
      apt:go) PKGS="$PKGS golang-go" ;;
      dnf:go) PKGS="$PKGS golang" ;;
      *:go) PKGS="$PKGS go" ;;
      pacman:rust) PKGS="$PKGS rust" ;;
      apk:rust) PKGS="$PKGS cargo build-base" ;;
      *:rust) PKGS="$PKGS cargo" ;;
      *) fail "unknown runtime $r (expected git, node, python, go, rust)" ;;
    esac
  done
  echo "Installing:$PKGS"
  case "$PM" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get update -qq
         DEBIAN_FRONTEND=noninteractive apt-get install -y -qq $PKGS >/dev/null ;;
    dnf) dnf install -y -q $PKGS ;;
    apk) apk add --no-cache -q $PKGS ;;
    pacman) pacman -Sy --noconfirm --needed $PKGS >/dev/null ;;
    zypper) zypper --non-interactive --quiet install $PKGS ;;
  esac
  echo "Languages installed."
fi

case "$(uname -m)" in
  x86_64|amd64) ARCH=amd64 ;;
  aarch64|arm64) ARCH=arm64 ;;
  armv7*|armv8l) ARCH=armv7 ;;
  armv6*) ARCH=armv6 ;;
  i386|i486|i586|i686|x86) ARCH=386 ;;
  riscv64) ARCH=riscv64 ;;
  *) fail "unsupported processor $(uname -m)" ;;
esac

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

download() { # URL FILE
  if command -v curl >/dev/null 2>&1; then curl -fsSL "$1" -o "$2"
  elif command -v wget >/dev/null 2>&1; then wget -q -O "$2" "$1"
  else fail "curl or wget is required"; fi
}

if [ -n "$BINARY" ]; then
  cp "$BINARY" "$WORK/disdockd"
else
  if [ "$VERSION" = "latest" ]; then
    BASE="https://github.com/$REPO/releases/latest/download"
  else
    BASE="https://github.com/$REPO/releases/download/$VERSION"
  fi
  echo "Downloading disdockd (linux-$ARCH)…"
  download "$BASE/disdockd-linux-$ARCH" "$WORK/disdockd"
  download "$BASE/disdockd-linux-$ARCH.sha256" "$WORK/disdockd.sha256"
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

if [ "$INIT" = systemd ]; then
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
else
  cat > /etc/init.d/disdockd <<'RC'
#!/sbin/openrc-run
# Managed by the disdockd installer. The agent runs as root to create bot users and supervises
# the bots itself; it only listens on 127.0.0.1.
name="disdockd"
description="Disdock agent (Discord bots)"
command="/usr/local/bin/disdockd"
command_args="serve"
supervisor="supervise-daemon"
respawn_delay=3
output_log="/var/log/disdockd.log"
error_log="/var/log/disdockd.log"

depend() {
  need net
  after firewall
}
RC
  chmod 0755 /etc/init.d/disdockd
  rc-update add disdockd default >/dev/null 2>&1 || true
  rc-service disdockd restart >/dev/null 2>&1 || rc-service disdockd start >/dev/null
  [ -f /sys/fs/cgroup/cgroup.controllers ] || echo "Note: bot memory and CPU limits need cgroup v2 (rc_cgroup_mode=\"unified\" in /etc/rc.conf, then reboot)."
fi

running() {
  if [ "$INIT" = systemd ]; then systemctl is-active --quiet disdockd; else rc-service disdockd status >/dev/null 2>&1; fi
}
for i in 1 2 3 4 5 6 7 8 9 10; do
  if running; then
    echo "disdockd $(/usr/local/bin/disdockd version | cut -d" " -f2) is running ($INIT, linux-$ARCH)."
    exit 0
  fi
  sleep 1
done
if [ "$INIT" = systemd ]; then journalctl -u disdockd -n 20 --no-pager >&2 || true; else tail -n 20 /var/log/disdockd.log >&2 || true; fi
fail "the service did not start"
