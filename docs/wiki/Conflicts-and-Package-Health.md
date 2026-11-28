# Conflicts, Addons/Fixes & Package Health

## Conflict Resolution

HangarSort flags **airport ICAO collisions**, **duplicate package names**, and **version downgrades** before moving files.

Click **RESOLVE...** on any conflicted row (or select multiple rows and right-click) to choose:
- **Skip** — Leave the incoming package untouched in Source.
- **Replace Target** — Remove the conflicting target installation (to Recycle Bin if enabled) and install the incoming package.
- **Keep This & Skip Others** — Keep the chosen download and skip other conflicting downloads in Source.
- **Install Anyway (Keep Both)** — Ignore the ICAO overlap and install alongside existing scenery (available when folder paths don't collide).
- **Mark as Permanent Addon / Fix** — Saves an `ignore_icao_conflict` override so the package never raises false ICAO warnings again.
- **Delete from Source** — Remove an unwanted duplicate directly from your Source folder.

Tip: Switch **Group By → Group: Conflicts** to cluster overlapping multi-airport packages together under collapsible headers.

---

## Scenery Addons & Fixes (Ignore ICAO Conflict)

GSX profiles, taxiway patches, elevation fixes, and lighting enhancements intentionally share an airport ICAO with your main airport scenery.

Right-click them in either **Install & Sort** or **My Library** (or click **Addon / Fix** in the bottom inspector) to toggle **Ignore ICAO Conflict**:
- False ICAO collisions disappear immediately (including coral-red pins on the World Map).
- Normal **version update detection** continues working whenever you download a newer release of the fix.

---

## Metadata Editor & Re-Sort In Place

If an addon was misclassified or missing an ICAO code:
1. Select one or more mods and click **Edit Metadata** (or **Edit & Re-Sort** in My Library).
2. Override Category, Airport ICAO, Continent/Country/Region, or Aircraft metadata.
3. In **My Library**, HangarSort automatically moves the installed package to its corrected folder, cleans empty parent folders, and updates any active Community junction.

---

## Companion Manuals, `layout.json` & Dependencies

- **Companion Manuals:** PDFs, checklists, and READMEs packaged beside a mod inside a wrapper archive folder are bundled automatically with the installed package without modifying `layout.json`. Click **Open Manual** whenever documentation is present.
- **Rebuild `layout.json`:** Missing or corrupt `layout.json` manifests are flagged with a `Warning` badge and can be regenerated in one click via **Rebuild layout.json**.
- **Reverse Dependencies (`USED BY`):** Inspect declared `manifest.json` library dependencies in **Storage** and receive a clear warning before uninstalling a library that other installed addons depend on.

---

Next: [Settings, Cache Cleaner & Shortcuts →](Settings-and-Tools.md)
