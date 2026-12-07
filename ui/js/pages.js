/* Page builders. The markup and class names are the approved mockup's, so app.css styles them
   exactly as the stills show. Only the content now comes from state instead of a Python script. */
window.Hub = window.Hub || {};
(function(){
  var I = Hub.icon, T = Hub.T;

  var PALETTES = [
    { id:'matbo',    name:'Matbo',    bg:'#1B1B1E', card:'#242428', accent:'#D9824E' },
    { id:'midnight', name:'Midnight', bg:'#101827', card:'#18223A', accent:'#5B8CFF' },
    { id:'paper',    name:'Paper',    bg:'#F5F5F7', card:'#FFFFFF', accent:'#C8703D', light:true },
    { id:'graphite', name:'Graphite', bg:'#232326', card:'#2C2C31', accent:'#A9B0BC' },
    { id:'amber',    name:'Amber',    bg:'#211A12', card:'#2C2317', accent:'#E0A33E' },
    { id:'ink',      name:'Ink',      bg:'#0D1416', card:'#142023', accent:'#38B2A3' }
  ];
  var ACCENTS = ['#C8703D','#4C8DFF','#3AAE7A','#D9538A','#8B6BE0','#A9B0BC','#D9503F'];
  Hub.PALETTES = PALETTES;

  function esc(s){ return String(s).replace(/[&<>"]/g, function(c){ return ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'})[c]; }); }

  function sidebar(active){
    var items = [['home','nav_home','home',null],['apps','nav_apps','grid',null],
                 ['updates','nav_updates','download',String(Hub.S.updatesCount || 0)],['themes','nav_themes','palette',null]];
    var out = '<div class="nav">';
    items.forEach(function(it){
      var badge = it[3] && it[3] !== '0' ? '<span class="badge">' + it[3] + '</span>' : '';
      out += '<div class="row' + (it[0] === active ? ' on' : '') + '" data-nav="' + it[0] + '">' + I(it[2],15) +
             '<span>' + T(it[1]) + '</span>' + badge + '</div>';
    });
    out += '</div><div class="side-bottom">';
    out += '<div class="row' + (active === 'settings' ? ' on' : '') + '" data-nav="settings">' + I('sliders',15) + '<span>' + T('nav_settings') + '</span></div>';
    out += '<div class="side-sep"></div>';
    out += '<div class="row" data-act="lang">' + I('globe',15) + '<span>' + T('other_lang') + '</span></div>';
    out += '</div>';
    return out;
  }

  function card(a){
    var act, ver;
    if (a.onDisk === false && !a.progress && !a.ready){
      act = '<span class="pill up" data-act="restart" data-id="' + a.id + '">' + T('install') + '</span>';
      ver = '<span class="ltr">' + a.latest + '</span><span>\u00b7 ' + T('not_installed') + '</span>';
    } else if (a.ready && !a.progress){
      act = '<span class="pill up" data-act="restart" data-id="' + a.id + '">' + T('install') + '</span>';
      ver = '<span class="ltr">' + a.inst + ' \u2192 ' + a.latest + '</span>';
    } else if (a.update){
      act = '<span class="pill up" data-act="update" data-id="' + a.id + '">' + T('update') + '</span>';
      ver = '<span class="ltr">' + a.inst + ' \u2192 ' + a.latest + '</span>';
    } else {
      act = '<span class="pill op" data-act="open" data-id="' + a.id + '">' + I('arrowUpRight',12) + ' ' + T('open') + '</span>';
      ver = '<span class="ltr">' + a.latest + '</span><span>· ' + T('uptodate') + '</span>';
    }
    var busy = a.progress ? '<div class="bar"><i style="width:' + a.progress.pct + '%"></i></div>' : '';
    var verline = a.progress ? '<div class="rate"><span class="ltr">' + a.progress.pct + '%</span><span>' + esc(a.progress.text || '') + '</span></div>' : ver;
    return '<div class="card reveal' + (a.progress ? ' busy' : '') + '" data-app="' + a.id + '">' +
      '<div class="art" style="background-image:url(' + a.card + ')"><div class="veil"></div></div>' +
      '<div class="strip"><img src="' + a.icon + '"><div><div class="nm">' + esc(Hub.appname(a)) + '</div>' +
      '<div class="ver">' + verline + '</div></div><div class="act">' + act + '</div>' + busy + '</div></div>';
  }

  /* The version line in Settings follows the build that is running. In the stills it reads
     0.1.60; on the machine it reads whatever the engine reports. */
  function versionLine(){
    var hub = (Hub.S.hardware && Hub.S.hardware.hub) ? String(Hub.S.hardware.hub).split(' \u00b7 ')[0] : '0.1.60';
    return T('version_line').replace('0.1.60', hub);
  }

  function hwBlock(grid){
    var h = Hub.S.hardware || {};
    var rows = [['macOS',h.os],['Machine',h.machine],['Memory',h.memory],['Graphics',h.graphics],['Hub',h.hub]];
    var lines = rows.map(function(r){ return '<div class="l"><span>' + r[0] + '</span><span class="ltr">' + esc(r[1] || '') + '</span></div>'; }).join('');
    return '<div class="hw"><div class="t">' + I('chip',12) + ' ' + T('report_includes') + '</div>' +
      (grid ? '<div class="hwgrid">' + lines + '</div>' : lines) +
      '<div class="note">' + T('report_note') + '</div></div>';
  }

  function home(){
    var apps = Hub.S.apps, hero = apps[0] || {};
    var heroNotes = (Hub.S.lang === 'ar' && hero.notes_ar && hero.notes_ar.length) ? hero.notes_ar : (hero.notes_en || []);
    var hsub = (Hub.S.lang === 'ar' ? (hero.desc_ar || hero.desc) : hero.desc) || heroNotes[0] || '';
    var htitle = esc(Hub.appname(hero)) + (hero.latest ? ' ' + esc(hero.latest) : '');
    var cta = hero.update ? T('update') : (hero.onDisk === false ? T('install') : T('open'));
    var dots = apps.map(function(a,i){
      return '<div class="dot' + (i === 0 ? ' on' : '') + '">' + (i === 0 ? esc(Hub.appname(a)) : '') + '</div>';
    }).join('');
    var heroArt = hero.hero ? '<div class="bg" style="background-image:url(' + hero.hero + ')"></div>' : '<div class="bg noart"></div>';
    var heroHtml =
      '<div class="hero">' + heroArt + '<div class="scrim"></div>' +
      '<div class="arrow l">' + I('chevL',15,'mirror') + '</div><div class="arrow r">' + I('chevR',15,'mirror') + '</div>' +
      '<div class="body"><div class="eyebrow">' + T('eyebrow') + '</div><div class="htitle">' + htitle + '</div>' +
      '<div class="hsub">' + esc(hsub) + '</div><div class="hbtns">' +
      '<span class="btn accent" data-app="' + hero.id + '">' + cta + '</span>' +
      '<span class="btn glass" data-app="' + hero.id + '">' + T('hero_cta2') + '</span></div></div>' +
      '<div class="dots">' + dots + '</div></div>';

    var upd = apps.filter(function(a){ return a.update; });
    var inst = apps.filter(function(a){ return !a.update; });
    var body = heroHtml +
      '<div class="shead reveal" data-head="updates"><h2>' + T('sec_updates') + '</h2>' +
      '<span class="meta">' + (upd.length ? upd.length + ' ' + T('to_install') : T('up_to_date')) + '</span>' +
      '<div class="tools"><span class="btn ghost" data-act="check">' + I('refresh',13) + ' ' + T('check_again') + '</span>' +
      '<span class="btn accent" data-act="updateall">' + T('update_all') + '</span></div></div>' +
      '<div class="grid2" data-section="updates">' + (upd.length ? upd.map(card).join('') : '') + '</div>' +
      '<div class="shead reveal" data-head="installed"><h2>' + T('sec_installed') + '</h2>' +
      '<span class="meta">' + inst.length + ' ' + (inst.length === 1 ? T('app_one') : T('nav_apps')) + '</span></div>' +
      '<div class="grid2" data-section="installed">' + inst.map(card).join('') + '</div>';
    return body;
  }

  function appsPage(){
    var list = Hub.S.apps;
    return '<div class="apps-page"><div class="page-title">' + T('apps_title') + '</div>' +
      '<div class="page-sub">' + T('apps_sub') + '</div>' +
      '<div class="grid3">' + list.map(card).join('') + '</div></div>';
  }

  function updates(){
    var upd = Hub.S.apps.filter(function(a){ return a.update; });
    var hub = Hub.S.hub || {};
    var hubInst = hub.inst || '';
    var hubLatest = hub.latest || hubInst;
    var hubBtn = (hubInst && hubLatest && hubInst !== hubLatest)
      ? '<span class="btn accent" data-act="update" data-id="matbo-hub">' + T('update') + '</span>'
      : '<span class="meta">' + T('up_to_date') + '</span>';
    var tools = '<div class="tools">' +
      '<div class="tog' + (Hub.S.autoUpdate ? ' on' : '') + '" data-act="toggle-autoupdate"><div class="kn"></div></div>' +
      '<span class="meta">' + T('auto_update') + '</span>' +
      '<span class="btn ghost" data-act="check">' + I('refresh',13) + ' ' + T('check_again') + '</span>' +
      '<span class="btn accent" data-act="updateall">' + T('update_all') + '</span></div>';
    return '<div class="updates-page"><div class="page-title">' + T('updates_title') + '</div>' +
      '<div class="page-sub">' + (upd.length ? upd.length + ' ' + T('to_install') : T('all_current')) + '</div>' +
      '<div class="shead reveal" data-head="updates">' + tools + '</div>' +
      '<div class="grid2" data-section="updates">' + upd.map(card).join('') + '</div>' +
      '<div class="gt hubrow">' + T('hub_row') + '</div>' +
      '<div class="sgroup"><div class="srow"><div><div class="lab">MatboHub</div>' +
      '<div class="hint">' + T('hub_hint') + '</div></div>' +
      '<div class="ctl"><span class="ltr meta">' + esc(hubInst) + (hubLatest !== hubInst ? ' \u2192 ' + esc(hubLatest) : '') + '</span>' + hubBtn + '</div>' +
      '</div></div></div>';
  }

  function detail(){
    var a = Hub.S.apps.filter(function(x){ return x.id === Hub.S.detailId; })[0] || Hub.S.apps[0] || {};
    var notes = ((Hub.S.lang === 'ar' && a.notes_ar && a.notes_ar.length) ? a.notes_ar : (a.notes_en || []));
    var shots = (a.shots || []).map(function(s){
      return '<div class="s" data-act="shot" data-src="' + s + '" style="background-image:url(' + s + ')"></div>';
    }).join('');
    var backups = a.backups || [];
    var hist = (a.history || []).map(function(h){
      var tag;
      if (h[0] === a.inst) tag = '<span class="tag">' + T('installed_tag') + '</span>';
      else if (h[0] === a.latest) tag = '<span class="tag on">' + T('latest') + '</span>';
      else tag = '';
      var btn = (backups.length && h[0] === backups[0])
        ? '<span class="btn sm" data-act="rollback" data-id="' + a.id + '">' + T('restore') + '</span>' : '';
      return '<div class="vhr"><span class="ver ltr">' + h[0] + '</span>' + tag + '<span class="d">' + (h[1] || '') + '</span>' + btn + '</div>';
    }).join('');
    var sub = esc((Hub.S.lang === 'ar' ? (a.desc_ar || a.desc) : a.desc) || '') + (a.repo ? ' \u00b7 ' + esc(a.repo) : '');
    var instLabel = a.inst ? a.inst : T('not_installed');
    var latestLabel = a.latest ? a.latest : '\u2014';
    var sizeLabel = a.size || '\u2014';
    var pubLabel = a.published || '\u2014';
    var notesHtml = notes.length ? '<h3 class="h3">' + T('whatsnew') + (a.latest ? ' ' + a.latest : '') + '</h3><ul class="notes">' +
      notes.map(function(n){ return '<li>' + esc(n) + '</li>'; }).join('') + '</ul>' : '';
    var shotsHtml = shots ? '<h3 class="h3" style="margin-top:18px">' + T('screenshots') + '</h3><div class="shots">' + shots + '</div>' : '';
    var showLine = (a.progress || a.ready) && Hub.S.laterId !== a.id;
    var lineText = a.progress ? (a.progress.text || '')
      : T('restart_line').replace('1.0.9', a.latest || '').replace('MatboHub', Hub.appname(a));
    var pline = !showLine ? '' :
      '<div class="pline"><div class="txt"><span style="color:var(--accent);display:inline-flex;vertical-align:-2px">' + I('check',13) + '</span> ' +
      esc(lineText) + '</div><div class="acts">' +
      '<span class="btn" data-act="later">' + T('later') + '</span>' +
      '<span class="btn accent" data-act="restart" data-id="' + a.id + '">' + T('restart_now') + '</span></div></div>';
    return '<div class="back" data-nav="apps">' + I('chevL',13,'mirror') + ' ' + T('back') + '</div>' +
      '<div class="dhead reveal"><img src="' + a.icon + '"><div><h1>' + esc(Hub.appname(a)) + '</h1>' +
      '<div class="sub">' + sub + '</div></div>' +
      '<div class="acts"><span class="btn" data-act="check">' + I('refresh',13) + ' ' + T('check_again') + '</span>' +
      '<span class="btn" data-act="rollback" data-id="' + a.id + '">' + I('undo',13) + ' ' + T('roll_back') + '</span>' +
      '<span class="circ" data-act="more">' + I('ellipsis',14) + '</span></div></div>' +
      '<div class="vcard reveal"><div class="vrow">' +
      '<div class="vitem"><div class="k">' + T('installed') + '</div><div class="v ltr">' + instLabel + '</div></div>' +
      '<div class="vitem"><div class="k">' + T('latest') + '</div><div class="v ltr">' + latestLabel + '</div></div>' +
      '<div class="vitem"><div class="k">' + T('size') + '</div><div class="v ltr">' + sizeLabel + '</div></div>' +
      '<div class="vitem"><div class="k">' + T('published') + '</div><div class="v ltr">' + pubLabel + '</div></div></div>' +
      '<div class="prog"><div class="in" style="width:' + (a.progress ? a.progress.pct : 100) + '%"></div></div>' + pline + '</div>' +
      '<div class="cols"><div>' + notesHtml + shotsHtml + '</div>' +
      '<div><div class="side-card"><div class="kv"><span>' + T('installed') + '</span><b class="ltr">' + instLabel + '</b></div>' +
      '<div class="kv"><span>' + T('latest') + '</span><b class="ltr">' + latestLabel + '</b></div>' +
      '<div class="kv"><span>' + T('size') + '</span><b class="ltr">' + sizeLabel + '</b></div>' +
      '<div class="kv"><span>' + T('published') + '</span><b class="ltr">' + pubLabel + '</b></div>' +
      '<div style="margin-top:11px"><span class="btn" style="width:100%;justify-content:center" data-act="report" data-id="' + a.id + '">' + I('doc',13) + ' ' + T('send_report') + '</span></div>' +
      hwBlock(false) + '</div></div></div>' +
      (hist ? '<div class="vhist"><h3 class="h3">' + T('version_history') + '</h3><div class="vh">' + hist + '</div></div>' : '');
  }

  function themes(){
    var cur = Hub.S.palette;
    var tiles = PALETTES.map(function(p){
      var fg = p.light ? 'rgba(0,0,0,.35)' : 'rgba(255,255,255,.32)';
      return '<div class="tile' + (p.id === cur ? ' on' : '') + '" data-act="palette" data-palette-id="' + p.id + '">' +
        '<div class="prev" style="background:' + p.bg + '">' +
        '<div class="sb" style="background:' + p.card + '"></div>' +
        '<div class="pn" style="background:' + p.card + '">' +
        '<div class="bar" style="background:' + fg + ';width:52%"></div>' +
        '<div class="bar" style="background:' + fg + ';width:34%"></div>' +
        '<div class="cr"><div class="c" style="background:' + p.accent + '"></div><div class="c" style="background:' + p.card + '"></div></div>' +
        '<div class="bar" style="background:' + fg + ';width:44%;margin-top:4px"></div>' +
        '</div></div><div class="cap">' + p.name + (p.id === cur ? '<span class="now">' + I('check',11) + ' ' + T('current') + '</span>' : '') + '</div></div>';
    }).join('');
    var sw = ACCENTS.map(function(c,i){
      return '<div class="sw' + (i === 0 ? ' on' : '') + '" style="background:' + c + '" data-act="accent" data-color="' + c + '"></div>';
    }).join('');
    var hero = Hub.S.apps[0];
    return '<div class="page-title reveal">' + T('themes_title') + '</div><div class="page-sub reveal">' + T('themes_sub') + '</div>' +
      '<div class="tgrid reveal">' + tiles + '</div>' +
      '<div class="accents reveal"><span class="lab">' + T('accent') + '</span>' + sw +
      '<span class="right">' + T('accent_toggle') + '<div class="tog on"><div class="kn"></div></div></span></div>' +
      '<div class="pvwrap reveal"><div class="pvlabel">' + T('preview') + '</div><div class="pv">' +
      '<div class="pvrail"><div class="r on"></div><div class="r"></div><div class="r"></div><div class="r"></div><div class="r"></div></div>' +
      '<div class="pvmain"><div class="pvhero" style="background-image:url(' + hero.hero + ')">' +
      '<div class="s"></div><div class="e">' + T('eyebrow') + '</div><div class="t">' + T('hero_title') + '</div></div>' +
      '<div class="pvrow"><div class="pvc" style="background-image:url(' + hero.card + ')"></div>' +
      '<div class="pvc" style="background-image:url(' + Hub.S.apps[2].card + ')"></div>' +
      '<div class="pvc" style="background-image:url(' + Hub.S.apps[1].card + ')"></div></div></div></div></div>';
  }

  function settings(){
    function row(label, hint, ctl){
      var h = hint ? '<div class="hint">' + hint + '</div>' : '';
      return '<div class="srow"><div><div class="lab">' + label + '</div>' + h + '</div><div class="ctl">' + ctl + '</div></div>';
    }
    var sel = function(txt){ return '<span class="select">' + txt + ' ' + I('chevR',11,'mirror') + '</span>'; };
    var tog = function(on, act){ return '<div class="tog' + (on ? ' on' : '') + '" data-act="' + act + '"><div class="kn"></div></div>'; };
    var langSeg = '<div class="seg"><div class="s' + (Hub.S.lang === 'en' ? ' on' : '') + '" data-act="lang-en">English</div>' +
                  '<div class="s' + (Hub.S.lang === 'ar' ? ' on' : '') + '" data-act="lang-ar">العربية</div></div>';
    return '<div class="page-title reveal">' + T('settings_title') + '</div><div class="page-sub reveal">MatboHub 0.1.60</div>' +
      '<div class="gt reveal">' + T('g_updates') + '</div><div class="sgroup reveal">' +
      row(T('check_every'), '', sel(T('minutes')) + '<span class="btn" data-act="check">' + I('refresh',13) + ' ' + T('check_now') + '</span>') +
      row(T('channel'), '', sel(T('stable'))) + '</div>' +
      '<div class="gt reveal">' + T('g_look') + '</div><div class="sgroup reveal">' +
      row(T('themes_row'), '', '<span class="select" data-act="nav-themes">' + (Hub.PALETTES.filter(function(p){ return p.id === Hub.S.palette; })[0] || {}).name + ' ' + I('chevR',11,'mirror') + '</span>') +
      row(T('anim'), T('anim_hint'), tog(Hub.S.animate, 'toggle-anim')) +
      row(T('follow_sys'), '', tog(Hub.S.followSystem, 'toggle-sys')) + '</div>' +
      '<div class="gt reveal">' + T('g_reports') + '</div><div class="sgroup reveal">' +
      row(T('auto_report'), T('auto_report_hint'), tog(Hub.S.autoReport !== false, 'toggle-report')) +
      '<div class="hwr"><div style="display:flex;align-items:center;gap:10px;margin-bottom:11px">' +
      '<span class="btn" data-act="report">' + I('doc',13) + ' ' + T('send_report') + '</span></div>' + hwBlock(true) + '</div></div>' +
      '<div class="gt reveal">' + T('g_lang') + '</div><div class="sgroup reveal">' +
      row(T('lang_label'), T('lang_hint'), langSeg) + '</div>' +
      '<div class="vline reveal">' + versionLine() + '</div>';
  }

  Hub.pages = { sidebar: sidebar, card: card, home: home, apps: appsPage, updates: updates, detail: detail, themes: themes, settings: settings, hwBlock: hwBlock, esc: esc };
})();
