# Design System — SAMSync 2.0

## Mode & Visual Direction
- **Surface Mode:** `Operate` (internal Softcat SAM Operations Cockpit for 20–40 users).
- **Direction:** Softcat Purple & Magenta Executive Operations Cockpit — aligned with the sister site's near-black purple canvas (`#090513`), dark plum translucent panels (`rgba(44, 24, 72, 0.5)` / `#351E57`), magenta-pink primary accents (`#F06BC8` dark / `#B8218E` light), soft violet secondary highlights (`#A06BFF` / `#7A3FF1`), and the white SAMSync wordmark logo (`src/assets/samsync-logo.png`).
- **Default Theme:** Dark Mode (`#090513` canvas) with full Light Mode companion toggle (`samsync_theme_v2` in `localStorage`) and `.theme-swatch` preview indicator in the topbar.

---

## Brand Assets & Gradients
- **Primary Logo:** [`src/assets/samsync-logo.png`](src/assets/samsync-logo.png) (`447×207` transparent white wordmark + sync arrows) placed in the `.sidebar-brand` header, the Help Drawer explainer band (`.brand-band`), and the print/PDF footer band (`.print-footer-band`).
- **Favicon:** [`public/favicon.svg`](public/favicon.svg) (`64×64` rounded `#090513` tile with circular sync arrows stroked using `--brand-gradient`).
- **Sync / Accent Gradient (`--brand-gradient`):** `linear-gradient(135deg, #F06BC8 0%, #B8218E 50%, #7A3FF1 100%)` — applied to the `2px` bottom accents of `.sidebar-brand`, `.drawer-header`, `.modal-header`, and the favicon sync stroke.
- **Band / Explainer / Print Gradient (`--band-gradient`):** `linear-gradient(135deg, #1d0b35 0%, #3a1250 52%, #5a1660 100%)` — applied to `.sidebar-brand`, `.sidebar-footer`, `.drawer-header`, `.modal-header`, `.brand-band`, and `@media print` `.print-footer-band`.

---

## Color Tokens (`src/styles.css`)

| Token | Light Mode | Dark Mode (Default) | Role |
|---|---|---|---|
| `--brand-dark` | `#1d0b35` | `#090513` | Deepest brand anchor |
| `--brand` | `#190930` | `#120724` | Primary sidebar background |
| `--brand-mid` | `#351E57` | `#351E57` | Dark plum swatch & active dark tab surface |
| `--accent` | `#B8218E` | `#F06BC8` | Primary CTAs, focus rings, active tab accents |
| `--accent-fg` | `#ffffff` | `#090513` | High-contrast foreground text on primary buttons (≥ 4.5:1 / 7.7:1 AAA in Dark Mode) |
| `--accent-hover` | `#961973` | `#f688d6` | Hover state on primary buttons |
| `--accent-secondary` | `#7A3FF1` | `#A06BFF` | Table links, breadcrumb links, active sort columns |
| `--bg` | `#f7f4fb` | `#090513` | Application canvas background |
| `--surface` | `#ffffff` | `rgba(44, 24, 72, 0.5)` | Cards, KPI tiles, accordion panels (with `backdrop-filter: blur(10px)`) |
| `--surface-solid` | `#ffffff` | `#160c28` | Opaque surfaces for modals, drawers, command palette, toasts, and `<select>` options |
| `--surface-topbar` | `rgba(255, 255, 255, 0.92)` | `rgba(17, 8, 34, 0.86)` | Frosted sticky `.topbar` and `.record-command-bar` |
| `--surface-alt` | `#f4eefb` | `rgba(53, 30, 87, 0.45)` | Table headers, detail fields, triage items, segmented tab tracks |
| `--border` | `#e4d8f2` | `rgba(160, 107, 255, 0.22)` | Standard 1px hairline borders |
| `--border-strong` | `#cbb6e6` | `rgba(160, 107, 255, 0.38)` | Interactive input & button borders |
| `--text` | `#180d2b` | `#f5f1ff` | Primary foreground text |
| `--muted` | `#5f4f7a` | `#b6a6d6` | Secondary labels & metadata |

### Semantic Status Badges
- **Success / Compliant / Active:** `--green-bg` / `--green-fg`
- **Warning / Needs Review / Pending:** `--amber-bg` / `--amber-fg`
- **Critical / HOT / Expired:** `--red-bg` / `--red-fg`
- **Info / Category:** `--blue-bg` / `--blue-fg`
- **Neutral:** `--gray-bg` / `--gray-fg`

---

## Typography & Hierarchy
- **Font Family:** `'Segoe UI Variable', 'Segoe UI', -apple-system, BlinkMacSystemFont, Roboto, sans-serif` (`Consolas` monospace reserved strictly for IDs, URLs, and code editor).
- **Scale:** Fixed Operate scale (`22px` page `<h1>`, `14px` card headings, `14px` body, `13px` table cells, `11.5px` uppercase labels).
- **Numerals:** `font-variant-numeric: tabular-nums` enforced on all KPI values and data tables.

---

## Structural & Component Rules
1. **No one-sided accent bars on rounded containers** (`border-left: 4px` / `border-top: 3px` avoided across `.kpi-card`, `.alert-info`, and renewal cards in favor of uniform `1px` full borders and surface tints).
2. **Segmented Pill Tabs (`.tabs`):** Elevated active pill inside a subtle `--surface-alt` track (`#351E57` active pill in Dark Mode).
3. **Actionable First Viewport (`HomePage.tsx`):** Daily SAM Triage Cockpit prioritizing HOT Customer Escalations, Renewal Watchlist, Server Health Exceptions, and Open Cases/Mappings.
4. **Global Accelerators:** `Ctrl+K` Command Palette (`CommandPalette.tsx`), `?` Contextual Help & Glossary Drawer (`HelpDrawer.tsx`), `Ctrl+S` detail workspace save, `Ctrl+Enter` comment submit, and `Esc` dialog close.
5. **Accessibility (WCAG 2.1 AA):** `#090513` foreground on `#F06BC8` buttons in Dark Mode, `#ffffff` on `#B8218E` in Light Mode, global `:focus-visible` outlines (`2px solid var(--accent)`), semantic `<Link>` rows, `<button aria-expanded>` accordions, `role="dialog" aria-modal="true"`, `<label htmlFor>`, and screen-reader `.sr-only` text for status icons.
