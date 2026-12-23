#!/bin/sh
# Builds the demo and runs its self-test once. $1 = output folder (log + snapshots), further arguments go to the demo
# (--fullscreen, --traffic-lights 20,20, --title-bar standard|inset|tall, --start-hidden).
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:?output folder}"
shift
mkdir -p "$out"
rm -f "$out"/*.png "$out"/run.log
dotnet build "$here/MacShellDemo.csproj" -c Release --nologo -v q > "$out/build.log"
set +e
"$here/bin/Release/net10.0/MacShellDemo" --selftest --log "$out/run.log" --shots "$out" "$@" > /dev/null 2> "$out/stderr.log"
echo "exit=$?" >> "$out/stderr.log"
grep -E "PASS|FAIL|RESULT|WATCHDOG|EXCEPTION" "$out/run.log"
tail -1 "$out/stderr.log"
