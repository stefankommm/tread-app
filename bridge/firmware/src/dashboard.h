// The bridge's own page, served at http://tread-bridge.local/ . One file, no build step, nothing loaded from
// elsewhere: it must work on a network without internet.
#pragma once

static const char kDashboard[] = R"HTML(<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Tread Bridge</title>
<style>
:root{
  --bg:#f6f6f4;--card:#fff;--line:#e6e5e1;--text:#1c1c1a;--soft:#6f6e69;--faint:#a3a29c;
  --field:#fff;--accent:#1c1c1a;--on-accent:#fff;--good:#1f8a4c;--good-bg:#e6f4ea;--warn:#a15c00;--warn-bg:#fdf0d8;
  --bad:#b3261e;--bad-bg:#fce8e6;--idle-bg:#eeeeeb;--radius:12px;
}
:root:not([data-theme="light"]){color-scheme:light dark}
@media (prefers-color-scheme:dark){:root:not([data-theme="light"]){
  --bg:#131312;--card:#1c1c1a;--line:#2c2c29;--text:#ededeb;--soft:#a3a29c;--faint:#6f6e69;
  --field:#131312;--accent:#ededeb;--on-accent:#131312;--good:#5fc98a;--good-bg:#173323;--warn:#e8b25a;--warn-bg:#3a2c10;
  --bad:#f08a82;--bad-bg:#3d1a17;--idle-bg:#262624;
}}
*{box-sizing:border-box}
html{font:14px/1.45 ui-sans-serif,system-ui,-apple-system,"Segoe UI",sans-serif;font-variant-numeric:tabular-nums}
body{margin:0;background:var(--bg);color:var(--text)}
main{max-width:760px;margin:0 auto;padding:20px 16px 56px}
header{display:flex;align-items:center;gap:12px;margin:4px 0 20px}
header h1{font-size:18px;font-weight:500;margin:0;flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
header small{color:var(--soft);font-size:12px}
.chain{display:flex;align-items:center;gap:6px;flex-wrap:wrap;margin-bottom:16px}
.chain .sep{color:var(--faint)}
.pill{display:inline-flex;align-items:center;gap:6px;padding:3px 10px;border-radius:999px;font-size:12px;background:var(--idle-bg);color:var(--soft);white-space:nowrap}
.pill::before{content:"";width:6px;height:6px;border-radius:50%;background:currentColor}
.pill.good{background:var(--good-bg);color:var(--good)}
.pill.warn{background:var(--warn-bg);color:var(--warn)}
.pill.bad{background:var(--bad-bg);color:var(--bad)}
section{background:var(--card);border:1px solid var(--line);border-radius:var(--radius);padding:16px;margin-bottom:12px}
section h2{font-size:15px;font-weight:500;margin:0 0 2px}
section>p.sub{margin:0 0 14px;color:var(--soft);font-size:13px}
.live{display:grid;grid-template-columns:1.3fr 1fr 1fr;gap:16px 12px;align-items:end}
.live .big b{font-size:56px;line-height:1;font-weight:600;letter-spacing:-.02em}
.stat span,.big span{display:block;color:var(--soft);font-size:12px;margin-bottom:2px}
.stat b{font-size:24px;font-weight:600}
.stat i,.big i{font-style:normal;color:var(--soft);font-size:13px;font-weight:400;margin-left:3px}
.note{margin:12px 0 0;padding:8px 10px;border-radius:8px;font-size:13px;background:var(--warn-bg);color:var(--warn)}
.note.bad{background:var(--bad-bg);color:var(--bad)}
.note:empty{display:none}
dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 16px;margin:0 0 14px;font-size:13px}
dt{color:var(--soft)}dd{margin:0;min-width:0;overflow-wrap:anywhere}
form{display:grid;gap:10px;margin:0}
.row{display:grid;grid-template-columns:1fr 1fr;gap:10px}
label{display:grid;gap:4px;font-size:12px;color:var(--soft)}
input,select{font:inherit;font-size:16px;color:var(--text);background:var(--field);border:1px solid var(--line);border-radius:8px;height:40px;padding:0 10px;width:100%;min-width:0}
@media (pointer:fine){input,select{font-size:14px;height:32px}button{height:32px}}
input:focus-visible,select:focus-visible,button:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
button{font:inherit;font-weight:500;height:40px;padding:0 14px;border-radius:8px;border:1px solid var(--line);background:var(--card);color:var(--text);cursor:pointer;white-space:nowrap}
button.primary{background:var(--accent);color:var(--on-accent);border-color:var(--accent)}
button:disabled{opacity:.5;cursor:default}
.actions{display:flex;gap:8px;flex-wrap:wrap;align-items:center}
.actions .grow{flex:1}
ul.found{list-style:none;margin:0 0 12px;padding:0;border:1px solid var(--line);border-radius:8px}
ul.found:empty{display:none}
ul.found li{display:flex;align-items:center;gap:10px;padding:8px 10px;border-top:1px solid var(--line)}
ul.found li:first-child{border-top:0}
ul.found .who{flex:1;min-width:0}
ul.found .who b{font-weight:500;display:block;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
ul.found .who small{color:var(--soft)}
pre{margin:0;font:12px/1.5 ui-monospace,SFMono-Regular,Menlo,monospace;color:var(--soft);white-space:pre-wrap;overflow-wrap:anywhere;max-height:220px;overflow:auto}
details summary{cursor:pointer;font-size:15px;font-weight:500}
details[open] summary{margin-bottom:10px}
#toast{position:fixed;left:50%;bottom:20px;transform:translateX(-50%);background:var(--accent);color:var(--on-accent);padding:8px 14px;border-radius:999px;font-size:13px;opacity:0;transition:opacity .2s;pointer-events:none;max-width:calc(100vw - 32px)}
#toast.on{opacity:1}
@media (max-width:520px){.live{grid-template-columns:1fr 1fr}.live .big{grid-column:1/-1}.row{grid-template-columns:1fr}}
</style>
</head>
<body>
<main>
<header>
  <h1 id="name">Tread Bridge</h1>
  <small id="meta"></small>
</header>

<div class="chain" aria-label="Where the readings go">
  <span class="pill" id="p-pad">Treadmill</span><span class="sep">&rarr;</span>
  <span class="pill" id="p-bridge">Bridge</span><span class="sep">&rarr;</span>
  <span class="pill" id="p-wifi">Wi-Fi</span><span class="sep">&rarr;</span>
  <span class="pill" id="p-tread">Tread</span>
</div>

<section>
  <h2 id="live-title">Treadmill</h2>
  <p class="sub" id="live-sub">No treadmill chosen yet.</p>
  <div class="live">
    <div class="big"><span>Speed</span><b id="v-speed">&ndash;</b><i>km/h</i></div>
    <div class="stat"><span>Steps</span><b id="v-steps">&ndash;</b></div>
    <div class="stat"><span>Time</span><b id="v-time">&ndash;</b></div>
    <div class="stat"><span>Distance</span><b id="v-dist">&ndash;</b><i>km</i></div>
    <div class="stat"><span>Energy</span><b id="v-kcal">&ndash;</b><i>kcal</i></div>
    <div class="stat"><span>Waiting for Tread</span><b id="v-queue">0</b><i id="v-queue-unit">readings</i></div>
  </div>
  <p class="note" id="pad-problem"></p>
</section>

<section>
  <h2>Treadmill</h2>
  <p class="sub">The bridge keeps the Bluetooth link to one treadmill. Close other apps connected to it first: a pad takes one connection at a time.</p>
  <dl id="pad-facts"></dl>
  <ul class="found" id="found"></ul>
  <div class="actions">
    <button class="primary" id="scan">Scan for treadmills</button>
    <button id="forget" hidden>Forget this treadmill</button>
    <span class="grow"></span>
  </div>
</section>

<section>
  <h2>Tread</h2>
  <p class="sub">Where readings are sent. In Tread, switch on receiving from the network; the address and the token are shown there.</p>
  <dl id="server-facts"></dl>
  <form id="f-server">
    <div class="row">
      <label>Address<input name="url" placeholder="ws://192.168.1.20:5742" autocomplete="off" autocapitalize="off" spellcheck="false"></label>
      <label>Token<input name="token" type="password" placeholder="unchanged" autocomplete="off"></label>
    </div>
    <div class="actions"><button class="primary">Save</button></div>
  </form>
  <p class="note" id="server-problem"></p>
</section>

<section>
  <h2>Wi-Fi</h2>
  <dl id="wifi-facts"></dl>
  <form id="f-wifi">
    <div class="row">
      <label>Network<input name="ssid" list="ssids" autocomplete="off" autocapitalize="off" spellcheck="false"><datalist id="ssids"></datalist></label>
      <label>Password<input name="pass" type="password" autocomplete="off"></label>
    </div>
    <div class="actions"><button class="primary">Join</button><button type="button" id="wifiscan">Look for networks</button></div>
  </form>
  <p class="note" id="wifi-problem"></p>
</section>

<section>
  <h2>Bridge</h2>
  <dl id="device-facts"></dl>
  <form id="f-device">
    <div class="row">
      <label>Name<input name="name" maxlength="32" autocomplete="off"></label>
      <label>Password for this page<input name="password" type="password" placeholder="unchanged" autocomplete="new-password"></label>
    </div>
    <div class="actions"><button class="primary">Save</button><button type="button" id="restart">Restart</button></div>
  </form>
</section>

<section>
  <details><summary>Log</summary><pre id="log"></pre></details>
</section>
</main>
<div id="toast" role="status"></div>

<script>
const $ = id => document.getElementById(id);
const esc = s => String(s ?? "").replace(/[&<>"]/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]));
const STATES = ["Not known", "Idle", "Starting", "Running", "Stopping", "Paused"];
let toastTimer, dirty = {}, last = null;

function toast(text) {
  $("toast").textContent = text;
  $("toast").classList.add("on");
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => $("toast").classList.remove("on"), 3000);
}

async function call(op, body) {
  try {
    const r = await fetch("/api/" + op, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body || {}) });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(j.message || "The bridge refused (" + r.status + ").");
    if (j.message) toast(j.message);
    refresh();
    return j;
  } catch (e) {
    toast(e.message || "The bridge did not answer.");
    return null;
  }
}

function pill(id, text, tone) {
  const el = $(id);
  el.textContent = text;
  el.className = "pill" + (tone ? " " + tone : "");
}

function facts(id, rows) {
  $(id).innerHTML = rows.filter(r => r[1] !== "" && r[1] != null).map(r => "<dt>" + esc(r[0]) + "</dt><dd>" + esc(r[1]) + "</dd>").join("");
}

function clock(seconds) {
  const h = Math.floor(seconds / 3600), m = Math.floor(seconds % 3600 / 60), s = seconds % 60;
  return (h ? h + ":" + String(m).padStart(2, "0") : m) + ":" + String(s).padStart(2, "0");
}

function ago(ms) {
  if (!ms) return "";
  const s = Math.max(0, Math.round((Date.now() - ms) / 1000));
  if (s < 90) return s + " s ago";
  if (s < 5400) return Math.round(s / 60) + " min ago";
  if (s < 129600) return Math.round(s / 3600) + " h ago";
  return Math.round(s / 86400) + " days ago";
}

function fill(form, values) {
  for (const [name, value] of Object.entries(values)) {
    const input = form.elements[name];
    if (input && !dirty[form.id + "." + name] && document.activeElement !== input) input.value = value ?? "";
  }
}

function render(s) {
  last = s;
  document.title = s.device.name;
  $("name").textContent = s.device.name;
  $("meta").textContent = "Firmware " + s.device.fw;

  const pad = s.pad, r = pad.reading, state = r ? r.state : 0;
  pill("p-pad", !pad.addr ? "No treadmill" : !pad.linked ? "Treadmill away" : STATES[state] === "Running" ? "Walking" : "Treadmill", !pad.addr ? "" : pad.linked ? "good" : "warn");
  pill("p-bridge", "Bridge", "good");
  pill("p-wifi", s.wifi.connected ? s.wifi.ssid : s.wifi.ap ? "Setup network" : "No Wi-Fi", s.wifi.connected ? "good" : "bad");
  pill("p-tread", !s.server.configured ? "Tread not set" : s.server.open ? "Tread recording" : s.server.connected ? "Tread connected" : "Tread away",
       !s.server.configured ? "" : s.server.connected ? "good" : "warn");

  $("live-title").textContent = pad.name || "Treadmill";
  $("live-sub").textContent = !pad.addr ? "No treadmill chosen yet. Scan below and choose yours."
    : !pad.linked ? "Not connected. The bridge keeps looking for it."
    : !r ? "Connected. Waiting for its first reading."
    : state === 2 && r.countdown >= 0 ? "Starting in " + r.countdown + " s" : STATES[state] || "";
  const session = r && state >= 2;
  $("v-speed").textContent = r && pad.linked ? r.speedKmh.toFixed(1) : "–";
  $("v-steps").textContent = session ? r.steps.toLocaleString() : "–";
  $("v-time").textContent = session ? clock(r.elapsedS) : "–";
  $("v-dist").textContent = session ? r.distanceKm.toFixed(2) : "–";
  $("v-kcal").textContent = session ? r.energyKcal.toFixed(1) : "–";
  $("v-queue").textContent = s.spool.pending.toLocaleString();
  $("v-queue-unit").textContent = s.spool.pending && s.spool.oldestMs ? "since " + ago(s.spool.oldestMs).replace(" ago", "") + " ago" : "readings";
  $("pad-problem").textContent = pad.addr && !pad.linked ? pad.problem : "";

  facts("pad-facts", [
    ["Chosen", pad.addr ? pad.name + " (" + pad.addr + ")" : "None"],
    ["Link", pad.addr ? (pad.linked ? "Connected, " + pad.rssi + " dBm" : "Not connected") : ""],
    ["Model", [pad.info.maker, pad.info.model].filter(Boolean).join(" ")],
    ["Firmware", pad.info.fw],
    ["Speeds", pad.info.known ? pad.info.minKmh + " to " + pad.info.maxKmh + " km/h" + (pad.info.units === "mph" ? " (the pad counts in miles)" : "") : ""],
  ]);
  $("forget").hidden = !pad.addr;
  $("scan").disabled = s.scan.running;
  $("scan").textContent = s.scan.running ? "Scanning…" : "Scan for treadmills";
  $("found").innerHTML = s.scan.found.map((f, i) =>
    '<li><div class="who"><b>' + esc(f.name || "No name") + "</b><small>" + esc(f.addr) + " · " + f.rssi + " dBm · "
    + (f.kind === "urevo" ? "Urevo pad" : f.kind === "ftms" ? "Fitness machine, not supported yet" : "Other device") + "</small></div>"
    + (f.addr === pad.addr ? '<span class="pill good">Chosen</span>' : '<button data-choose="' + i + '"' + (f.kind === "urevo" ? ' class="primary"' : "") + ">Choose</button>") + "</li>").join("");

  facts("server-facts", [
    ["State", !s.server.configured ? "Not set up" : s.server.open ? "Connected, Tread is recording" : s.server.connected ? "Connected; Tread is not recording from this bridge" : "Not connected"],
    ["Token", s.server.tokenSet ? "Set" : "Not set"],
    ["Waiting", s.spool.pending ? s.spool.pending.toLocaleString() + " readings (" + s.spool.onFlash.toLocaleString() + " in flash)" + (s.spool.oldestMs ? ", the oldest from " + ago(s.spool.oldestMs) : "") : "Nothing: Tread has everything"],
    ["Lost", s.spool.dropped ? s.spool.dropped.toLocaleString() + " readings (the bridge was full)" : ""],
  ]);
  $("server-problem").textContent = s.server.configured && !s.server.connected ? s.server.problem : "";
  fill($("f-server"), { url: s.server.url });

  facts("wifi-facts", [
    ["Network", s.wifi.connected ? s.wifi.ssid + ", " + s.wifi.rssi + " dBm" : s.wifi.ssid ? s.wifi.ssid + " (not connected)" : "None"],
    ["Address", s.wifi.connected ? s.wifi.ip + " · http://" + s.wifi.host + ".local" : ""],
    ["Setup network", s.wifi.ap ? s.wifi.apSsid + " (open, at 192.168.4.1)" : ""],
  ]);
  $("wifi-problem").textContent = s.wifi.connected ? "" : s.wifi.problem;
  fill($("f-wifi"), { ssid: s.wifi.ssid });

  facts("device-facts", [
    ["Running for", clock(s.device.uptimeS)],
    ["Clock", s.device.clock ? new Date(s.device.now).toLocaleString() : "Not set yet: readings wait in memory until it is"],
    ["Page password", s.device.passwordSet ? "Set (user name: admin)" : "None"],
  ]);
  fill($("f-device"), { name: s.device.name });

  $("log").textContent = s.log.slice().reverse().map(l => clock(l.t).padStart(8) + "  " + l.m).join("\n");
}

async function refresh() {
  try {
    const r = await fetch("/api/status");
    if (r.ok) render(await r.json());
  } catch (e) { pill("p-bridge", "Bridge not answering", "bad"); }
}

document.addEventListener("input", e => { if (e.target.form) dirty[e.target.form.id + "." + e.target.name] = true; });
const clean = form => { for (const k of Object.keys(dirty)) if (k.startsWith(form.id + ".")) delete dirty[k]; };

$("f-server").addEventListener("submit", async e => {
  e.preventDefault();
  const f = e.target;
  if (await call("server", { url: f.url.value.trim(), token: f.token.value })) { f.token.value = ""; clean(f); }
});
$("f-wifi").addEventListener("submit", async e => {
  e.preventDefault();
  const f = e.target;
  if (await call("wifi", { ssid: f.ssid.value.trim(), pass: f.pass.value })) { f.pass.value = ""; clean(f); }
});
$("f-device").addEventListener("submit", async e => {
  e.preventDefault();
  const f = e.target;
  const body = { name: f.name.value.trim() };
  if (dirty["f-device.password"]) body.password = f.password.value;
  if (await call("device", body)) { f.password.value = ""; clean(f); }
});
$("scan").addEventListener("click", () => call("scan"));
$("forget").addEventListener("click", () => { if (confirm("Forget this treadmill? The bridge lets go of it, and other apps can connect to it again.")) call("forget"); });
$("restart").addEventListener("click", () => { if (confirm("Restart the bridge?")) call("restart"); });
$("wifiscan").addEventListener("click", async e => {
  e.target.disabled = true;
  e.target.textContent = "Looking…";
  try {
    const list = await (await fetch("/api/wifi/scan")).json();
    $("ssids").innerHTML = list.map(n => '<option value="' + esc(n.ssid) + '">').join("");
    toast(list.length ? list.length + " networks found: pick one in the Network field." : "No networks found.");
  } catch (err) { toast("The bridge did not answer."); }
  e.target.disabled = false;
  e.target.textContent = "Look for networks";
});
$("found").addEventListener("click", e => {
  const i = e.target.dataset.choose;
  if (i == null || !last) return;
  const f = last.scan.found[i];
  if (f.kind !== "urevo" && !confirm("This does not look like a Urevo pad, the only kind this firmware talks to. Choose it anyway?")) return;
  call("pad", { addr: f.addr, type: f.type, name: f.name });
});

refresh();
setInterval(refresh, 1000);
</script>
</body>
</html>
)HTML";
