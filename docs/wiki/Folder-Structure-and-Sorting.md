# Folder Structure & Smart Sorting

Cleaning up and structuring your MSFS addon folder is HangarSort's primary job.

## Output Directory Tree

Every recognized package is sorted into its proper category folder inside your **Target Storage Library**:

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

## How Categorization Works

- **Manifest & Content Inspection:** Reads `manifest.json` and `ContentHistory.json` for title, creator, version, content type, and dependencies.
- **MSFS 2020 & 2024 Structural Detection:** Checks both classic MSFS 2020 `SimObjects` folders (`model`, `panel`, `sound`, `aircraft.cfg`) and MSFS 2024 modular aircraft layouts (`common`, `presets`, `attachments`), tagging every package with an **FS 2020** or **FS 2024** badge.
- **Livery Reclassification:** Liveries that authors accidentally tagged as `AIRCRAFT` in `manifest.json` are automatically detected and placed in `Liveries\`.
- **Airport ICAO & Geography Lookup:** Matches airport ICAO codes against the built-in **OurAirports** database to resolve Continent, Country, State/Region, flag icon, and map coordinates.

---

## Customizable Country / State Scenery Folders

Open **Settings → Scenery Folders** to choose how deep your scenery folders nest:

| Mode | Behavior |
| :--- | :--- |
| **All Countries (Country / State)** | Every country nests sceneries under `Continent\Country\State\ModFolder`. |
| **Only Selected Countries** | Pick specific large countries (e.g. `US, CA, AU, BR, DE, GB, FR` via **Common Large** or the searchable flag-icon Country Picker with live verification) to keep State folders while smaller countries stay flat under `Continent\Country\ModFolder`. |
| **Off (Country Only)** | All countries stay flat under `Continent\Country\ModFolder`. |

### Live Preview & Automatic Reorganization
- The **Live Folder Path Preview** card updates immediately as you pick a mode or check/uncheck countries.
- When you change this setting and click **Save Settings**, HangarSort checks how many installed sceneries would move, asks to **reorganize them in place**, removes empty legacy state folders, and automatically re-points any active MSFS Community junctions.

---

## Grouping & Visual Tags in the Mod List

- **Group By Dropdown:** Switch between **No Grouping**, **Group: Type** (color-coded collapsible headers for *Aircraft*, *Library*, *Livery*, *Other*, *Scenery*, *Utility*), and **Group: Conflicts**.
- **Country Flags & Compact Multi-ICAO:** Sceneries show a flag icon + ICAO pill. Packs covering many airports collapse into a compact pill (e.g. `EHAM +14`) so the addon name stays readable—hover the pill to see the full ICAO list.
- **Aircraft Badges:** Aircraft rows display a violet model badge (e.g. `Airbus A320-200`, `PA-24 Comanche 250`) beside the folder name.

---

Next: [Built-In Community Linker & Presets →](Community-Linker-and-Presets.md)
