# Design System — SAMSync 2.0

## Mode & Visual Direction
- **Surface Mode:** `Operate` (internal Softcat SAM operations workbench for 20–40 consultants, analysts, and commercial staff).
- **Direction:** Softcat Corporate Purple Frame + Calm Operational Workspace — unified corporate purple sidebar (`#22103b` dark / `#291347` light) and matching topbar (`#1b0d30` dark / `#24113d` light with `2px` `#7a3ff1` / `#6628d9` accent rule) framing neutral matte graphite cards in dark mode (`#14151a` canvas, `#1a1b22` cards) and crisp paper surfaces in light mode (`#f8f9fb` canvas, `#ffffff` cards).
- **Signature Detail:** Semantic status dots paired with tabular `IBM Plex Mono` operational IDs (`SN-ACC-1042`, `CS0482910`, `SC-INV-NHS02`).
- **Default Theme:** Dark Mode with full Light Mode toggle (`samsync_theme_v2` in `localStorage`).

---

## Brand Assets
- **Primary Logo:** [`src/components/SamSyncLogo.tsx`](src/components/SamSyncLogo.tsx) (E6 Minimal Signal Governance Frame vector emblem + Two-Tone `SAMSync` lockup) with `tone="chrome"` on corporate purple `.sidebar-brand` / `.auth-card-header` surfaces and `tone="surface"` inside `.drawer-logo` across both Light and Dark themes.
- **Favicon:** [`public/favicon.svg`](public/favicon.svg) (`64×64` corporate purple rounded tile with the Governance Frame emblem).

---

## Color Tokens (`src/styles.css`)

| Token | Light Mode | Dark Mode (Default) | Role |
|---|---|---|---|
| `--sidebar-bg` | `#291347` | `#22103b` | Corporate purple primary sidebar & auth header |
| `--sidebar-surface` | `#3a1d63` | `#341959` | Active navigation row highlight |
| `--topbar-bg` | `#24113d` | `#1b0d30` | Corporate purple topbar surface |
| `--bg` | `#f8f9fb` | `#14151a` | Main workspace canvas |
| `--surface` | `#ffffff` | `#1a1b22` | Cards, KPI tiles, accordion panels |
| `--surface-raised` | `#e9ecf1` | `#22242d` | Raised interactive controls & secondary buttons |
| `--surface-alt` | `#f3f5f8` | `#17181f` | Table headers, card headers, detail fields, inputs |
| `--border` | `rgba(20, 21, 26, 0.08)` | `rgba(237, 238, 242, 0.08)` | Standard 1px hairline dividers |
| `--border-strong` | `rgba(20, 21, 26, 0.16)` | `rgba(237, 238, 242, 0.15)` | Interactive control & active tab borders |
| `--text` | `#14151a` | `#edeef2` | Primary workspace foreground text |
| `--text-secondary` | `#4a4d5c` | `#a5a8b6` | Secondary workspace text |
| `--muted` | `#666a7a` | `#8b8f9f` | Captions, table headers, metadata |
| `--accent` | `#6628d9` | `#7a3ff1` | Softcat corporate purple primary CTAs, topbar rule, chart bars & focus rings |
| `--accent-fg` | `#ffffff` | `#ffffff` | High-contrast text on `--accent` |
| `--accent-hover` | `#561ec0` | `#8c56f5` | Hover state on primary buttons |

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
1. **Prominent Corporate Purple Navigation Frame, Calm Workspace:** Rich Softcat purple defines the topbar + sidebar L-frame and primary actions/charts, while content cards stay calm and readable without background blobs, blur haze, or neon glows. Borrowed from ORBIT (keep these few and subtle): one soft purple glow at the top of `.workspace-canvas`, a `2px` purple top rule on number tiles (`.kpi-card`), hairline-separated list rows (`.triage-item`), and a lit-tip bar (`LitBar`, `.lit-bar`) for a count out of a total.
2. **Consistent Lucide Iconography:** `16px` line icons with `1.5` stroke inheriting text role colors.
3. **Asymmetric Content Grids:** `1.35fr / 1fr` triage grid (`HomePage.tsx`) and `1.5fr / 1fr` priority comparison + queue summary (`BugsFeaturesPage.tsx`).
4. **Responsive Shell:** Sidebar collapses to a `256px` off-canvas drawer with backdrop at `<= 960px`, while verbose topbar utilities fold gracefully so mobile screens (`390px`) keep zero horizontal overflow.
