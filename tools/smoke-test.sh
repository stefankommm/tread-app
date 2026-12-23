#!/bin/sh
# Starts a built Tread.app without a window, in demo mode on a data folder of its own, and checks that it answers, that it
# serves its page, and that it loads a driver from the drivers folder. Your data and your treadmill are not touched.
#   tools/smoke-test.sh [dist/Tread.app]
# Needs the sample driver: dotnet build samples/Tread.Drivers.Sample
set -eu
cd "$(dirname "$0")/.."
app="${1:-dist/Tread.app}"
sample=$(ls samples/Tread.Drivers.Sample/bin/*/net10.0/Tread.Drivers.Sample.dll 2>/dev/null | head -n 1)
[ -n "$sample" ] || { echo "Build the sample driver first: dotnet build samples/Tread.Drivers.Sample" >&2; exit 2; }

data=$(mktemp -d)
url=http://127.0.0.1:5799
pid=
# Gone, not only told to go: until then it holds the disk image it may have been started from, and writes to the folder.
stop() { [ -z "$pid" ] || { kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; }; rm -rf "$data"; }
trap stop EXIT
mkdir "$data/drivers"
cp "$sample" "$data/drivers/"

"$app/Contents/MacOS/Tread" --no-window --demo --no-sound --data-dir "$data" --access-token smoke \
  --Tread:Listen="$url" --Tread:Bluetooth=false --Tread:TrotFolder="$data/no-trot" > "$data/out.txt" 2>&1 &
pid=$!

fail() { echo "FAILED: $1" >&2; cat "$data/out.txt" "$data/tread.log" >&2 2>/dev/null || true; exit 1; }
# The first start makes 120 days of demo history.
tries=0
until curl -fsS "$url/api/v1/today" > "$data/today.json" 2>/dev/null; do
  kill -0 "$pid" 2>/dev/null || fail "the app quit"
  tries=$((tries + 1)); [ "$tries" -lt 60 ] || fail "no answer within a minute"
  sleep 1
done
curl -fsS "$url/" | grep -q '<div id="root"' || fail "the page is not in the app"
curl -fsS -H "X-Tread-Access: smoke" "$url/api/devices" > "$data/devices.json" || fail "the devices are not answered"
for id in urevo ftms simulator sample; do
  grep -q "\"id\":\"$id\"" "$data/devices.json" || fail "the driver \"$id\" is not loaded"
done
echo "OK: $app answers, serves its page and loads the built-in drivers and one from the drivers folder."
