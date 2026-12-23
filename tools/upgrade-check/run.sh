#!/bin/sh
# Copies a Tread database, upgrades the copy with the app's own migrations (headless, no window, no Bluetooth) and prints
# its walks and days before and after. The database given is only read, to copy it; the copy is left for a look.
#   tools/upgrade-check/run.sh "$HOME/Library/Application Support/Tread-HardwareTest/tread.db" [--into /tmp/somewhere]
# Exit code 0 when every walk and day came through the same and the original is byte for byte as it was.
set -e
cd "$(dirname "$0")/../.."
exec dotnet run --project tools/upgrade-check -- "$@"
