# Kapwa Web UI Conventions

Follow shadcn/ui and SpartanNG (Nova) defaults so pages stay calm, cohesive, and low-noise.

## Visual language

- **Use SpartanNG defaults first.** Prefer default component styles (e.g., muted pill `<hlm-tabs-list>`, `hlmCard`, `hlm-switch`, `hlm-checkbox`, `hlm-collapsible`) over custom CSS overrides or underline hacks.
- **Avoid nested boxes.** Do not wrap individual checkboxes, toggles, or small option groups in bordered cards inside an outer card. Use flat rows, aligned grids, and subtle hairline dividers.
- **Reserve `primary` for primary actions.** Keep solid `bg-primary` fills for primary CTAs (`Save`, submit). Use muted pill tracks for segmented controls (`<hlm-toggle-group type="single" [nullable]="false">`), taking the look from `src/app/core/segmented.ts` (copied from the tabs: a `bg-muted rounded-lg p-[3px]` track, and a selected item in `bg-background` with a small shadow, in dark `bg-input/30` with `border-input`), and `secondary` or `outline` for selected preset chips and status badges.
- **Keep copy terse and use progressive disclosure.** Avoid repeating the same information in headings, descriptions, and summaries, and avoid multi-line descriptions on every checkbox. Tuck granular/custom controls behind `hlm-collapsible` when presets cover the common case; never auto-collapse it while the user is editing.
- **Verify visually.** After meaningful UI or layout changes, inspect the rendered page in the browser for spacing, column alignment, and contrast before finishing.

## Settings pages

Use `src/app/admin/access.page.ts` as the reference pattern for admin and settings screens:

- **Auto-save vs. explicit Save:** Independent toggles save immediately (with `askToConfirm` from `src/app/edit/open-dialog.ts` if high-impact). Grouped or interdependent settings live in a card with a tinted footer (`bg-muted/30`) and an explicit bottom-right `Save` button.
- **Dirty state:** Keep `Save` disabled when clean. When dirty, show `Unsaved changes` and `Discard` alongside `Save`; after saving, show a brief `Saved` check.
- **Reset to defaults:** Return canonical `defaults` from the settings `GET` endpoint. Show a quiet `ghost` `Reset to defaults` button in the card header only when values differ from defaults, and have it stage defaults into the form (marking the card dirty) rather than writing immediately.
- **Leave protection:** Every route that shows a component has `unsavedChangesGuard` (`src/app/core/unsaved-changes.guard.ts`), which `app.routes.ts` adds, so a manual-save page only implements `HasUnsavedChanges`. Add a `window:beforeunload` handler on the page component.

## Running tests

- Use `HOME=/tmp npm --prefix src/Kapwa.Web run test:ci` (or append `-- --include src/app/.../*.spec.ts` for a single spec) so Angular CLI runs non-interactively without reading `~/.angular-config.json` or prompting for autocompletion/analytics.
