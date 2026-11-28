# HangarSort v1.5 — Flightsim.to Publishing Kit

Ready-to-upload banners, live UI screenshots, and copy-paste listing text for **Flightsim.to**.

---

## Hero Banners

### Variant 1 — Clean Avionics World Map
![Hero Banner — Variant 1 (Clean Avionics World Map)](banner_avionics_hero.jpg)

### Variant 2 — Atmospheric Hangar Silhouette
![Hero Banner — Variant 2 (Atmospheric Hangar Silhouette)](banner_hangar_silhouette.jpg)

---

## Live Application Screenshots

| View | Preview |
| :--- | :--- |
| **1. Install & Sort Downloads** | ![Install & Sort Downloads](screenshot_01_install_sort.png) |
| **2. My Library (Grouped by Type + Presets)** | ![My Library Grouped by Type](screenshot_02_my_library.png) |
| **3. Scenery World Explorer Map** | ![Scenery World Explorer](screenshot_03_world_explorer.png) |
| **4. Storage Breakdown** | ![Storage Breakdown](screenshot_04_storage.png) |
| **5. Settings — Scenery Country / State Folders** | ![Settings — Scenery Folders](screenshot_05_settings.png) |

---

## Flightsim.to Listing Metadata

- **Title:** `HangarSort — MSFS 2020 & 2024 Addon Organizer, World Explorer & Community Linker`
- **Category:** `Utilities` / `Addon Managers`
- **Simulator Compatibility:** `Microsoft Flight Simulator 2020` & `Microsoft Flight Simulator 2024`
- **Version:** `1.5.0`
- **Tags:** `addon manager`, `mod organizer`, `community linker`, `msfs 2024`, `msfs 2020`, `scenery map`, `icao conflict`, `presets`, `utility`, `scenery cache`

### Short Summary / Tagline *(for the Flightsim.to summary field)*
> Automatically clean up and organize messy MSFS 2020 & 2024 addon folders into a neat Scenery / Aircraft / Liveries / Libraries / Utilities directory tree — with archive extraction, ICAO conflict detection, an interactive airport map, and built-in Community linking.

---

## Full Description *(Copy & Paste into Flightsim.to)*

````markdown
> **Note from the creator:** This started as a **personal vibe-coded project** I built to solve my own messy MSFS addon folder problem. It ended up working well enough that I thought other simmers might find it useful too! Because it's a personal project shared as-is, please use the built-in **Dry-Run Preview**, **Undo**, and **Recycle Bin** options when trying it on a large collection for the first time.

---

### 🎯 Main Purpose: Clean Up & Auto-Sort Your Messy Addon Folder

If your MSFS downloads or addon storage folder has turned into hundreds of unsorted folders and `.zip`/`.rar`/`.7z` files, **HangarSort** automatically inspects every package and sorts it into a clean, consistent folder hierarchy for you:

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

- **Automatic Detection:** Inspects `manifest.json`, `ContentHistory.json`, airport ICAO codes (via the OurAirports database), and both MSFS 2020 and MSFS 2024 modular `SimObjects` structures to place every addon in the right folder—including catching liveries mislabeled as aircraft.
- **Customizable Scenery Folders:** Choose whether sceneries use **Country / State** subfolders for **All Countries**, **Only Selected Countries** (e.g., US, CA, AU, DE, GB, FR via a searchable flag-icon picker with live preview), or **Off (Country Only)**. Changing the setting even offers to reorganize your existing sceneries in place automatically.
- **Drag-and-Drop Archive Extraction:** Drop `.zip`, `.rar`, `.7z` (including split `.part1.rar` / `.7z.001`) files or unpacked folders directly onto the window. Companion PDFs and READMEs inside wrapper folders are preserved alongside the mod without touching `layout.json`.
- **Safe by Design:** Review exact destination paths with **Dry-Run Preview**, restore a batch with **Undo Last Move**, and keep Windows **Recycle Bin** protection enabled.

---

### ✨ Additional Features Built Around Your Organized Library

#### 🛡️ 1. Update & Conflict Detection
- Automatically detects newer versions of already-installed mods, duplicate packages, downgrades, and airport ICAO collisions.
- Resolve conflicts side-by-side (*Skip*, *Replace Target*, *Keep This & Skip Others*, *Install Anyway*, or *Delete from Source*).
- Mark GSX profiles, taxiway patches, and lighting enhancements as **Addon / Fix (Ignore ICAO)** so they coexist cleanly with your main airport scenery while still tracking updates.

#### 🔗 2. Built-In Zero-Admin Community Linker & Presets
- Once your addons are neatly organized in your Target folder, activate or deactivate them in your MSFS `Community` folder using Windows **NTFS Directory Junctions** — **no admin rights required** and **zero extra disk space**.
- Auto-detects MSFS 2024 and MSFS 2020 `Community` folders from `UserCfg.opt`, recognizes existing MSFS Addons Linker links, and never touches real folders in `Community`.
- Save **Named Presets** (*Europe IFR*, *US VFR*, *Airliners*) or toggle entire Continents, Countries, and States at once. Active links stay automatically synced whenever mods are updated, reorganized, undone, or uninstalled.

#### 🗺️ 3. Interactive Scenery World Explorer
- Browse all your sorted airports on a free, API-key-free interactive map (**Dark Aviation**, **OpenStreetMap Light**, and **Topographic** layers with runway-level zoom up to z16).
- **Color-Coded Pins:** 🟢 Linked in Community · ⚫ Unlinked · 🔵 Multi-addon airport · 🔴 ICAO conflict.
- Hover pins for airport screenshots and installed packages; click any pin to locate it in the geographic tree.

#### 🗂️ 4. Fast Library View, Storage & Sim Utilities
- Instant disk-cached library view for 1,000+ mods with **Group by Type / Conflicts**, colored category pills, country flags, compact multi-ICAO tags (`EHAM +14`), and aircraft model badges.
- **Storage Breakdown** (disk usage by category, Top 30 largest addons, `USED BY` declared dependencies), **Install History**, and **CSV / Markdown** export.
- One-click **`layout.json` Rebuild**, **Launch MSFS** (MS Store & Steam 2020/2024 + optional companion tool), and **Clear MSFS SceneryIndexes Cache**.

---

### 📦 Installation & Which ZIP to Download

No installer required — HangarSort is 100% portable:

1. Download **one** of the two release archives:
   - **`HangarSort-v1.5.0-win-x64.zip`** *(~6 MB)* — Lightweight download if you already have the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) installed.
   - **`HangarSort-v1.5.0-win-x64-standalone.zip`** *(~70 MB)* — Self-contained; includes .NET 8 and runs on any Windows 10/11 64-bit PC out of the box.
2. Extract the ZIP to a folder of your choice (e.g. `C:\Tools\HangarSort\`).
3. Run **`HangarSort.exe`**.
4. Open **Settings** to set your **Source (Downloads)** folder, **Target Storage Library** folder, and click **Auto-Detect** for your **MSFS Community** folder.

> **Upgrading:** Settings, presets, overrides, and caches are stored safely in `%USERPROFILE%\.msfs_mod_organizer\`, so extracting a new version preserves your entire configuration automatically.

---

### ❓ Quick FAQ

- **Does HangarSort require Administrator rights?**
  No. NTFS directory junctions work under a standard Windows user account.
- **Can I use HangarSort if I already use MSFS Addons Linker?**
  Yes! You can use HangarSort purely to clean up and organize your addon storage folder while continuing to use Addons Linker, or use HangarSort's built-in Community Linker—it recognizes existing junctions and never deletes real folders.
- **Does it work with both MSFS 2020 and MSFS 2024 (MS Store & Steam)?**
  Yes — it auto-detects both simulators for Community linking, SceneryIndexes cache clearing, and launching.
- **Why does Windows SmartScreen show a warning?**
  HangarSort is an unsigned open-source freeware tool (code-signing certificates require paid/enterprise verification). You can inspect the full source code and automated GitHub Actions builds at https://github.com/falcon939/HangarSort, verify the download against `SHA256SUMS.txt`, and click **More info → Run anyway** (or build directly from source).
- **Where are the open-source licenses?**
  Click the **`(i)` About & Licenses** icon in the bottom-left sidebar or open `THIRD-PARTY-NOTICES.txt` in the app folder.
````

---

## Changelog — v1.5.0 *(for the Flightsim.to Changelog field)*

```markdown
### v1.5.0 — Initial Public Release
- Unified single-window avionics UI with 5 views: Install & Sort, My Library, World Explorer, Storage, and History.
- Automatic MSFS addon folder cleanup & sorting into Scenery (Continent / Country / optional State), Aircraft, Liveries, Libraries, and Utilities.
- Built-in zero-admin MSFS Community Linker (NTFS junctions) with UserCfg.opt auto-detection, region tree toggles, and named Flying Presets.
- Interactive Scenery World Explorer map (Dark Aviation, OSM Light, Topographic) with link-status colored airport pins and z16 runway zoom.
- Colored Category Type pills, Aircraft model tags, Country Flag icons, compact multi-ICAO badges, and collapsible Type / Conflict grouping.
- Customizable Country / State scenery folder settings with searchable flag-icon Country Picker, live path preview, and automatic in-place reorganization + Community relinking.
- One-click MSFS 2020/2024 Launcher (MS Store & Steam), Clear MSFS SceneryIndexes Cache, companion manual preservation, layout.json rebuild, Undo Last Move, and searchable built-in User Guide + About & Licenses.
```
