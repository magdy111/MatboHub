/* Boot, state, routing, motion. Everything the UI knows about the machine comes from the bridge. */
window.Hub = window.Hub || {};
(function(){
  var S = Hub.S = {
    lang:'en', palette:'matbo', appearance:'dark', animate:true, followSystem:true, autoReport:true,
    page:'home', detailId:null, query:'', apps:[], hardware:{}, hub:{}, updatesCount:0, checkedAt:Date.now(),
    autoUpdate:false, checkEvery:30, channel:'stable', laterId:null, first:true
  };
  var P = Hub.pages, $ = function(id){ return document.getElementById(id); };
  /* The Mac sample is the fallback; the Windows sample is only for ?mock=1 frame checks. */
  var sample = Hub.SAMPLE;
  var root = document.documentElement;

  /* ---------- helpers ---------- */
  function attr(){ root.setAttribute('data-palette', S.palette); root.setAttribute('data-appearance', S.appearance); }
  function lang(){ root.setAttribute('lang', S.lang); root.setAttribute('dir', S.lang === 'ar' ? 'rtl' : 'ltr');
    document.body.classList.toggle('ar', S.lang === 'ar'); document.body.classList.toggle('en', S.lang === 'en'); }
  function toast(msg){ var t = $('toast'); t.textContent = msg; t.classList.add('on'); clearTimeout(t._h);
    t._h = setTimeout(function(){ t.classList.remove('on'); }, 2600); }
  function countUpdates(){ S.updatesCount = S.apps.filter(function(a){ return a.update; }).length; }

  /* ---------- render ---------- */
  function renderBody(){
    $('sidebar').innerHTML = P.sidebar(S.page);
    $('toolbar-right').innerHTML = '<span class="meta">' + Hub.T('checked') + '</span><span class="circ" data-act="more">' + Hub.icon('ellipsis',14) + '</span>';
    $('searchicon').innerHTML = Hub.icon('search',13);
    var s = $('search'); s.placeholder = Hub.T('search'); s.value = S.query;
    $('searchbox').classList.toggle('filled', !!S.query);
    var html;
    if (S.page === 'apps') html = P.apps();
    else if (S.page === 'updates') html = P.updates();
    else if (S.page === 'detail') html = P.detail();
    else if (S.page === 'themes') html = P.themes();
    else if (S.page === 'settings') html = P.settings();
    else html = P.home();
    $('page').innerHTML = html;
    applySearch();
  }

  function reveal(){
    var els = Array.prototype.slice.call(document.querySelectorAll('#page .reveal'));
    if (!S.animate) { els.forEach(function(e){ e.classList.add('in'); }); return; }
    var sectionIndex = 0, lastParent = null;
    els.forEach(function(el, i){
      var parent = el.parentNode;
      if (parent !== lastParent) { sectionIndex = 0; lastParent = parent; }
      var isCard = el.classList.contains('card');
      var d = isCard ? (sectionIndex * 0.16) : (i * 0.1);
      el.style.setProperty('--d', d.toFixed(2) + 's');
      sectionIndex++;
      el.classList.add('in');
    });
  }

  function entrance(){
    if (!S.animate || !S.first) return;
    S.first = false;
    var w = document.querySelector('.window');
    w.classList.add('entering');
    setTimeout(function(){ w.classList.remove('entering'); }, 1600);
  }

  function paint(opts){
    opts = opts || {};
    attr(); lang();
    renderBody();
    reveal();
    if (opts.entrance) entrance();
  }

  /* ---------- navigation ---------- */
  function go(page, id, cardEl){
    if (page === S.page && id === S.detailId) return;
    if (page === 'detail' && id && S.animate && cardEl && !window.matchMedia('(prefers-reduced-motion: reduce)').matches){
      return morph(cardEl, function(){ S.page = 'detail'; S.detailId = id; paint(); });
    }
    S.page = page; if (id) S.detailId = id;
    var pg = $('page');
    if (!S.animate) { paint(); return; }
    pg.classList.add('page-out');
    setTimeout(function(){
      paint();
      pg.classList.remove('page-out'); pg.classList.add('page-in');
      setTimeout(function(){ pg.classList.remove('page-in'); }, 460);
    }, 200);
  }

  /* Card to page: the card's artwork expands into the page over .75s, radius 13 -> 0. */
  function morph(cardEl, done){
    var art = cardEl.querySelector('.art');
    var img = art && /url\((["']?)(.*?)\1\)/.exec(art.style.backgroundImage);
    if (!img) return done();
    var from = cardEl.getBoundingClientRect();
    var ghost = document.createElement('div');
    ghost.className = 'morph-ghost';
    ghost.innerHTML = '<img src="' + img[2] + '">';
    ghost.style.left = from.left + 'px'; ghost.style.top = from.top + 'px';
    ghost.style.width = from.width + 'px'; ghost.style.height = from.height + 'px';
    document.body.appendChild(ghost);
    cardEl.classList.add('morph-hidden');
    var to = $('page').getBoundingClientRect();
    var t0 = performance.now(), dur = 750;
    function step(now){
      var p = Math.min(1, (now - t0) / dur);
      var e = p < .5 ? 2 * p * p : 1 - Math.pow(-2 * p + 2, 2) / 2;
      ghost.style.left = (from.left + (to.left - from.left) * e) + 'px';
      ghost.style.top = (from.top + (to.top - from.top) * e) + 'px';
      ghost.style.width = (from.width + (to.width - from.width) * e) + 'px';
      ghost.style.height = (from.height + (to.height - from.height) * e) + 'px';
      ghost.style.borderRadius = (13 * (1 - e)) + 'px';
      if (p < 1) requestAnimationFrame(step);
      else { done(); $('page').classList.add('page-in'); setTimeout(function(){ $('page').classList.remove('page-in'); }, 460); }
    }
    requestAnimationFrame(step);
    setTimeout(function(){ ghost.remove(); }, 900);
  }

  /* ---------- search ---------- */
  function applySearch(){
    var q = (S.query || '').trim().toLowerCase();
    Array.prototype.forEach.call(document.querySelectorAll('#page .card'), function(el){
      var app = S.apps.filter(function(a){ return a.id === el.getAttribute('data-app'); })[0];
      var hit = !q || (app && ((app.name || '').toLowerCase().indexOf(q) >= 0 || (app.name_ar || '').indexOf(q) >= 0));
      el.classList.toggle('dim', !hit);
    });
    if (S.page === 'home'){
      Array.prototype.forEach.call(document.querySelectorAll('#page [data-section]'), function(sec){
        var cards = sec.querySelectorAll('.card');
        var any = Array.prototype.some.call(cards, function(c){ return !c.classList.contains('dim'); });
        sec.style.display = (q && !any) ? 'none' : '';
        var head = document.querySelector('[data-head="' + sec.getAttribute('data-section') + '"]');
        if (head) head.style.display = (q && !any) ? 'none' : '';
      });
    }
  }

  /* ---------- theme ---------- */
  function setPalette(id){
    var p = Hub.PALETTES.filter(function(x){ return x.id === id; })[0]; if (!p) return;
    S.palette = id;
    S.appearance = p.light ? 'light' : (S.followSystem ? systemAppearance : 'dark');
    attr();
    Hub.bridge.request('settings.set', { palette: id }).catch(function(){});
    paint();
  }
  var systemAppearance = 'dark';

  /* ---------- engine events ---------- */
  var armedRollback = null, armedAt = 0, armedUninstall = null, armedAtUninstall = 0;

  /* A screenshot, opened over the page. Clicking it or pressing Escape closes it. */
  function openLightbox(src){
    if (!src) return;
    var box = document.createElement('div');
    box.className = 'lightbox'; box.id = 'lightbox';
    box.innerHTML = '<img src="' + src + '" alt="">';
    document.body.appendChild(box);
    requestAnimationFrame(function(){ box.classList.add('on'); });
    box.addEventListener('click', closeLightbox);
  }
  function closeLightbox(){
    var box = document.getElementById('lightbox');
    if (!box) return;
    box.classList.remove('on');
    setTimeout(function(){ if (box.parentNode) box.parentNode.removeChild(box); }, 200);
  }

  /* The ellipsis opens a small menu over the page. Nothing is added to the page itself, so the
     app page looks exactly as it did in the stills until the menu is asked for. */
  function closeMenu(){
    var m = document.getElementById('menu');
    if (!m) return;
    m.classList.remove('on');
    setTimeout(function(){ if (m && !m.classList.contains('on') && m.parentNode) m.parentNode.removeChild(m); }, 180);
  }
  function openMenu(anchor, id){
    closeMenu();
    var app = findApp(id);
    var items = [];
    if (app && app.onDisk !== false) items.push(['open', Hub.T('open'), 'arrowUpRight']);
    items.push(['reveal', Hub.T('show_finder'), 'folder']);
    items.push(['page', Hub.T('release_page'), 'arrowUpRight']);
    items.push(['report', Hub.T('send_report'), 'doc']);
    var m = document.createElement('div');
    m.className = 'menu'; m.id = 'menu';
    m.innerHTML = items.map(function(it){
      return '<div class="mi" data-act="' + it[0] + '" data-id="' + id + '">' + Hub.icon(it[2], 13) + '<span>' + it[1] + '</span></div>';
    }).join('') +
    (app && app.onDisk !== false ? '<div class="sep"></div><div class="mi danger" data-act="uninstall" data-id="' + id + '">' +
      Hub.icon('trash', 13) + '<span>' + Hub.T('uninstall') + '</span></div>' : '');
    document.body.appendChild(m);
    var r = anchor.getBoundingClientRect();
    m.style.left = Math.max(10, Math.min(window.innerWidth - 228, r.right - 214)) + 'px';
    m.style.top = Math.min(window.innerHeight - 40, r.bottom + 8) + 'px';
    requestAnimationFrame(function(){ m.classList.add('on'); });
  }
  function findApp(id){ return S.apps.filter(function(a){ return a.id === id; })[0]; }
  function refreshCards(){
    countUpdates();
    $('sidebar').innerHTML = P.sidebar(S.page);
    if (S.page === 'home' || S.page === 'apps' || S.page === 'updates' || S.page === 'detail'){
      var html = S.page === 'detail' ? P.detail() : (S.page === 'home' ? P.home() : (S.page === 'updates' ? P.updates() : P.apps()));
      $('page').innerHTML = html;
      Array.prototype.forEach.call(document.querySelectorAll('#page .reveal'), function(e){ e.classList.add('in'); });
      applySearch();
    }
  }

  Hub.bridge.on('state.changed', function(d){
    if (!d || !d.apps) return;
    S.apps = d.apps;
    if (d.hardware) S.hardware = d.hardware;
    if (d.hub) S.hub = d.hub;
    countUpdates();
    paint();
    if (S.autoUpdate) autoUpdateNow();
  });

  /* Update automatically: once the check has told us what is behind, download and install it.
     One pass at a time, so a state change during an install does not start it again. */
  var autoRunning = false;
  function autoUpdateNow(){
    if (autoRunning) return;
    var due = S.apps.filter(function(a){ return a.update && !a.progress; });
    if (!due.length) return;
    autoRunning = true;
    var next = function(){
      var a = due.shift();
      if (!a) { autoRunning = false; return; }
      Hub.bridge.request('app.download', { id: a.id }).catch(function(){ next(); });
    };
    next();
  }
  Hub.bridge.on('download.progress', function(d){
    var a = findApp(d.id); if (!a) return;
    a.progress = { pct: Math.round(d.pct || 0), text: d.text || '' };
    refreshCards();
  });
  Hub.bridge.on('download.done', function(d){
    var a = findApp(d.id); if (!a) return;
    a.progress = null; a.ready = true;
    refreshCards();
    Hub.bridge.request('app.install', { id: d.id }).catch(function(){ toast(Hub.T('not_in_build')); });
  });
  Hub.bridge.on('install.progress', function(d){
    var a = findApp(d.id); if (!a) return;
    a.progress = { pct: Math.round(d.pct || 0), text: d.stage || Hub.T('installing') };
    refreshCards();
  });
  Hub.bridge.on('install.done', function(d){
    var a = findApp(d.id); if (!a) return;
    a.progress = null; a.ready = false;
    if (d.removed) { a.onDisk = false; a.inst = ''; a.update = false; refreshCards(); toast(Hub.T('uninstalled')); return; }
    if (d.version && d.version !== 'previous') { a.inst = d.version; a.update = a.inst !== a.latest; a.onDisk = true; }
    refreshCards(); toast(Hub.T('installed_ok'));
  });
  Hub.bridge.on('install.failed', function(d){
    var a = findApp(d.id); if (a) { a.progress = null; }
    refreshCards(); toast((d && d.message) || Hub.T('not_in_build'));
  });
  Hub.bridge.on('download.failed', function(d){
    var a = findApp(d.id); if (a) a.progress = null;
    refreshCards(); toast((d && d.message) || 'Download failed');
  });
  Hub.bridge.on('system.appearance', function(d){
    systemAppearance = d === 'light' ? 'light' : 'dark';
    if (S.followSystem) { S.appearance = systemAppearance; attr(); }
  });
  Hub.bridge.on('toast', function(d){ toast(typeof d === 'string' ? d : d.message); });

  /* ---------- actions ---------- */
  function act(name, el){
    var id = el.getAttribute('data-id') || el.getAttribute('data-app');
    if (name === 'lang') { S.lang = S.lang === 'ar' ? 'en' : 'ar'; Hub.bridge.request('settings.set', { lang: S.lang }).catch(function(){}); paint(); return; }
    if (name === 'lang-en') { S.lang = 'en'; Hub.bridge.request('settings.set', { lang: 'en' }).catch(function(){}); paint(); return; }
    if (name === 'lang-ar') { S.lang = 'ar'; Hub.bridge.request('settings.set', { lang: 'ar' }).catch(function(){}); paint(); return; }
    if (name === 'palette') { setPalette(el.getAttribute('data-palette-id')); return; }
    if (name === 'accent') { root.style.setProperty('--accent', el.getAttribute('data-color'));
      Array.prototype.forEach.call(document.querySelectorAll('.sw'), function(s){ s.classList.toggle('on', s === el); }); return; }
    if (name === 'toggle-anim') { S.animate = !S.animate; root.classList.toggle('no-animate', !S.animate);
      Hub.bridge.request('settings.set', { animate: S.animate }).catch(function(){}); paint(); return; }
    if (name === 'toggle-sys') { S.followSystem = !S.followSystem;
      Hub.bridge.request('settings.set', { followSystem: S.followSystem }).catch(function(){}); paint(); return; }
    if (name === 'toggle-report') { S.autoReport = !S.autoReport;
      Hub.bridge.request('settings.set', { autoReport: S.autoReport }).catch(function(){}); paint(); return; }
    if (name === 'check') { Hub.bridge.request('catalog.refresh', {}).then(function(){ toast(Hub.T('checked')); })
      .catch(function(e){ toast((e && e.message) || Hub.T('not_in_build')); }); return; }
    if (name === 'open') { Hub.bridge.request('app.open', { id: id }).then(function(){ closeMenu(); })
      .catch(function(e){ toast((e && e.message) || Hub.T('not_installed')); }); return; }
    if (name === 'update' || name === 'restart') {
      var app = findApp(id);
      if (app && app.ready) { Hub.bridge.request('app.install', { id: id }).catch(function(){}); return; }
      Hub.bridge.request('app.download', { id: id }).catch(function(e){ toast((e && e.message) || Hub.T('not_in_build')); });
      return;
    }
    if (name === 'updateall') { S.apps.filter(function(a){ return a.update; }).forEach(function(a){
        Hub.bridge.request('app.download', { id: a.id }).catch(function(){}); }); return; }
    if (name === 'toggle-autoupdate') { S.autoUpdate = !S.autoUpdate;
      Hub.bridge.request('settings.set', { autoUpdate: S.autoUpdate }).catch(function(){}); paint();
      if (S.autoUpdate) autoUpdateNow(); return; }
    if (name === 'reveal') { Hub.bridge.request('app.reveal', { id: id }).then(function(){ closeMenu(); })
      .catch(function(e){ toast((e && e.message) || Hub.T('not_installed')); }); return; }
    if (name === 'uninstall') {
      /* Same rule as rollback: the first press only arms it. Only the bundle goes, never data. */
      var un = Date.now();
      if (armedUninstall !== id || un - armedAtUninstall > 4000) {
        armedUninstall = id; armedAtUninstall = un; toast(Hub.T('uninstall_confirm')); return;
      }
      armedUninstall = null; closeMenu();
      Hub.bridge.request('app.uninstall', { id: id })
        .then(function(){ toast(Hub.T('uninstalled')); })
        .catch(function(e){ toast((e && e.message) || Hub.T('not_in_build')); });
      return;
    }
    if (name === 'rollback' || name === 'restore') {
      /* His rule: going back a version takes a second press. The first press only arms it. */
      var now = Date.now();
      if (armedRollback !== id || now - armedAt > 4000) {
        armedRollback = id; armedAt = now; toast(Hub.T('confirm_rollback')); return;
      }
      armedRollback = null;
      Hub.bridge.request('app.rollback', { id: id }).catch(function(){ toast(Hub.T('not_in_build')); });
      return;
    }
    if (name === 'report') { closeMenu();
      Hub.bridge.request('report.send', { id: id })
        .then(function(r){ toast(Hub.T('report_saved') + (r && r.path ? ': ' + r.path.split('/').pop() : '')); })
        .catch(function(e){ toast((e && e.message) || Hub.T('not_in_build')); }); return; }
    if (name === 'nav-themes') { go('themes'); return; }
    if (name === 'more') { openMenu(el, (S.page === 'detail' ? S.detailId : null) || (S.apps[0] && S.apps[0].id)); return; }
    if (name === 'later') { S.laterId = S.detailId; paint(); return; }
    if (name === 'shot') { openLightbox(el.getAttribute('data-src')); return; }
    if (name === 'page') { Hub.bridge.request('app.page', { id: id }).then(function(){ closeMenu(); })
      .catch(function(e){ toast((e && e.message) || Hub.T('not_in_build')); }); return; }
  }

  document.addEventListener('keydown', function(e){ if (e.key === 'Escape') { closeMenu(); closeLightbox(); } });
  document.addEventListener('click', function(e){
    if (!e.target.closest('#menu') && !e.target.closest('[data-act="more"]')) closeMenu();
    var nav = e.target.closest('[data-nav]');
    if (nav) { e.preventDefault(); go(nav.getAttribute('data-nav')); return; }
    var a = e.target.closest('[data-act]');
    if (a) { e.preventDefault(); act(a.getAttribute('data-act'), a); return; }
    var card = e.target.closest('.card');
    if (card) { go('detail', card.getAttribute('data-app'), card); return; }
    var heroBtn = e.target.closest('.hero [data-app]');
    if (heroBtn) { go('detail', heroBtn.getAttribute('data-app')); return; }
  });

  var searchEl;
  function bindSearch(){
    searchEl = $('search');
    searchEl.addEventListener('input', function(){
      S.query = searchEl.value;
      $('searchbox').classList.toggle('filled', !!S.query);
      applySearch();
    });
    searchEl.addEventListener('focus', function(){ $('searchbox').classList.add('focused'); });
    searchEl.addEventListener('blur', function(){ $('searchbox').classList.remove('focused'); });
    $('clear').addEventListener('click', function(){ searchEl.value = ''; S.query = ''; $('searchbox').classList.remove('filled'); applySearch(); });
  }

  /* ---------- boot ---------- */
  function fakeEngine(){
    Hub.bridge.setFake(function(msg){
      var id = msg.id, cmd = msg.cmd, args = msg.args || {};
      function ok(data, delay){ setTimeout(function(){ window.__hub.resolve(id, true, data); }, delay || 40); }
      function fail(message){ setTimeout(function(){ window.__hub.resolve(id, false, { message: message }); }, 40); }
      if (cmd === 'state.get') return ok({ apps: JSON.parse(JSON.stringify(sample.apps)), hardware: sample.hardware,
                                           hub: sample.hub || {} });
      if (cmd === 'settings.get') return ok({ palette: S.palette, lang: S.lang, animate: S.animate, followSystem: S.followSystem, autoReport: S.autoReport });
      if (cmd === 'settings.set') return ok(true);
      if (cmd === 'catalog.refresh') return ok({ checkedAt: Date.now() });
      if (cmd === 'app.open') return ok(true);
      if (cmd === 'report.send') return ok(true);
      if (cmd === 'app.download') {
        var t0 = Date.now(), dur = 3400;
        var timer = setInterval(function(){
          var p = Math.min(1, (Date.now() - t0) / dur);
          window.__hub.emit('download.progress', { id: args.id, pct: p * 100, text: (12.4 * (0.6 + 0.4 * p)).toFixed(1) + ' MB/s' });
          if (p >= 1) { clearInterval(timer); window.__hub.emit('download.done', { id: args.id, version: '1.0.9' }); }
        }, 120);
        return ok(true);
      }
      return fail('not in this build');
    });
  }

  function boot(){
    var q = new URLSearchParams(location.search);
    if (q.get('mock') === '1') {
      document.body.classList.add('mock');
      sample = (q.get('sample') === 'mac') ? Hub.SAMPLE : Hub.SAMPLE_WIN;
    }
    if (q.get('lang')) S.lang = q.get('lang');
    if (q.get('palette')) S.palette = q.get('palette');
    if (q.get('page')) S.page = q.get('page');
    if (q.get('animate') === '0') S.animate = false;
    if (!S.animate) root.classList.add('no-animate');
    if (Hub.bridge.platform === 'mac') root.classList.add('platform-mac');
    if (Hub.bridge.platform === 'windows') root.classList.add('platform-windows');
    if (!Hub.bridge.hasShell()) fakeEngine();

    var p1 = Hub.bridge.request('settings.get', {}).catch(function(){ return {}; });
    var p2 = Hub.bridge.request('state.get', {}).catch(function(){ return { apps: sample.apps, hardware: sample.hardware, hub: sample.hub }; });
    Promise.all([p1, p2]).then(function(r){
      var st = r[0] || {}, state = r[1] || {};
      if (st.palette) S.palette = st.palette;
      if (st.lang) S.lang = st.lang;
      if (typeof st.animate === 'boolean') S.animate = st.animate;
      if (typeof st.followSystem === 'boolean') S.followSystem = st.followSystem;
      if (typeof st.autoReport === 'boolean') S.autoReport = st.autoReport;
      if (typeof st.autoUpdate === 'boolean') S.autoUpdate = st.autoUpdate;
      if (st.checkEvery) S.checkEvery = st.checkEvery;
      if (st.channel) S.channel = st.channel;
      S.apps = state.apps || sample.apps;
      S.hardware = state.hardware || sample.hardware;
      S.hub = state.hub || { inst: (S.hardware.hub || '').split(' \u00b7 ')[0], latest: (S.hardware.hub || '').split(' \u00b7 ')[0] };
      var pal = Hub.PALETTES.filter(function(x){ return x.id === S.palette; })[0];
      S.appearance = (pal && pal.light) ? 'light' : (S.followSystem ? systemAppearance : 'dark');
      root.classList.toggle('no-animate', !S.animate);
      countUpdates();
      bindSearch();
      paint({ entrance: true });
      var demo = new URLSearchParams(location.search).get('act');
      if (demo) runAct(demo);
      requestAnimationFrame(function(){ requestAnimationFrame(function(){
        if (S.animate) root.classList.add('theme-anim');
      }); });
      if (q.get('debug') === '1') {
        var cs = getComputedStyle(root);
        document.title = [S.palette, S.appearance, root.getAttribute('data-palette'), root.getAttribute('data-appearance'),
          cs.getPropertyValue('--content').trim(), cs.getPropertyValue('--card').trim(),
          getComputedStyle(document.querySelector('.content')).backgroundColor,
          cs.getPropertyValue('--accent').trim(), cs.getPropertyValue('--text').trim(),
          root.matches(':root[data-palette="paper"]') ? 'matches' : 'nomatch',
          getComputedStyle(document.querySelector('.artboard')).backgroundImage.slice(0,40)].join('|');
      }
    });
  }

  /* Preview harness: ?act=... drives one interaction, so a state can be rendered and checked
     without a shell. Used by the frame checks; harmless in the app. */
  function runAct(spec){
    setTimeout(function(){
      var parts = spec.split(':'), what = parts[0], arg = parts[1];
      if (what === 'detail') { Hub.nav('detail', arg || (Hub.S.apps[0] && Hub.S.apps[0].id)); }
      else if (what === 'page') { Hub.nav(arg || 'home'); }
      else if (what === 'search') { var el = document.getElementById('search'); el.value = arg || ''; Hub.S.query = el.value;
        document.getElementById('searchbox').classList.toggle('filled', !!el.value); applySearch(); }
      else if (what === 'palette') { Hub.setPalette(arg || 'paper'); }
      else if (what === 'lang') { Hub.setLang(arg || 'ar'); }
      else if (what === 'download') { Hub.bridge.request('app.download', { id: arg || 'transfer' }).catch(function(){}); }
      else if (what === 'menu') { var c = document.querySelector('[data-act="more"]'); if (c) openMenu(c, (Hub.S.apps[0] || {}).id); }
      else if (what === 'anim') { Hub.S.animate = arg !== '0'; document.documentElement.classList.toggle('no-animate', !Hub.S.animate); paint(); }
    }, 350);
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
  else boot();

  /* Small hook used by the frame checks and by the shell's menu commands. */
  Hub.nav = go;
  Hub.setLang = function(l){ S.lang = l; paint(); };
  Hub.setPalette = setPalette;
})();
