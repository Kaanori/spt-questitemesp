# Changelog

## 3.0.0 — 2026-12-23

- Ported to **SPT 5.0.0** (EFT 1.3.5.1, BepInEx 6). This version does **not** run on SPT 4.1; the 4.1 releases stay available on GitHub.
- All F12 settings, messages and log lines are now in English. Your values are carried over automatically on the first start.
- SPT 5.0 has internal helper quests without a name. They no longer get a marker (it would only show a bare id).

## 2.2.2 — 2026-11-08

- New setting **"Ausgaenge ohne Entfernungsgrenze"** (exits without distance limit, section "2. Kategorien", on by default): your own extracts are always shown, regardless of "Maximale Entfernung". Before, they were bound to the maximum distance, so with e.g. 50 m they disappeared.
- New setting **"Aufgaben-Gegenstaende ohne Entfernungsgrenze"** (quest items without distance limit, on by default): purple quest items are always shown like quest zones; normal hand-in items (yellow) and keys stay bound to the maximum distance.

## 2.1.0 — 2026-11-03

- First release as a standalone repository (SPT 4.1.6).
