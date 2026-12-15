# Known limitations (phase 1)

- Only Overview and Smart Scan (Quick) exist so far. The other modules in the specification are not built yet.
- CPU temperature uses ACPI thermal zones; many PCs do not expose them, in which case NILCE shows "Unavailable".
- GPU usage uses Windows performance counters; unavailable on some drivers or older Windows builds.
- Installer is unsigned (see CODE_SIGNING.md).
- Installer tests run on a GitHub-hosted Windows runner (a clean, disposable VM), not yet on Windows 10 vs 11 matrices, high-DPI or multi-monitor setups.
- No automated UI interaction tests yet; the CI verifies that the window opens and stays running.
