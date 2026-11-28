# Getting Started & 3-Folder Setup

## 1. Download & Run (Portable)

HangarSort requires no installation:

1. Download a release ZIP from [GitHub Releases](https://github.com/falcon939/HangarSort/releases):
   - **`HangarSort-vX.Y.Z-win-x64.zip`** *(~6 MB)* — Requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
   - **`HangarSort-vX.Y.Z-win-x64-standalone.zip`** *(~70 MB)* — Self-contained; includes .NET 8 and runs on any 64-bit Windows 10/11 PC.
2. Extract to any folder (e.g. `C:\Tools\HangarSort\`).
3. Run **`HangarSort.exe`**.

---

## 2. Understanding the 3-Folder Workflow

HangarSort keeps downloading, organizing, and activating addons cleanly separated:

| Folder | Role | Example |
| :--- | :--- | :--- |
| **1. Source Folder** | Staging area for newly downloaded `.zip`/`.rar`/`.7z` archives or unpacked mod folders. | `D:\MSFS\Downloads` |
| **2. Target Storage Library** | Clean, permanently organized directory tree (`Scenery`, `Aircraft`, `Liveries`, `Libraries`, `Utilities`). | `D:\MSFS\AddonLibrary` |
| **3. MSFS Community Folder** | Active simulator folder where HangarSort creates lightweight, zero-copy NTFS junctions to enabled addons. | `...\Packages\Community` |

> **Using another linker (like MSFS Addons Linker)?** You can leave Community linking optional and use HangarSort purely to clean up and sort your Target Storage folder—or let HangarSort handle both!

---

## 3. Your 4-Step Daily Workflow

1. **Configure Folders:** Click **Settings** (bottom-left) → **Folders & Linker**. Set your Source and Target folders and click **Auto-Detect** for your MSFS Community folder.
2. **Scan or Drag & Drop:** Click **Scan & Analyze**, or drag `.zip`, `.rar`, `.7z` archives (including split `.part1.rar` / `.7z.001`) or extracted folders straight onto the window.
3. **Inspect & Resolve:** Review colored status pills (`Ready`, `Update`, `Warning`, `Conflict`, `Skipped`), inspect thumbnails and bundled manuals in the bottom bar, and click **RESOLVE...** on any conflict.
4. **Preview & Organize:** Click **Dry-Run** to verify exact destination paths, then click **Organize & Move**. If you ever change your mind, **Undo Move** restores the batch back to Source.

---

Next: [Folder Structure & Smart Sorting →](Folder-Structure-and-Sorting.md)
