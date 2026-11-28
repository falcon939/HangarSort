<p align="center">
  <img src="docs/publish/banner_hangar_silhouette.jpg" alt="HangarSort — MSFS 2020 & 2024 Addon Organizer" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/falcon939/HangarSort/actions/workflows/ci.yml"><img src="https://github.com/falcon939/HangarSort/actions/workflows/ci.yml/badge.svg" alt="CI Build & Test" /></a>
  <a href="https://github.com/falcon939/HangarSort/releases"><img src="https://img.shields.io/github/v/release/falcon939/HangarSort?label=Release&color=3b82f6" alt="Latest Release" /></a>
  <img src="https://img.shields.io/badge/.NET-8.0%20WPF-512bd4" alt=".NET 8.0 WPF" />
  <img src="https://img.shields.io/badge/Sim-MSFS%202020%20%26%202024-22c55e" alt="MSFS 2020 & 2024" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue" alt="MIT License" /></a>
</p>

# HangarSort

**HangarSort** is a Windows desktop utility for **Microsoft Flight Simulator 2020 & 2024** designed primarily to **clean up and automatically organize messy addon folders** into a structured directory tree — plus a built-in zero-admin Community Linker, interactive World Explorer map, conflict resolver, and simulator utilities in one unified window.

> **About this project:** HangarSort started as a **personal vibe-coded project** built to clean up and organize my own sprawling MSFS addon folder. It grew into something genuinely useful, so I'm sharing it publicly in case other simmers can benefit from it too. As with any community tool, please use the built-in **Dry-Run Preview**, **Undo Last Move**, and **Recycle Bin** options when running it on a large collection for the first time.

---

## Core Purpose: Clean Up & Auto-Sort Your Addon Folder

Drop unsorted `.zip`, `.rar`, `.7z` archives or extracted mod folders into your Source folder and let HangarSort automatically sort them into a clean, consistent library:

```text
AddonLibrary\
├── Scenery\
│   ├── Europe\
│   │   ├── Netherlands\
│   │   │   └── flytampa-amsterdam\
│   │   └── Germany\
│   │       └── Hesse\
│   │           └── aerosoft-eddf\
│   └── North America\
│       └── United States\
│           └── New York\
│               └── inibuilds-kjfk\
├── Aircraft\
│   └── fenix-a320\
├── Liveries\
│   └── fenix-a320-klm\
├── Libraries\
│   └── dave-3d-people-lib\
└── Utilities\
    └── fsltl-traffic-base\
```

---

## Key Features

### Automatic Folder Cleanup & Smart Sorting
- **Deep Package Inspection:** Reads `manifest.json`, `ContentHistory.json`, airport ICAO codes (via OurAirports), and both MSFS 2020 (`model`/`panel`/`sound`) and MSFS 2024 modular (`common`/`presets`/`attachments`) `SimObjects` layouts—automatically catching liveries mislabeled as aircraft.
- **Customizable Country / State Scenery Subfolders:** Choose **All Countries (Country / State)**, **Only Selected Countries** (using a searchable flag-icon Country Picker with live verification and path preview), or **Off (Country Only)**. Saving a change automatically offers to reorganize existing installed sceneries in place and re-link active Community junctions.
- **Multi-Threaded Archive Extraction:** Drag-and-drop `.zip`, `.rar`, `.7z` (including split `.part1.rar` / `.7z.001`) archives with Zip-Slip protection, automatic companion manual bundling (`manual.pdf`, `README.txt`), and optional DPAPI-encrypted saved passwords.
- **Safety Nets:** Scrollable **Dry-Run Preview**, one-click **Undo Last Move**, and optional Windows **Recycle Bin** protection.

### Unified 5-View Workspace
- **Install & Sort:** Stage downloads, inspect status badges (`Ready`, `Update`, `Warning`, `Conflict`, `Skipped`), resolve collisions, and organize into your Target Library.
- **My Library:** Instant disk-cached browser for 1,000+ addons with **Group by Type / Conflicts**, colored category pills, violet aircraft model tags, country flags, compact multi-ICAO pills (`EHAM +14`), and quick metadata editing.
- **World Explorer:** Free, API-key-free interactive airport map (**Dark Aviation**, **OpenStreetMap Light**, **Topographic** up to z16 runway detail) with link-colored airport pins (🟢 Linked · ⚫ Unlinked · 🔵 Multi-addon · 🔴 Conflict) and geographic checkbox tree.
- **Storage:** Disk usage breakdown by category, Top 30 largest packages, and declared `manifest.json` reverse dependencies (`USED BY`).
- **History:** Persistent audit log of installs, updates, replacements, undos, and uninstalls, plus **CSV / Markdown** library export.

### Built-In Community Linker & Simulator Utilities
- **Zero-Admin NTFS Junctions:** Keep addons organized on any drive and link/unlink them into your MSFS `Community` folder with zero extra disk space and no admin rights required.
- **Safe & Compatible:** Auto-detects `UserCfg.opt` for MSFS 2024 & 2020, recognizes existing MSFS Addons Linker junctions, protects real Community folders, supports **Named Flying Presets**, and keeps links synced automatically on updates/reorganizations.
- **Conflict Resolution & Package Health:** Side-by-side resolution (*Skip*, *Replace Target*, *Keep This & Skip Others*, *Install Anyway*, *Delete from Source*), **Addon / Fix (Ignore ICAO)** tagging for GSX profiles & patches, and one-click `layout.json` rebuild.
- **Simulator Tools:** Auto-detected **Launch MSFS** (MS Store & Steam 2020/2024 + optional companion tool combo launch) and **Clear MSFS SceneryIndexes Cache**.

---

## Screenshots

| Install & Sort | My Library (Grouped by Type) |
| :---: | :---: |
| ![Install & Sort](docs/publish/screenshot_01_install_sort.png) | ![My Library](docs/publish/screenshot_02_my_library.png) |

| Scenery World Explorer | Settings — Country / State Folders |
| :---: | :---: |
| ![World Explorer](docs/publish/screenshot_03_world_explorer.png) | ![Settings](docs/publish/screenshot_05_settings.png) |

---

## Download & Installation

HangarSort is **100% portable** — no installer required:

1. Download the latest release from [GitHub Releases](https://github.com/falcon939/HangarSort/releases):
   - **`HangarSort-vX.Y.Z-win-x64.zip`** *(~6 MB)* — Requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
   - **`HangarSort-vX.Y.Z-win-x64-standalone.zip`** *(~70 MB)* — Self-contained; runs on any 64-bit Windows 10/11 PC with no prerequisites.
2. Extract to a folder of your choice (e.g. `C:\Tools\HangarSort\`).
3. Run **`HangarSort.exe`**.

> User settings, presets, overrides, and caches are stored in `%USERPROFILE%\.msfs_mod_organizer\`, so upgrading to a newer ZIP preserves all your settings automatically.

---

## Documentation & Wiki

Full step-by-step documentation is organized in [`docs/wiki/`](docs/wiki/Home.md):

- [Home & Overview](docs/wiki/Home.md)
- [Getting Started & 3-Folder Setup](docs/wiki/Getting-Started.md)
- [Folder Structure & Smart Sorting](docs/wiki/Folder-Structure-and-Sorting.md)
- [Built-In Community Linker & Presets](docs/wiki/Community-Linker-and-Presets.md)
- [Scenery World Explorer Map](docs/wiki/World-Explorer-Map.md)
- [Conflicts, Addons/Fixes & Package Health](docs/wiki/Conflicts-and-Package-Health.md)
- [Settings, Cache Cleaner & Shortcuts](docs/wiki/Settings-and-Tools.md)
- [FAQ & Troubleshooting](docs/wiki/FAQ-and-Troubleshooting.md)

---

## Building from Source

### Prerequisites
- [.NET 8.0 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) on Windows

### CLI Commands
```powershell
# Run all 154 unit & WPF UI smoke tests
dotnet test MsfsModOrganizer.sln --nologo

# Build Release binary (outputs HangarSort.exe)
dotnet build MsfsModOrganizer/MsfsModOrganizer.csproj -c Release --nologo
```

You can also double-click [launch.bat](launch.bat) to build (if needed) and launch the Release binary directly.

---

## License, Code Signing & Third-Party Notices

- HangarSort is licensed under the [MIT License](LICENSE).
- Release signing and privacy details are documented in [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).
- Third-party open-source libraries (including dynamically linked **7-Zip `7z.dll`** under GNU LGPL-2.1 + unRAR, **MaterialDesignThemes**, **CommunityToolkit.Mvvm**, **CsvHelper**, and **OpenStreetMap / Esri / OurAirports** data attributions) are documented in [THIRD-PARTY-NOTICES.txt](MsfsModOrganizer/THIRD-PARTY-NOTICES.txt) and accessible in-app via the **`(i)` About & Licenses** button.
