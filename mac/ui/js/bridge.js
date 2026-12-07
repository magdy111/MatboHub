/* The one file that knows which shell it is running in. Everything else talks to Hub.bridge.
   Contract: hub.bridge.v1  (see BRIDGE.md). Requests: {id, cmd, args} out, {id, ok, data|error} back.
   Events from native: {event, data}. */
window.Hub = window.Hub || {};
(function(){
  var mac = !!(window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.hub);
  var win = !!(window.chrome && window.chrome.webview);
  var seq = 0, pending = Object.create(null), listeners = Object.create(null), fake = null;

  function fire(event, data){
    (listeners[event] || []).forEach(function(fn){ try { fn(data); } catch(e) { console.error(e); } });
  }

  /* native -> UI replies and events */
  window.__hub = {
    resolve: function(id, ok, payload){
      var p = pending[id]; if (!p) return; delete pending[id];
      if (ok) p.resolve(payload); else p.reject(payload);
    },
    emit: function(event, data){ fire(event, data); }
  };

  function send(cmd, args){
    var id = 'r' + (++seq);
    return new Promise(function(resolve, reject){
      pending[id] = { resolve: resolve, reject: reject };
      var msg = { id: id, cmd: cmd, args: args || {} };
      try {
        if (mac) window.webkit.messageHandlers.hub.postMessage(msg);
        else if (win) window.chrome.webview.postMessage(msg);
        else if (fake) fake(msg);
        else throw new Error('no shell');
      } catch (e) { delete pending[id]; reject(e); }
      setTimeout(function(){ if (pending[id]) { delete pending[id]; reject(new Error('timeout ' + cmd)); } }, 20000);
    });
  }

  if (win) {
    window.chrome.webview.addEventListener('message', function(e){
      var m = e.data;
      if (m && m.id && pending[m.id]) { var p = pending[m.id]; delete pending[m.id]; m.ok ? p.resolve(m.data) : p.reject(m.error); }
      else if (m && m.event) fire(m.event, m.data);
    });
  }

  Hub.bridge = {
    platform: mac ? 'mac' : (win ? 'windows' : 'web'),
    request: send,
    on: function(event, fn){ (listeners[event] = listeners[event] || []).push(fn); },
    /* Used by the browser preview and by the frame checks: a stand-in engine so the UI
       behaves exactly as it does over the real bridge. */
    setFake: function(impl){ fake = impl; },
    hasShell: function(){ return mac || win; }
  };
})();
