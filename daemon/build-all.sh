#!/bin/sh
# Builds disdockd for every Linux processor install.sh knows, with a .sha256 file next to each.
#   sh build-all.sh OUT_DIR VERSION
set -eu
OUT="${1:?usage: sh build-all.sh OUT_DIR VERSION}"
VERSION="${2:?usage: sh build-all.sh OUT_DIR VERSION}"
mkdir -p "$OUT"
# name  GOARCH  GOARM
for target in "amd64 amd64 -" "arm64 arm64 -" "armv7 arm 7" "armv6 arm 6" "386 386 -" "riscv64 riscv64 -"; do
  set -- $target
  name="disdockd-linux-$1"
  if [ "$3" = - ]; then
    CGO_ENABLED=0 GOOS=linux GOARCH="$2" go build -trimpath -ldflags "-s -w -X main.Version=$VERSION" -o "$OUT/$name" .
  else
    CGO_ENABLED=0 GOOS=linux GOARCH="$2" GOARM="$3" go build -trimpath -ldflags "-s -w -X main.Version=$VERSION" -o "$OUT/$name" .
  fi
  (cd "$OUT" && sha256sum "$name" > "$name.sha256")
  echo "built $name"
done
