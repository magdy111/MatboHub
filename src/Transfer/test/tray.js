'use strict';
// The tray icon must exist once, however many times it is rebuilt. It used to be rebuilt on
// every settings change with nothing destroying the old one, so the notification area filled
// up with copies of the same icon.
// Run: node test/tray.js
const fs = require('fs'), path = require('path');
const { TrayHost } = require('../src/tray');

const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

// A tray that behaves like Electron's: it exists until it is destroyed, once.
function fakeTray(live) {
  const t = {
    destroyed: false,
    tooltip: '',
    menu: null,
    handlers: {},
    setToolTip(v) { this.tooltip = v; },
    setContextMenu(m) { this.menu = m; },
    on(e, f) { this.handlers[e] = f; },
    isDestroyed() { return this.destroyed; },
    destroy() {
      if (this.destroyed) throw new Error('destroyed twice');
      this.destroyed = true;
      live.count--;
    }
  };
  live.count++;
  return t;
}

const live = { count: 0 };
const host = new TrayHost(() => fakeTray(live));

const first = host.build();
ok('tray: the first build leaves one icon', live.count === 1, String(live.count));
ok('tray: the icon is the one that was made', host.current === first && first.tooltip !== undefined, 'current');

// a settings change rebuilds it; that is the case that produced the duplicate
host.build();
ok('tray: a rebuild does not leave the old icon behind', live.count === 1, String(live.count));
ok('tray: the old icon was destroyed, not just dropped', first.destroyed === true, String(first.destroyed));

for (let i = 0; i < 5; i++) host.build();
ok('tray: six rebuilds still leave exactly one icon', live.count === 1, String(live.count));
ok('tray: the host reports the current icon', host.current && host.current.isDestroyed() === false, 'live');

host.destroy();
ok('tray: quitting takes the icon away', live.count === 0, String(live.count));
ok('tray: destroying twice is harmless', (host.destroy(), live.count === 0), String(live.count));

host.build();
ok('tray: it can be built again after being destroyed', live.count === 1, String(live.count));
host.destroy();

// The app must not make a tray anywhere but in the host's factory: a second `new Tray`
// somewhere else in main.js is the same bug by another route.
const main = fs.readFileSync(path.join(__dirname, '..', 'main.js'), 'utf8');
const news = (main.match(/new Tray\(/g) || []).length;
ok('tray: main.js creates the icon in exactly one place', news === 1, String(news));
ok('tray: the one place is inside the host factory', /new TrayHost\(\(\) => \{[\s\S]*?new Tray\(/.test(main), 'factory');
ok('tray: the app builds it through the host', /function buildTray\(\) \{\s*tray = trayHost\.build\(\);/.test(main), 'buildTray');
ok('tray: the icon is taken away on quit', /before-quit[\s\S]{0,120}trayHost\.destroy\(\)/.test(main), 'before-quit');

console.log(out.join('\n'));
const bad = out.filter(l => l.startsWith('FAIL')).length;
console.log(`\n${out.length - bad}/${out.length} passed`);
process.exit(bad ? 1 : 0);
