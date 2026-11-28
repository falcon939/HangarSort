# Built-In Community Linker & Presets

HangarSort includes a zero-admin Community Linker built directly into **My Library** and **World Explorer**.

---

## Zero-Admin NTFS Directory Junctions

- **Zero Extra Disk Space:** Links point from `MSFS\Packages\Community\<ModName>` straight to the package inside your organized Target Library.
- **No Administrator Rights Needed:** Uses native Windows NTFS directory junctions (`FSCTL_SET_REPARSE_POINT`), which work under standard user accounts.
- **Auto-Detect `UserCfg.opt`:** In **Settings → Folders & Linker**, click **Auto-Detect** to discover MSFS 2024 and MSFS 2020 (MS Store & Steam) Community folders automatically.
- **Real Folder Safety:** HangarSort never overwrites or deletes real (non-junction) folders inside `Community`. Existing junctions created by **MSFS Addons Linker** are recognized and managed seamlessly.

---

## Linking & Unlinking Addons

- **Single Addon:** Toggle the **ACTIVE** checkbox on any row in **My Library**.
- **Selected or Filtered Batch:** Select multiple rows and click **Link Selected / Unlink Selected**, or open **Tools → Link All Filtered / Unlink All Filtered** after filtering by type, sim version, or search keyword.
- **Whole Regions (World Explorer):** Check or uncheck any **Continent**, **Country**, or **State** node in the geographic tree to enable or disable all sceneries in that region in one click.
- **Clean Broken Links:** Open **Tools → Clean Broken / Dead Symlinks** to remove dangling junctions whose target folders were moved outside HangarSort.

---

## Named Flying Presets

Keep MSFS startup fast by loading only the addons you need for a flight:

1. Enable your desired addons (e.g. European airports + Airbus A320).
2. Type a name in the **Presets** bar (e.g. `Europe IFR Airliners`) and click **Save**.
3. Switch anytime by selecting a preset and clicking **Apply** — HangarSort unlinks packages outside the preset and links every package in the preset automatically.

---

## Automatic Link Sync

- Enable **Automatically link newly organized or updated addons** in **Settings → Folders & Linker** if you want new installs enabled immediately.
- When you **update**, **re-sort**, **reorganize Country/State folders**, **undo**, or **uninstall** a linked addon, HangarSort automatically updates or removes its Community junction so links never go stale.

---

Next: [Scenery World Explorer Map →](World-Explorer-Map.md)
