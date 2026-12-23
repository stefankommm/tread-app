namespace MacShellDemo;

/// <summary>Stand-ins for the React pages: the main window's shell (sidebar, inset panel, 48 px header under the
/// hidden title bar) and the popover's mini view. Both expose <c>window.treadProbe()</c> for the self-test.</summary>
internal static class Pages
{
    public const string Main = """
        <!doctype html>
        <html><head><meta charset="utf-8"><title>Tread demo</title>
        <style>
          :root { color-scheme: light dark; font: 13px -apple-system, system-ui; --ground: #efebe5; --panel: #fff; --line: #0001; }
          @media (prefers-color-scheme: dark) { :root { --ground: #1c1a18; --panel: #262422; --line: #fff2; } }
          html, body { margin: 0; height: 100%; overflow: hidden; background: var(--ground); }
          #edge { position: fixed; top: 0; left: 0; right: 0; height: 3px; background: #f97316; }
          .shell { display: grid; grid-template-columns: 13rem 1fr; height: 100vh; }
          nav { padding: calc(var(--tread-titlebar-height, 0px) + 8px) 8px 8px; }
          nav a { display: block; padding: 6px 8px; border-radius: 6px; color: inherit; text-decoration: none; }
          nav a.on { background: var(--line); font-weight: 600; }
          #nav-drag { position: absolute; top: 0; left: 0; width: 13rem; height: var(--tread-titlebar-height, 0px); }
          .panel { margin: 8px 8px 8px 0; border-radius: 12px; background: var(--panel); box-shadow: 0 0 0 1px var(--line);
                   display: flex; flex-direction: column; overflow: hidden; }
          header { height: 48px; flex: none; display: flex; align-items: center; gap: 8px; padding: 0 12px; border-bottom: 1px solid var(--line); }
          header h1 { font-size: 15px; margin: 0 auto 0 0; }
          button { font: inherit; padding: 5px 10px; border-radius: 6px; border: 1px solid var(--line); background: var(--ground); color: inherit; }
          main { padding: 16px; overflow: auto; }
          pre { font: 12px ui-monospace, monospace; white-space: pre-wrap; margin: 0 0 12px; }
          .tread-fullscreen #nav-drag { display: none; }
        </style></head>
        <body>
          <div id="edge"></div>
          <div id="nav-drag" data-drag></div>
          <div class="shell">
            <nav><a class="on" href="#">Today</a><a href="#">Calendar</a><a href="#">Trends</a><a href="#">Devices</a><a href="#">Settings</a></nav>
            <div class="panel">
              <header data-drag><h1>Today</h1><button id="count" data-no-drag>Clicked 0</button><button id="week" data-no-drag>Week</button></header>
              <main><pre id="state"></pre><pre id="events"></pre></main>
            </div>
          </div>
        <script>
          const send = m => window.external && window.external.sendMessage(m);
          const events = [];
          let clicks = 0;
          const note = text => { events.push(text); document.getElementById('events').textContent = events.slice(-12).join('\n'); };
          const rect = el => { const b = el.getBoundingClientRect(); return [b.x, b.y, b.width, b.height].map(Math.round); };
          // The drag regions, sent whenever the layout may have moved.
          function sendRegions() {
            const all = sel => [...document.querySelectorAll(sel)].filter(el => el.offsetParent !== null).map(rect);
            send('tread:window:regions ' + JSON.stringify({ drag: all('[data-drag]'), noDrag: all('[data-no-drag]') }));
          }
          new ResizeObserver(sendRegions).observe(document.body);
          window.addEventListener('tread:window', e => { note('tread:window ' + JSON.stringify(e.detail)); sendRegions(); });
          document.addEventListener('visibilitychange', () => note('visibility ' + document.visibilityState));
          document.getElementById('count').onclick = () => { clicks++; document.getElementById('count').textContent = 'Clicked ' + clicks; };
          // The fallback path, without the native drag view: shift-mousedown on the header uses it.
          document.querySelector('header').addEventListener('mousedown', e => { if (e.shiftKey && !e.target.closest('[data-no-drag]')) send('tread:window:drag'); });
          function show() {
            const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
            document.getElementById('state').textContent =
              `inner ${innerWidth}x${innerHeight} @${devicePixelRatio}x  visibility ${document.visibilityState}\n` +
              `__treadWindow ${JSON.stringify(window.__treadWindow)}\n` +
              `--tread-titlebar-height ${css('--tread-titlebar-height')}  --tread-traffic-lights-width ${css('--tread-traffic-lights-width')}`;
          }
          setInterval(show, 500); show();
          window.treadProbe = () => {
            const probe = document.createElement('div');
            probe.style.cssText = 'position:fixed;top:0;padding-top:env(safe-area-inset-top);';
            document.body.appendChild(probe);
            const safeTop = getComputedStyle(probe).paddingTop;
            probe.remove();
            const top = document.elementFromPoint(300, 1);
            return JSON.stringify({ innerWidth, innerHeight, devicePixelRatio, scrollY, safeTop, clicks,
              topElement: top ? (top.id || top.tagName) : null, visibility: document.visibilityState,
              fullscreenClass: document.documentElement.classList.contains('tread-fullscreen'),
              titlebar: getComputedStyle(document.documentElement).getPropertyValue('--tread-titlebar-height').trim(),
              lights: getComputedStyle(document.documentElement).getPropertyValue('--tread-traffic-lights-width').trim(),
              treadWindow: window.__treadWindow, events: events.length,
              header: rect(document.querySelector('header')), count: rect(document.getElementById('count')) });
          };
        </script></body></html>
        """;

    public const string Mini = """
        <!doctype html>
        <html><head><meta charset="utf-8"><title>Tread mini</title>
        <style>
          :root { color-scheme: light dark; font: 13px -apple-system, system-ui; }
          html, body { background: transparent; margin: 0; }
          body { padding: 12px; -webkit-user-select: none; cursor: default; height: 2000px; }
          .label { opacity: .6; text-transform: uppercase; letter-spacing: .06em; font-size: 11px; }
          h1 { font-size: 44px; margin: 2px 0 10px; font-variant-numeric: tabular-nums; }
          .bar { height: 8px; border-radius: 4px; background: color-mix(in srgb, currentColor 14%, transparent); overflow: hidden; }
          .bar > i { display: block; height: 100%; width: 62%; background: #f97316; }
          .row { display: flex; gap: 8px; margin-top: 14px; }
          button { flex: 1; font: inherit; padding: 7px 10px; border-radius: 7px; border: 0; color: inherit;
                   background: color-mix(in srgb, currentColor 12%, transparent); }
          #seen { margin-top: 10px; opacity: .6; font-size: 11px; }
        </style></head>
        <body>
          <div class="label">Steps today</div><h1 id="steps">6 204</h1>
          <div class="bar"><i></i></div>
          <div class="row"><button id="open">Open Tread</button><button id="quit">Quit</button></div>
          <div id="seen"></div>
        <script>
          const seen = [];
          const showSeen = () => document.getElementById('seen').textContent = 'tread:popover ' + seen.join(' ') + ' · now ' + window.__treadPopoverVisible;
          window.addEventListener('tread:popover', e => { seen.push(e.detail.visible ? 'shown' : 'hidden'); showSeen(); });
          showSeen();
          document.getElementById('open').onclick = () => fetch('/api/ui/show-main', { method: 'POST' });
          document.getElementById('quit').onclick = () => fetch('/api/ui/quit', { method: 'POST' });
          window.treadProbe = () => {
            const e = new MouseEvent('contextmenu', { bubbles: true, cancelable: true });
            const contextMenuAllowed = document.body.dispatchEvent(e);
            return JSON.stringify({ url: location.pathname + location.search, visible: window.__treadPopoverVisible, seen,
              overscroll: getComputedStyle(document.documentElement).overscrollBehaviorY, contextMenuAllowed,
              background: getComputedStyle(document.body).backgroundColor, visibility: document.visibilityState });
          };
        </script></body></html>
        """;
}
