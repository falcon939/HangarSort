# FAQ & Troubleshooting

## Where are settings, presets, and caches stored?

All user data lives outside the application folder in:

```text
%USERPROFILE%\.msfs_mod_organizer\
```

- `settings.json` — Folder paths, theme, scenery Country/State rules, MSFS launcher, DPAPI-encrypted archive passwords
- `mod_overrides.json` — Manual metadata overrides & *Addon / Fix (Ignore ICAO)* flags
- `linker_presets_v1.json` — Saved Community Linker presets
- `mod_history_v3.json` — Install / Update / Undo / Uninstall log
- `installed_mods_cache_v3.json` — Fast library disk cache
- `data/`, `flags/`, `map_tiles/` — Downloaded OurAirports CSVs, cached flags, and cached map tiles

Because data is stored in your user profile, extracting a newer HangarSort release ZIP preserves all your configuration automatically.

---

## Which release ZIP should I download?

- **`HangarSort-vX.Y.Z-win-x64.zip`** *(~6 MB)* — Lightweight download if you already have the .NET 8 Desktop Runtime installed.
- **`HangarSort-vX.Y.Z-win-x64-standalone.zip`** *(~70 MB)* — Self-contained; includes .NET 8 and runs on any Windows 10/11 64-bit PC out of the box.

---

## Windows SmartScreen says "Windows protected your PC"

If running an unsigned community release, Windows Defender SmartScreen may show a warning until a release builds download reputation or is code-signed. You can verify the ZIP's integrity against the **`SHA256SUMS.txt`** file attached to every GitHub Release, then click **More info → Run anyway** (or build directly from source via `dotnet build`).

---

## Does HangarSort require Administrator privileges?

No. HangarSort creates standard NTFS directory junctions, which do not require elevation on Windows.

---

## Can I use HangarSort alongside MSFS Addons Linker?

Yes! You can either:
- Use HangarSort purely to clean up and sort your addon storage directory while continuing to activate mods with MSFS Addons Linker, **or**
- Use HangarSort's built-in Community Linker directly—it recognizes existing junctions and refuses to overwrite or delete real folders in `Community`.

---

## A newly installed or externally moved addon isn't showing in My Library

My Library loads instantly from a persistent disk cache. Click **Tools → Full Disk Rescan (Refresh Cache)** in **My Library** to rebuild the cache from disk.

---

## Where can I view open-source licenses?

Click the **`(i)` About & Licenses** icon in the bottom-left sidebar of HangarSort, or open `THIRD-PARTY-NOTICES.txt` included in every release folder.
