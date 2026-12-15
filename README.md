# NILCE Professional

**Renew. Protect. Perform.**

Original Windows 10/11 diagnostics, maintenance and performance software (C# / .NET 8 / WPF).
Deliverable: a graphical installer, `NILCE_Professional_Setup.exe`, built and tested by GitHub Actions on Windows.

| Folder | Purpose |
|---|---|
| `src/Nilce.Core` | Scan engine, scoring, reporting (platform independent, unit tested) |
| `src/Nilce.Windows` | Real Windows readings: performance counters, WMI/CIM, Defender, firewall, event logs |
| `src/Nilce.App` | WPF application |
| `installer/` | Inno Setup script for the graphical installer |
| `scripts/ci/` | Install / verify / uninstall test run on the CI Windows machine |
| `docs/` | Score method, code signing, known limitations |

Get the installer: GitHub Actions > latest successful run > artifact **NILCE_Professional_Setup**.
Principles: no simulated readings (unavailable data is shown as Unavailable), no fake repairs, Windows security is never disabled.
