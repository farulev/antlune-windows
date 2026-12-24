# Antlune for Windows — лаборатория искусственной жизни

Native C#/.NET Framework WPF application (no Electron). Built with `build.ps1` using the .NET Framework 4.x C# compiler.

## New in this version: «Лаборатория» tab

A laboratory for artificial-life experiments built on the unified Antlune world (Flow-Lenia/Lenia, ALIEN particle life, Neural CA, Avida, Aevol, DISHTINY, AI village, nutrient/pheromone field).

- Guided start with 5 steps and ready scenarios: Lenia vs Flow-Lenia, seed sensitivity, toxin stress, initial conditions, nutrient richness.
- Experiment setup: name, seed, world size, alpha (Lenia..Flow-Lenia), growth centre mu, growth width sigma, initial mass layout, nutrient level, initial toxin spots, duration, scheduled interventions (feed, toxin, mutation, shock at a given step).
- Time controls: run/pause, step, +50 steps, run to end, reset, speed.
- Multiple runs with colours, "compare" checkboxes, copy and delete.
- Three charts of metrics over time (mass, entropy, free energy and 15 more), with markers for interventions.
- Live metrics of the active run.
- Save/load experiments (`.alab`), export CSV, JSON and PNG to `%LOCALAPPDATA%\Antlune\Lab\exports`.
- Optional 3D terrain view (native WPF Viewport3D): height = Flow-Lenia mass, drag to orbit, wheel to zoom.
- The existing «Организм» tab (world observation) is unchanged.

The lab runs its own engine `AntluneLab.py` on 127.0.0.1:18479 with separate state in `%LOCALAPPDATA%\Antlune\Lab`, so experiments do not disturb the live organism of the agents (127.0.0.1:18478).

Requirements: Windows 10/11 x64, .NET Framework 4.x, Python 3.11 with numpy and Pillow (the same environment the app already uses).

Run: `Terhon.Native.exe` and open the «Лаборатория» tab, or start directly with `Terhon.Native.exe --lab`.
