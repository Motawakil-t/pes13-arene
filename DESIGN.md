# DESIGN.md — PES13 Arena Launcher 2.1 (matchday broadcast)

**Direction:** a TV matchday graphic, not a dashboard. A night stadium scene (striped pitch in perspective, crowd lights, floodlight beams, film grain) sits behind frosted glass. The logo's slanted lettering is echoed by angled plates.

## Decisions
| Area | Decision | Why |
|---|---|---|
| Scene | Pre-rendered JPEG per theme (dark night, light day) plus a pre-blurred copy. | Gives the glass something to frost. One image brush per panel, no live blur: safe on Intel HD / GT 720M. |
| Glass | Frosted panels on every content block (hero, status, steps, hosts, troubleshooting, settings, dialog). 8 px corners, gradient hairline border. | The brief asks for clearly visible liquid glass. Corners are hard, not pill-shaped. |
| PLAY | Angled plate (skewed −12°, text stays upright), top sheen, short gold bar. | The one loud element. Gradient exists only here. |
| Accent colours | Brand blue/cyan, plus floodlight gold for the active tab and the PLAY bar. State colours: mint, gold, coral. | Cyan = info/focus, gold = "you are here", state colours = real state only. |
| Status | Slim vertical bar + a word. Unknown is a hollow bar. | No dots-in-circles; never colour-only. |
| Header | Slanted "PES13 ARENA" wordmark, angled status plate, no floating pills or dock. | Removes the common template look. |
| Motion | 120 ms hover fade, 160 ms page fade, none looping. Off with "Reduce effects". | Old GPU. |
| RTL | Window FlowDirection flips; paths and versions stay LTR. | Real RTL. |

## Where Anti-Slop and UI UX Pro Max disagreed
Anti-Slop caps glass at 1–2 surfaces; the product brief asks for strongly visible glass. Decision follows the brief: glass on all content blocks, kept cheap by using pre-blurred images and no shadows or live effects.
