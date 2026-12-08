// The mockup's own icon paths, so a glyph in the app is the glyph in the design.
const P = {
  "home": "<path d=\"M4 10.4 12 4l8 6.4V19a1.6 1.6 0 0 1-1.6 1.6h-3.6v-5.6H9.2v5.6H5.6A1.6 1.6 0 0 1 4 19z\"/>",
  "grid": "<rect x=\"4\" y=\"4\" width=\"7\" height=\"7\" rx=\"2\"/><rect x=\"13\" y=\"4\" width=\"7\" height=\"7\" rx=\"2\"/><rect x=\"4\" y=\"13\" width=\"7\" height=\"7\" rx=\"2\"/><rect x=\"13\" y=\"13\" width=\"7\" height=\"7\" rx=\"2\"/>",
  "download": "<circle cx=\"12\" cy=\"12\" r=\"8.4\"/><path d=\"M12 8v7.2m0 0 2.8-2.8M12 15.2 9.2 12.4\"/>",
  "palette": "<circle cx=\"12\" cy=\"12\" r=\"8.4\"/><circle cx=\"9.2\" cy=\"9.6\" r=\"1.1\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"14.6\" cy=\"10.4\" r=\"1.1\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"10.4\" cy=\"14.8\" r=\"1.1\" fill=\"currentColor\" stroke=\"none\"/>",
  "sliders": "<path d=\"M4 8h9M17 8h3M4 16h3M11 16h9\"/><circle cx=\"15\" cy=\"8\" r=\"2.1\"/><circle cx=\"9\" cy=\"16\" r=\"2.1\"/>",
  "search": "<circle cx=\"11\" cy=\"11\" r=\"6.4\"/><path d=\"M15.8 15.8 20 20\"/>",
  "chevL": "<path d=\"M14.5 6 8.5 12l6 6\"/>",
  "chevR": "<path d=\"M9.5 6l6 6-6 6\"/>",
  "ellipsis": "<circle cx=\"6\" cy=\"12\" r=\"1.5\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"12\" cy=\"12\" r=\"1.5\" fill=\"currentColor\" stroke=\"none\"/><circle cx=\"18\" cy=\"12\" r=\"1.5\" fill=\"currentColor\" stroke=\"none\"/>",
  "check": "<path d=\"M5 12.8 9.6 17.4 19 8\"/>",
  "refresh": "<path d=\"M20 12a8 8 0 1 1-2.6-5.9\"/><path d=\"M20 4.5V9h-4.5\"/>",
  "undo": "<path d=\"M4 10h9.2a5.4 5.4 0 0 1 0 10.8H8\"/><path d=\"M7.4 6.6 4 10l3.4 3.4\"/>",
  "globe": "<circle cx=\"12\" cy=\"12\" r=\"8.4\"/><path d=\"M3.6 12h16.8M12 3.6c2.4 2.6 2.4 14.2 0 16.8M12 3.6c-2.4 2.6-2.4 14.2 0 16.8\"/>",
  "doc": "<path d=\"M6.4 4h7.2L18 8.4V20H6.4z\"/><path d=\"M13.4 4v4.6H18\"/><path d=\"M9 13h6M9 16.4h4\"/>",
  "arrowUpRight": "<path d=\"M8 16 16 8M9.4 8H16v6.6\"/>",
  "build": "<path d=\"M14.4 6.2a3.8 3.8 0 0 0 4.9 4.9L11 19.4a2 2 0 0 1-2.8 0l-1.6-1.6a2 2 0 0 1 0-2.8z\"/><path d=\"M13.2 7.4 16.6 10.8\"/>",
  "chip": "<rect x=\"7\" y=\"7\" width=\"10\" height=\"10\" rx=\"2.2\"/><path d=\"M10 4v3M14 4v3M10 17v3M14 17v3M4 10h3M4 14h3M17 10h3M17 14h3\"/>"
};

export function icon(name, size = 15, cls = "", sw = 1.7) {
  return `<svg class="ic ${cls}" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none"
    stroke="currentColor" stroke-width="${sw}" stroke-linecap="round" stroke-linejoin="round">${P[name] ?? ""}</svg>`;
}