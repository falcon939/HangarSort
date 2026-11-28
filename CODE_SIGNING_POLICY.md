# Code Signing Policy

This policy describes how official releases of **HangarSort** are built and digitally signed.

## SignPath Foundation Attribution

Free code signing is provided by [SignPath.io](https://about.signpath.io/), using a certificate by the [SignPath Foundation](https://signpath.org/).

## Team Roles

- **Committers / Authors:** `falcon939`
- **Reviewers & Approvers:** `falcon939`

All code changes are committed to the public GitHub repository (`falcon939/HangarSort`) and verified by the automated GitHub Actions CI workflow (`.github/workflows/ci.yml`) before any release is built.

## Build & Signing Process

1. Official release packages are built exclusively from tagged commits (`v*.*.*`) or manually dispatched workflows on `main` via GitHub Actions (`.github/workflows/release.yml`) running on clean GitHub-hosted `windows-latest` runners.
2. The full automated test suite (`dotnet test`) must pass before packaging.
3. Published `win-x64` packages containing `HangarSort.exe` and `HangarSort.dll` are submitted directly from the GitHub Actions workflow to SignPath for signing and then published to GitHub Releases alongside `SHA256SUMS.txt`.

## Privacy Policy

HangarSort does **not** collect telemetry, analytics, crash reports, or personal data. All application settings, caches, and presets remain strictly local on the user's machine (`%USERPROFILE%\.msfs_mod_organizer\`). Network requests are made solely to fetch public aviation/map data (OurAirports CSVs, OpenStreetMap / Esri map tiles, and country flag icons).
