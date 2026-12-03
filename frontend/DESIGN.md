# Design System — SAMSync 2.0

## Mode & Visual Direction
- **Surface Mode:** `Operate` (internal Softcat SAM Operations Cockpit for 20–40 users).
- **Direction:** Softcat Purple Executive Operations Cockpit — restrained neutral surfaces (`#f6f5f9` light / `#0c0b14` dark) paired with deep Softcat Purple navigation chrome (`#271147` / `#180c2c`) and crisp violet interactive accents (`#6d28d9` / `#8b5cf6`).

---

## Color Tokens (`src/styles.css`)

| Token | Light Mode | Dark Mode | Role |
|---|---|---|---|
| `--brand-dark` | `#190b30` | `#0e071a` | Brand header & deepest nav surface |
| `--brand` | `#271147` | `#180c2c` | Primary sidebar & dialog headers |
| `--accent` | `#6d28d9` | `#8b5cf6` | Primary CTAs, active nav, focus rings, links |
| `--accent-hover` | `#5b21b6` | `#7c3aed` | Hover state on primary buttons |
| `--bg` | `#f6f5f9` | `#0c0b14` | Application canvas background |
| `--surface` | `#ffffff` | `#141322` | Cards, tables, topbar, modals |
| `--surface-alt` | `#f9f7fd` | `#1c1a2e` | Table headers, detail fields, segmented tab tracks |
| `--border` | `#e4dff0` | `#2a2740` | Standard 1px hairline borders |
| `--border-strong` | `#cfc6e6` | `#3d385c` | Interactive input & button borders |
| `--text` | `#161124` | `#f1f0f7` | Primary foreground text |
| `--muted` | `#61587a` | `#a5a0bd` | Secondary labels & metadata |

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
1. **No one-sided accent bars on rounded containers** (`border-left: 4px` / `border-top: 3px` eliminated across `.kpi-card`, `.alert-info`, and renewal cards in favor of uniform `1px` full borders and surface tints).
2. **Segmented Pill Tabs (`.tabs`):** Elevated active pill inside a subtle `--surface-alt` track.
3. **Actionable First Viewport (`HomePage.tsx`):** Daily SAM Triage Cockpit prioritizing HOT Customer Escalations, Renewal Watchlist, Server Health Exceptions, and Open Cases/Mappings.
4. **Global Accelerators:** `Ctrl+K` Command Palette (`CommandPalette.tsx`), `?` Contextual Help & Glossary Drawer (`HelpDrawer.tsx`), `Ctrl+S` detail workspace save, `Ctrl+Enter` comment submit, and `Esc` dialog close.
5. **Accessibility (WCAG 2.1 AA):** Global `:focus-visible` outlines (`2px solid var(--accent)`), semantic `<Link>` rows, `<button aria-expanded>` accordions, `role="dialog" aria-modal="true"`, `<label htmlFor>`, and screen-reader `.sr-only` text for status icons.
