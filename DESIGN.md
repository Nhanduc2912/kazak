# KAZAK — Design System

## Visual Direction
**Precision Chess Instrument** — inspired by tournament chess clocks, grandmaster score sheets, and KAZAK's faceted crimson reticle emblem (`assets/logo/kazak-logo.svg` / `site/logo.svg`). Restrained, architectural, high-contrast, with zero decorative bloat.

## Brand Identity
- **Mark**: Faceted red geometric reticle (`site/logo.svg`, `kazak-logo-128.png`) — zero chess pieces, zero letters.
- **Brand Crimson**:
  - Primary CTA / Fill (WCAG AA ≥ 5.9:1 with `#FFFFFF`): `#C8133B` (hover `#A80F31`)
  - Interactive Accent (Desktop Dark): `#E11D48` / `#F43F5E`
  - Interactive Accent (Desktop Light): `#BE123C` / `#9F1239`
  - Accent Text on Dark Ground: `#FB7185` (7.0:1 on `#0B0C0F`)
- **Signature Brilliant Move**: `#A855F7` (Dark) / `#7E22CE` (Light), badge fill `#6B21A8` (web) / `#7E22CE` (desktop) with `#FFFFFF` text. Reserved strictly for Brilliant (`!!`) tactical sacrifice highlights.

## Surfaces & Neutrals
### Website (`site/index.html` — Dark Obsidian Carbon)
- Ground: `#0B0C0F`
- Elevated surface: `#12141A`
- Recessed surface: `#181B22`
- Architectural rules / hairlines: `#242833` (strong `#363C4D`)
- Primary ink: `#F5F4F0`
- Secondary ink: `#B4B9C6` (≥ 8.2:1)
- Tertiary ink: `#9299A8` (≥ 5.5:1)

### Desktop App (`desktop-app/Kazak.Desktop/App.axaml` — v1.5.0 Precision Chess Instrument App Shell)
- **3-Zone App Shell**: Pinned command header (brand mark, `"● Sẵn sàng"` readiness chip, language/theme pills, Mini Hint & Review toolbar), scrollable primary workspace (hero eval gauge with 50% equilibrium tick, top-3 candidate lines, display controls, collapsible `"Nâng cao"` drawer), and pinned bottom footer bar with version stamp, live update status, and corner **"Reset to update"** button.
- **Iconography & Interaction**: Consistent `StreamGeometry` vector `PathIcon` glyphs (zero emojis), `:focus-visible` keyboard focus rings, `Cursor="Hand"`, and subtle 150–220ms `BrushTransition` / `DoubleTransition` states.
- **Dark**: Window `#0B0C10`, Header/Footer `#101218`, Card `#14161E`, Hero `#161923`, Subtle `#1C202B`, Border `#262B38`, Primary `#F5F6F8`, Muted `#939BB0`.
- **Light**: Window `#F4F2EC`, Header `#FFFFFF`, Footer `#FAF9F5`, Card `#FFFFFF`, Subtle `#F2EFE8`, Border `#DFDBD0`, Primary `#14161D`, Muted `#596070`.

## Semantic Status
- Ready / Online: `#22C55E` (Dark) / `#15803D` (Light)
- Warning / Waiting: `#F59E0B` (Dark) / `#92400E` (Light)
- Error / Offline: `#EF4444` (Dark) / `#B91C1C` (Light)
- Move Classification Tiers:
  - Dark: Brilliant `#A855F7`, Best `#22C55E`, Good `#84CC16`, Inaccuracy `#EAB308`, Mistake `#F97316`, Blunder `#EF4444`.
  - Light (WCAG AA on `#F0EEE8`): Brilliant `#7E22CE`, Best `#15803D`, Good `#4D7C0F`, Inaccuracy `#A16207`, Mistake `#C2410C`, Blunder `#B91C1C`.

## Typography
- **Website (Full Vietnamese + Latin support)**:
  - Display: `Bricolage Grotesque` (700–800)
  - Body / UI: `Be Vietnam Pro` (400–700)
  - Moves / Eval / ECO / Filenames: `JetBrains Mono` with `font-variant-numeric: tabular-nums`
- **Desktop App**:
  - UI Sans: `Segoe UI Variable, Inter, Segoe UI, SF Pro Text, Ubuntu, sans-serif`
  - Chess Notation / Numeric Data: `Cascadia Mono, Consolas, SF Mono, Menlo, monospace`

## Rules
- Never use gradient text, colored dark-glow halos, nested cards, or uniform decorative card grids.
- Keep technical telemetry (`localhost:5000`, `Backend`, `MultiPV`, `d16`) inside the Desktop App's collapsible `"Nâng cao"` / `"Advanced"` drawer.
- Collapse Connection Status to a single-line `"● Sẵn sàng"` / `"● Ready"` chip in the Desktop App header whenever all systems are healthy; auto-expand only on issue.
