'use strict';

// The notification-area icon, and only ever one of it.
//
// The icon is rebuilt whenever the settings change (the language decides the tooltip and the
// menu), and a rebuild used to mean a second icon: nothing destroyed the first one, so every
// settings change left another copy in the tray. The host owns the icon instead of the app
// owning a variable, so building again replaces what is there.
class TrayHost {
  // make() creates one icon and returns it.
  constructor(make) {
    this.make = make;
    this.tray = null;
    this.builds = 0;
  }

  build() {
    this.destroy();
    this.tray = this.make();
    this.builds++;
    return this.tray;
  }

  destroy() {
    if (!this.tray) return;
    try { this.tray.destroy(); } catch { /* it was already gone; nothing to take back */ }
    this.tray = null;
  }

  get current() { return this.tray; }
}

module.exports = { TrayHost };
