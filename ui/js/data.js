/* The shapes the UI expects from the shell, and a fallback so the UI can be opened
   in a plain browser while it is being built. The fallback never ships: a shell is
   always present in the app. */
import { invoke } from './bridge.js';

export const fallbackRows = [
  {
    id: 'transfer', title: 'Transfer', subtitle: 'Copy, verify, resume',
    icon: 'img/transfer-256.png', card: 'img/transfer-card.png', hero: 'img/transfer-hero.png',
    version: '1.0.9', installed: '', update: true, size: '11.1 MB', category: 'Utilities',
    notes: 'A source drive that goes away no longer fails every file one by one.'
  },
  {
    id: 'project-archiver', title: 'Project Archiver', subtitle: 'Archive and restore',
    icon: 'img/project-archiver-256.png', card: 'img/project-archiver-card.png', hero: 'img/project-archiver-hero.png',
    version: '0.2.8', installed: '0.2.7', update: true, size: '113.6 MB', category: 'Utilities',
    notes: 'One copy runs at a time, and a second launch asks the running one for its window.'
  },
  {
    id: 'video-assets', title: 'Video Assets', subtitle: 'Scenes, notes, media',
    icon: 'img/video-assets-256.png', card: 'img/video-assets-card.png', hero: 'img/video-assets-hero.png',
    version: '0.1.6', installed: '0.1.6', update: false, size: '48 MB', category: 'Video',
    notes: 'The lock is taken before the settings and the index are read.'
  },
  {
    id: 'matbo-hub', title: 'MatboHub', subtitle: 'Every app, one place',
    icon: 'img/matbohub-256.png', card: 'img/matbohub-card.png', hero: 'img/matbohub-hero.png',
    version: '0.1.61', installed: '0.1.60', update: true, size: '9.9 MB', category: 'Utilities',
    notes: 'The Themes page opens, and English wears Inter.'
  }
];

export async function rows() {
  try {
    const answer = await invoke('catalog:rows');
    if (Array.isArray(answer?.rows) && answer.rows.length) return answer.rows;
  } catch { /* no shell: the fallback is what a browser sees */ }
  return fallbackRows;
}

export async function settings() {
  try {
    return await invoke('settings:get');
  } catch {
    return { theme: 'dark', lang: 'en', animation: true };
  }
}

export async function transfers() {
  try {
    return (await invoke('transfer:list'))?.transfers ?? [];
  } catch {
    return [];
  }
}
