<div align="center">

# F76 Manager

**A modern, all-in-one mod manager, BA2 studio, config editor, and INI tweaker for Fallout 76.**

[![Nexus Mods](https://img.shields.io/badge/Nexus%20Mods-Download-DA8E35?style=for-the-badge)](https://www.nexusmods.com/fallout76/mods/3674)
[![Discord](https://img.shields.io/badge/Discord-Join-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.gg/T7T7NbCQxC)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support-FF5E5B?style=for-the-badge&logo=kofi&logoColor=white)](https://ko-fi.com/moddedwolf)

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6)
![Linux](https://img.shields.io/badge/Linux-Beta-FCC624?logo=linux&logoColor=black)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![Languages](https://img.shields.io/badge/languages-12-blue)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

</div>

---

## Overview

F76 Manager handles Fallout 76 mod installation, load order, conflict resolution, BA2 bundling, config editing, INI tweaks, Pip-Boy colors, and backups from one clean interface — supporting **Steam (Live & PTS)** and **Xbox / Game Pass**.

## Contents

- [Key Features](#key-features)
  - [Mod Management & Load Order](#mod-management--load-order)
  - [Nexus Mods Integration](#nexus-mods-integration)
  - [BA2 Studio (Bundle · Build · Create)](#ba2-studio-bundle--build--create)
  - [ESP Highlights Builder](#esp-highlights-builder)
  - [Config Manager & Built-In Editor](#config-manager--built-in-editor)
  - [Game Tweaks & Pip-Boy Customizer](#game-tweaks--pip-boy-customizer)
  - [Profiles, Backups, Dashboard & Themes](#profiles-backups-dashboard--themes)
- [Requirements](#requirements)
- [Installation](#installation)
- [Building from Source](#building-from-source)
- [Credits & Special Thanks](#credits--special-thanks)
- [License](#license)

---

## Key Features

### Mod Management & Load Order

- **Drag-and-Drop Installs** — Drop `.ba2`, `.zip`, `.7z`, `.rar`, loose folders, or `.f76presetpack` files straight onto the window.
- **Quick Deploy & Play** — Toggle mods, drag to reorder, rename mods with notes, customize TYPE badge colors, and deploy & launch straight from the Mods tab (or with customizable global keyboard shortcuts).
- **Mod Presets & Preset Packs** — Organize loadouts into presets, toggle per-preset update tracking, and export/import shareable `.f76preset` / `.f76presetpack` files (including mods + Nexus metadata).
- **Steam Live, Steam PTS & Xbox / Game Pass** — Switch installs in one click, sync INI tweaks across platforms, and transfer mods or configs between installs.
- **Virtual Mod Mode** — Keep mods staged outside your game folder — mods are applied only while Fallout 76 runs through F76 Manager, then cleaned up on exit (ideal for protected Xbox/Game Pass installs).
- **Content-Aware Conflict Detection** — Separates real differing conflicts from harmless byte-identical duplicates, shows which mod wins, and lets you click **Make Winner** to reorder load order directly from the conflict modal.
- **Archive INI Key Support** — Auto-detects or lets you choose between `sResourceArchive2List` and `sResourceIndexFileList` (for languages that require it).

### Nexus Mods Integration

- **Nexus Mods Sign-In & NXM Links** — Supports one-click *Mod Manager Download* links from Nexus Mods.
- **Update Checker & Bulk Update All** — Track linked mods, check for updates, and update all outdated mods in one pass.
  > Direct downloads require Nexus Premium; free accounts open the download page and import automatically via NXM.
- **Nexus Collection Import** — Paste a Fallout 76 Collection URL to queue and download all mods, check for newer collection revisions, and view added/removed/updated diffs.
- **In-App Manager Updates** — Checks Nexus for newer F76 Manager releases with a full changelog viewer while keeping your mods, configs, and profiles intact.

### BA2 Studio (Bundle · Build · Create)

- **Combine & Optimize BA2s** — Merge multiple mods, external BA2s, or loose folders into optimized **General**, **DDS**, or **Auto** BA2 archives (compression levels 0–9) to stay under Fallout 76's archive limit.
- **BA2 Inspector & In-Place Editing** — Browse archive folder trees, filter and extract individual files/folders, replace or add files inside an archive, copy creations between Live & PTS, or share them as a `.zip`.
- **Built-In File Previews** — Includes a pop-out preview window and inline text editing:

  | Type | Formats | Preview |
  | --- | --- | --- |
  | 3D Meshes | `.nif` | WebGL2 orbit / zoom / wireframe |
  | Textures | `.dds` | ✔ |
  | Materials | `.bgsm` / `.bgem` | ✔ |
  | Audio | `.xwm` `.fuz` `.wav` `.ogg` `.mp3` `.flac` | Playback & seek controls |
  | Flash UI | `.swf` | Stage, bitmaps, ActionScript, strings |
  | Havok | `.hkx` | Skeletons & animations |
  | Other | Text / JSON / Hex | ✔ |

### ESP Highlights Builder

- **Custom Glow & Marker Mods** — Scan your game data to browse enemies, bosses, bobbleheads, magazines, plans, junk components, flora, workbenches, and more.
- **Live 3D Look & Marker Editor** — Customize highlight style, color, opacity, through-walls visibility, and 3D markers (beam, arrow, icon, letter, spin) with a live 3D preview before building directly into BA2 Studio.
- **Projects & Import** — Save/open ESP projects or import existing `.ba2` highlight mods to edit them.

### Config Manager & Built-In Editor

- **Dedicated Configs Tab** — Manage mod `.ini`, `.json`, `.txt`, and `.toml` files separately from BA2 mods, with an optional setting to ignore config files when importing archives.
- **Text & JSON Tree Editor** — Edit configs in raw **Text** view or structured **JSON Tree** view with live find, JSON validation & formatting, inline color pickers, key sorting/reordering, customizable editor font & size (<kbd>Ctrl</kbd> + Mouse Wheel / <kbd>Ctrl</kbd> + <kbd>0</kbd>), and original encoding preservation.

### Game Tweaks & Pip-Boy Customizer

- **One-Click Presets** — Vanilla+, Performance, Ultra, and Potato PC.
- **Full INI Tweaks** — Shadows, grass, godrays, LOD, water, decals, anti-aliasing, VSync & Frame Rate Cap (auto-applies on NVIDIA GPUs), First-Person / Third-Person / Pip-Boy FOV, faster loading, network tweaks, and a direct `Custom.ini` / `Prefs.ini` editor.
- **Pip-Boy, Quick-Boy & Power Armor Colors** — Customize each screen independently with presets and live preview, or use **Sync All Colors**.

### Profiles, Backups, Dashboard & Themes

- **Configuration Profiles** — Save full snapshots of enabled mods, load order, and INI settings and switch between them anytime.
- **Timestamped Backups & Restore** — Back up, search, preview, and restore INIs, mods, and configs (with automatic pre-restore snapshots and vanilla file backups).
- **Dashboard** — Configuration Health status, Quick Stats, customizable Quick Actions, and **Your Links** (Nukacrypt, Minerva Schedule, Atomic Shop, or your own custom links).
- **Theme Creator & Custom Themes** — Includes **Fallout**, **Vault-Tec Blue**, **Red & Black**, and **Enclave** themes, plus a live Theme Creator with custom colors, logos, animated GIF banners, and `.f76theme` import/export.
- **Pop-Out Logs & 12 Languages** — Detachable Activity & Error Logs window and full UI translations:

  English · Deutsch · Español · Français · Italiano · 日本語 · 한국어 · Polski · Português (BR) · Русский · 简体中文 · 繁體中文

---

## Requirements

| | |
| --- | --- |
| **Windows** | Windows 10 / 11 (64-bit) with [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (pre-installed on modern Windows) |
| **Linux (Beta)** | A Linux Beta build is available in the Nexus Mods Files tab — works on Linux desktops and Steam Deck via Steam/Proton. Please report any bugs on [Discord](https://discord.gg/T7T7NbCQxC) or [GitHub Issues](https://github.com/ModdedWolf/F76Manager/issues)! |
| **Optional** | [7-Zip](https://www.7-zip.org/) or [WinRAR / UnRAR](https://www.rarlab.com/) for importing `.7z` and `.rar` archives (auto-detected, or set manually in Settings) |

## Installation

1. Download the latest release from [Nexus Mods](https://www.nexusmods.com/fallout76/mods/3674) or [GitHub Releases](https://github.com/ModdedWolf/F76Manager/releases).
2. Extract the zip to its own folder (e.g. `C:\Tools\F76Manager`).
3. Run `F76Manager.exe` — no installation wizard required.

> [!WARNING]
> **Antivirus note:** F76 Manager is an unsigned, self-contained single-file executable. Some antivirus tools may occasionally flag unsigned apps as a false positive. The full source code is public in this repository.

---

## Building from Source

**Requirements:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (Windows, x64)

```powershell
cd AppWrapper\F76ManagerApp
.\build.ps1
```

Or just run `1build.bat` from the repo root. The build syncs `WebSrc/`, publishes `F76Manager` (`win-x64`, self-contained), and puts release zips under `Release/`.

<details>
<summary><b>Project layout</b></summary>

```
AppWrapper/F76ManagerApp/        Main app (F76Manager.exe)
  Managers/                      Mod, bundle, and config logic
  Form1.*.cs                     WinForms host + WebView2 bridge
  build.ps1                      Build script
AppWrapper/F76ManagerApp.Tests/  Tests
WebSrc/                          UI (embedded at build time)
```

</details>

---

## Credits & Special Thanks

- **EGOFALCON** — Thank you for testing!

## License

Released under the [MIT License](LICENSE).
