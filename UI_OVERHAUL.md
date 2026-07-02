# UI Overhaul: Cockpit/HUD-Inspired Design

## Subject & Audience
- **Subject**: SITREP — TTS companion app bridging Nuclear Option in-game chat to speech
- **Audience**: Gamers, flight sim enthusiasts, military instrumentation aesthetics
- **Single job**: Monitor game chat and control TTS output — glanceable status, quick adjustments

## Design Token System

### Color Palette
```
--bg-cockpit: #08080f         Deep cockpit black — unlit instrument panel
--bg-panel: #0e0e1a           Panel surface — slightly raised from void
--bg-panel-raised: #161626    Hover/active panel states
--border-subtle: #1e1e3a      Hairline rules, separators
--border-panel: #2a2a5a       Panel frame borders
--hud-green: #33ff99          Primary phosphor green — connected, active, success
--hud-green-dim: #1a8a55      Dimmed phosphor — idle states
--hud-amber: #ffb347          Amber — attention, warnings, queue count
--hud-red: #ff3355            Red — disconnected, errors, danger
--text-primary: #ccffdd       HUD text — slightly green-tinted white
--text-secondary: #77aa88     Subdued data readouts
--text-muted: #3a6644         Very muted — placeholders, empty states
--glow-green: rgba(51,255,153,0.12)
--glow-amber: rgba(255,179,71,0.12)
```

### Typography
| Role | Font | Weight | Size |
|------|------|--------|------|
| Display / Title | Orbitron (sans-serif) | 600–900 | 11–22px |
| Body / Labels | Space Grotesk (sans-serif) | 400–600 | 11–14px |
| Data / Mono | JetBrains Mono (monospace) | 400–600 | 11–13px |

### Layout Concept
```
┌─────────────────────────────────────────────┐
│  ╔══ STATUS BAR ═════════════════════════╗  │
│  ║ [●] DISCONNECTED   SITREP       Q:0  ║  │
│  ╚════════════════════════════════════════╝  │
│                                             │
│  ┌─── COMMS CONFIG ───────────────────────┐ │
│  │ VOICE  [____________] ★                │ │
│  │ SPD ────●────  VOL ────●─────          │ │
│  │ TEST ── [________________] [►]          │ │
│  └──────────────────────────────────────────┘ │
│                                               │
│  ┌─── MISSION LOG ──────────────────────────┐ │
│  │ 12:34 Player1 ▸ hello world              │ │
│  │ 12:35 Player2 ▸ nice shot                │ │
│  │ 12:36 Player1 ▸ ty                       │ │
│  │                                          │ │
│  └──────────────────────────────────────────┘ │
└─────────────────────────────────────────────┘
```

### Signature Elements
1. **Radar-pulse status dot** — pulsing ring animation on connection indicator
2. **Scanline panel headers** — animated scanline underline
3. **HUD glow interactions** — phosphor green glow on hover/focus
4. **Angular panel frames** — beveled HUD frame effect via border + box-shadow
