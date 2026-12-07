const { contextBridge, webUtils, ipcRenderer } = require('electron');
contextBridge.exposeInMainWorld('tr', {
  pathOf: f => { try { return webUtils.getPathForFile(f); } catch { return f && f.path; } },
  win: {
    minimize: () => ipcRenderer.send('win:minimize'),
    close: () => ipcRenderer.send('win:close'),
    mini: () => ipcRenderer.send('win:mini'),
    expand: () => ipcRenderer.send('win:expand')
  },
  onPasteOff: fn => ipcRenderer.on('paste:off', () => fn())
});
