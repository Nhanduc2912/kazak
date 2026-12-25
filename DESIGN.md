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

### Desktop App (`desktop-app/Kazak.Desktop/App.axaml`)
- **Dark**: Window `#0C0D11`, Card `#14161D`, Subtle `#1B1E27`, Border `#262B38`, Primary `#F4F5F7`, Muted `#98A0B2`.
- **Light**: Window `#F5F4F0`, Card `#FFFFFF`, Subtle `#F0EEE8`, Border `#DDD9CE`, Primary `#14161C`, Muted `#596070`.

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
