#!/bin/sh
# Starts the demo as a menu bar app only (--start-hidden), checks after 3 s that no window came up, then ends it with
# SIGTERM, which must quit through MacApp.Terminating. $1 = output folder.
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:?output folder}"
mkdir -p "$out"
rm -f "$out/hidden.log"
dotnet build "$here/MacShellDemo.csproj" -c Release --nologo -v q > "$out/build.log"
"$here/bin/Release/net10.0/MacShellDemo" --start-hidden --log "$out/hidden.log" > /dev/null 2> "$out/hidden.stderr" &
pid=$!
sleep 3
# The window list of the process, from the window server (no permission needed for the names-free fields).
osascript -l JavaScript -e "ObjC.import('CoreGraphics'); const l = ObjC.castRefToObject(\$.CGWindowListCopyWindowInfo(1, 0)); \
  const mine = []; for (let i = 0; i < l.count; i++) { const w = l.objectAtIndex(i); if (w.objectForKey('kCGWindowOwnerPID').js == $pid) mine.push('layer ' + w.objectForKey('kCGWindowLayer').js + ' ' + JSON.stringify(ObjC.deepUnwrap(w.objectForKey('kCGWindowBounds')))); } \
  'on-screen windows of the demo: ' + (mine.length ? mine.join('; ') : 'none')" >> "$out/hidden.log" 2>&1 || true
kill -TERM $pid
for i in 1 2 3 4 5 6 7 8 9 10; do kill -0 $pid 2>/dev/null || break; sleep 0.5; done
if kill -0 $pid 2>/dev/null; then echo "still alive after SIGTERM: killed" >> "$out/hidden.log"; kill -9 $pid; else wait $pid; echo "exit=$?" >> "$out/hidden.log"; fi
cat "$out/hidden.log"
