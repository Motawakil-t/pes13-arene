# TEST-REPORT — PES13 Arena Launcher 2.1.0

Date: 2026-12-06. Environment of this report: Linux sandbox, **no Windows, no .NET SDK, no internet**.

## Bottom line
**The project has NOT been compiled and NOT been run.** No EXE exists yet. Everything under "Not done" is untested, not "passed".

## Design note (2.1)
The 2.1 look (angled PLAY plate, glass on all content blocks, striped-pitch scene) was ported to XAML **without ever being rendered in WPF**. Only the two background images were rendered and looked at. Expect small layout and alignment fixes after the first real run (especially glass alignment in RTL and at 125–150% DPI).

## Done (actually executed here)
| Check | Result |
|---|---|
| Static check `tools/check_resources.py`: all 12 XAML files well-formed; every `StaticResource`/`DynamicResource`/`Loc.Get` key used in XAML and code is defined; fa/en have identical 169 keys; Dark/Light define identical brushes; Core has no WPF reference; no `System.Windows.Shapes` + `Path.` clash (CS0104 guard); brace/paren balance in all .cs files | PASS |
| Font: WOFF2 converted to TTF; family `Vazirmatn`, weight 700, fsType 0 (embedding allowed), OFL 1.1; Persian letters (ی), Persian digits and ZWNJ present | PASS |
| Assets generated: multi-size ICO (16–256), optimised logo/emblem, themed scene backgrounds (dark/light) viewed | PASS |
| Contrast ratios computed for both themes (table below) | PASS with one adjustment |

## Not done (needs Windows)
Compile · run the app · Dark/Light visual check · fa/en and RTL/LTR visual check · settings persistence in the real app · game detection on a real PES 2013 install · Patch flow on real files · button behaviour · RAM/CPU on the Dell E5440 · startup time · signing.

## Written but not yet run
`tests/PES13Arena.SelfTest` has 38 checks for the non-UI logic: SHA256 vector, https rules, settings round-trip/corruption/defaults, config sanitising, manifest validation, game validator (valid, small, non-PE, missing), locator, patch-state detection, Hosts parse/present/missing/conflict, zip-slip, zip install + backup + restore, wrong-hash refusal, mid-install rollback, root-file backup, download blocked for http / missing hash / unreachable server (no internet needed), patch service rejections, server probe (local open/closed port), troubleshoot skipped steps, launcher update not-configured, logger user-name removal. Run with `.\build\build.ps1`; the report is saved in `dist\selftest-report.txt`.

## Known risks to verify on the first Windows build
1. Compile errors are possible: the C# was written without a compiler. Send the error text and it will be fixed.
2. Embedded font lookup uses `pack://application:,,,/Assets/Fonts/#Vazirmatn`. If Persian shows in a fallback font, this is the first place to look.
3. `FrostPanel` aligns its blurred crop to the background through screen coordinates; check it under both RTL and LTR and at 125%/150% DPI.
4. Registry value names for the retail install (`HKLM\SOFTWARE\KONAMI\Pro Evolution Soccer 2013`, `installdir`) are from memory and unverified; folder scanning and manual selection are the fallbacks.
5. Retail vs Digital cannot be detected reliably, so the launcher asks.
6. Patch 1.04 source URL, SHA256, size, exe hashes, and all ThirteenServer data (website, status, Hosts lines) are **not in the project**, because no verified values were provided. They go in `arena.config.json`. Until then the Patch button stays disabled with the reason shown.
7. Targets .NET Framework 4.8 (built into Windows 10 1903+ and 11). Older Windows 10 builds need 4.8 installed.

## Contrast (computed, WCAG 2.x)
| Theme | Pair | Ratio | WCAG |
|---|---|---|---|
| Dark | Main text `#F5F9FF` on `#07152B` | 17.27:1 | AAA |
| Dark | Secondary text `#AFC3DD` on `#07152B` | 10.14:1 | AAA |
| Dark | Secondary on raised `#AFC3DD` on `#0C2650` | 8.29:1 | AAA |
| Dark | Accent/link text `#51D8FF` on `#07152B` | 10.96:1 | AAA |
| Dark | OK state `#3DDC97` on `#07152B` | 10.32:1 | AAA |
| Dark | Warn state `#FFC857` on `#07152B` | 11.86:1 | AAA |
| Dark | Bad state `#FF7B7B` on `#07152B` | 7.27:1 | AAA |
| Dark | White on Primary `#FFFFFF` on `#1264E5` | 5.28:1 | AA |
| Dark | White on Electric (PLAY, 26px) `#FFFFFF` on `#278BFF` | 3.37:1 | AA (large text) |
| Light | Main text `#13243B` on `#F3F7FC` | 14.53:1 | AAA |
| Light | Secondary text `#64758B` on `#F3F7FC` | 4.38:1 | below 4.5 (see note) |
| Light | Secondary on white `#64758B` on `#FFFFFF` | 4.71:1 | AA |
| Light | Accent/link text `#1264E5` on `#F3F7FC` | 4.90:1 | AA |
| Light | OK state `#0B7A55` on `#F3F7FC` | 4.97:1 | AA |
| Light | Warn state `#8A5A00` on `#F3F7FC` | 5.51:1 | AA |
| Light | Bad state `#C62828` on `#F3F7FC` | 5.23:1 | AA |
| Light | White on Primary `#FFFFFF` on `#1264E5` | 5.28:1 | AA |
Notes: light secondary text was darkened from the brief's `#64758B` (4.38:1) to `#5B6D84` to pass 4.5:1 on all light surfaces. White on `#278BFF` is used only for the 26 px PLAY label (large text, 3:1 needed).

## Anti-Slop Delivery Gate (self-assessment, not an automated run)
Glass ≤ 2 surfaces: **no, deliberately exceeded per the product brief** · gradient only on PLAY: yes · no decorative glow/orbs/loops: yes · status dots only for real states: yes · no invented metrics or server data: yes (empty config, "not set" shown) · every button has a real action or a stated disabled reason: yes · measured performance claims: **none made, none measured**.
