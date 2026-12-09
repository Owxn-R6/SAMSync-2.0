# Design System — SAMSync 2.0

## Mode & Visual Direction
- **Surface Mode:** `Operate` (internal Softcat SAM operations workbench for 20–40 consultants, analysts, and commercial staff).
- **Direction:** Calm, Exact Operations Control Desk — neutral matte graphite surfaces in dark mode (`#0f1014` sidebar, `#14151a` canvas, `#1a1b22` cards) and crisp neutral paper in light mode (`#f3f4f6` sidebar, `#f8f9fb` canvas, `#ffffff` cards), keeping Softcat's magenta (`#e052b3` dark / `#b8218e` light) strictly as the focused primary accent.
- **Signature Detail:** Semantic status dots paired with tabular `IBM Plex Mono` operational IDs (`SN-ACC-1042`, `CS0482910`, `SC-INV-NHS02`).
- **Default Theme:** Dark Mode (`#14151a`) with full Light Mode toggle (`samsync_theme_v2` in `localStorage`).

---

## Brand Assets
- **Primary Logo:** [`src/assets/samsync-logo.png`](src/assets/samsync-logo.png) (`447×207` transparent wordmark + circular sync arrows) displayed cleanly in `.sidebar-brand`, `.auth-card-header`, and the Help Drawer, adapted to Light Mode via brightness inversion filter.
- **Favicon:** [`public/favicon.svg`](public/favicon.svg) (`64×64` rounded `#090513` tile).

---

## Color Tokens (`src/styles.css`)

| Token | Light Mode | Dark Mode (Default) | Role |
|---|---|---|---|
| `--sidebar-bg` | `#f3f4f6` | `#0f1014` | Primary sidebar surface |
| `--bg` | `#f8f9fb` | `#14151a` | Application canvas background |
| `--surface` | `#ffffff` | `#1a1b22` | Cards, KPI tiles, accordion panels |
| `--surface-raised` | `#e9ecf1` | `#22242d` | Active navigation row, default secondary buttons |
| `--surface-alt` | `#f3f5f8` | `#17181f` | Table headers, card headers, detail fields, inputs |
| `--border` | `rgba(20, 21, 26, 0.08)` | `rgba(237, 238, 242, 0.08)` | Standard 1px hairline dividers |
| `--border-strong` | `rgba(20, 21, 26, 0.16)` | `rgba(237, 238, 242, 0.15)` | Interactive control & active tab borders |
| `--text` | `#14151a` | `#edeef2` | Primary foreground text |
| `--text-secondary` | `#4a4d5c` | `#a5a8b6` | Secondary body & nav labels |
| `--muted` | `#666a7a` | `#8b8f9f` | Captions, table headers, metadata |
| `--accent` | `#b8218e` | `#e052b3` | Primary CTAs, active nav icon, focus rings |
| `--accent-fg` | `#ffffff` | `#0f1014` | High-contrast text on `--accent` |
| `--accent-hover` | `#991b76` | `#ec6cc3` | Hover state on primary buttons |

### Semantic Status Indicators
- **Success / Compliant / Active:** `--green-fg` (`#5cd199` dark / `#15803d` light) + `--green-bg`
- **Warning / Needs Review / Pending:** `--amber-fg` (`#f2c14e` dark / `#b45309` light) + `--amber-bg`
- **Critical / HOT / Expired:** `--red-fg` (`#f27477` dark / `#b91c1c` light) + `--red-bg`

---

## Typography & Spacing
- **Fonts:** `'IBM Plex Sans', 'Segoe UI', -apple-system, BlinkMacSystemFont, sans-serif` (`400` body, `500` headings/controls/nav), paired with `'IBM Plex Mono', Consolas, monospace` (`.mono-id`, `code`, `.kbd`).
- **Scale & Case:** Sentence case across navigation group labels, KPI labels, and table headers. Strict `4px` spacing rhythm (`4, 8, 12, 16, 20, 24, 32`), `256px` desktop sidebar (sliding drawer on `<= 960px` viewports), `56px` topbar, `12px` cards, `8px` controls.
- **Numerals:** `font-variant-numeric: tabular-nums` enforced across KPI figures, operational IDs, and tables.

---

## Structural Rules
1. **No decorative gradients, glows, or background blobs** on chrome or surfaces; hierarchy relies on neutral surface elevation (`#0f1014` → `#14151a` → `#1a1b22` → `#22242d`) and 1px hairlines.
2. **Consistent Lucide Iconography:** `16px` line icons with `1.5` stroke inheriting muted or secondary text colors (accent color reserved for active navigation icon).
3. **Asymmetric Content Grids:** `1.35fr / 1fr` triage grid (`HomePage.tsx`) and `1.5fr / 1fr` priority comparison + queue summary (`BugsFeaturesPage.tsx`).
4. **Responsive Shell:** Sidebar collapses to a `256px` off-canvas drawer with backdrop at `<= 960px`, while verbose topbar utilities fold gracefully so mobile screens (`390px`) keep zero horizontal overflow.
