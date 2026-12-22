# Logo

Kapwa's mark is a K: a person's two parent lines, woven over and under a stem.

- `icon.svg`: the mark on its ube tile
- `mark.svg`: the mark alone, for light backgrounds
- `mark-dark.svg`: the mark alone, for dark backgrounds

The three hold the same two paths, as an SVG file on its own can't share another's: change the drawing in all of them together, and render `apple-touch-icon.png`, `icon-192.png`, `icon-512.png` and `icon-maskable-512.png` in `src/Kapwa.Web/public` from it again, the maskable one without the tile's rounded corners.

A bolder drawing serves small sizes. `src/Kapwa.Web/src/app/shell/logo.ts` in the sidebar and `src/Kapwa.Web/public/favicon.svg` in the browser tab hold the same two paths: change them together, and render `favicon.ico` beside the SVG from it again, at 16, 32 and 48 px.
