<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Upscalers)</h1>

<p align="center">
  <a href="README.md">Español</a> ·
  <b>English</b> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.it.md">Italiano</a>
</p>

<p align="center">
  Standalone Windows desktop application (WPF / .NET 8) to manage upscalers, frame generation, and optimization mods for your Steam games.
</p>

---

## Credits & Original Project

This project is based on the awesome work of **[Hooandee](https://github.com/Hooandee)** and their **[Panel de Control](https://github.com/Hooandee/panel-de-control)** plugin for Steam Deck and handheld PCs.

This app extracts **only the Upscalers module** and adapts it into a standalone Windows desktop application, with no Decky Loader or Xbox Game Bar required. Full credit for the core upscaler engine, game recipes, GPU catalog, and original design goes to **Hooandee** and the contributors of the original repository.

---

## Key Features

- **Automatic GPU & Steam Library Detection**: scans all Steam libraries, cover art, executables, graphics APIs (DX12, Vulkan, DLSS, FSR, XeSS), and installation state for every game.
- **Full Upscaler Management**:
  - **OptiScaler** (model picker, `Recommended` / `Stable` / `Nightly` release channels, `Native` / `Quality` / `Balanced` / `Performance` presets, and **Use in-game quality** toggle).
  - **DLL Mode** (direct FSR / XeSS library replacement).
  - **HelixSR** (with INT8 mode and sharpness controls).
  - **Mako / Spatial Scaling** adapted for Windows via Lossless Scaling (`LS1`, `FSR`, `NIS`, `SGSR`, scale factor, and sharpness).
- **Frame Generation (OptiScaler + Lossless Scaling)**:
  - **OptiScaler Frame Generation & Multi-Frame Generation (MFG on AMD/Intel/NVIDIA)**: in-game bridge (**DLSS-G → FSR FG**), **OptiFG** (with HUDFix), **ANR** (unlocks native ×2 DLSS FG in 1 click), **Helix FG**, and **Intel XeSS 3 XeFG / MFG** (automatically downloads & installs `libxess_fg.dll` + `libxell.dll` for real **`×2` / `×3` / `×4`** multi-frame generation, either embedded in OptiScaler or toggled from the game's own menu).
  - **Lossless Scaling (LSFG)**: LSFG 3.0 / 2.3 / 1.1, Fixed or Adaptive mode, `×2`–`×6` multiplier, target FPS, Flow Scale presets & manual slider, HDR, and Auto-Scale, synced directly with `%LocalAppData%\Lossless Scaling\Settings.xml`.
  - One-click top-bar buttons **`Configure Lossless`** (Windows startup, Performance mode, hide FPS) and **`Disable Lossless`** (remove from Windows startup & stop background process).
- **Automatic GitHub Updates**: checks GitHub Releases on startup and automatically downloads, applies, and relaunches newer portable versions.
- **Eclipse Optimization Mods (Nexus Mods & Official Packs)**:
  - Built-in catalog for compatible games (*Silent Hill 2*, *Cyberpunk 2077*, *The Witcher 3*, *S.T.A.L.K.E.R. 2*, *Black Myth: Wukong*, *Clair Obscur: Expedition 33*, and more).
  - Supports `.zip`, `.7z`, and `.rar` archives with atomic reversible backups so original game files can always be restored.
- **Live Controls & Advanced Tools**:
  - Sharpness controls, `OptiScaler.ini` key editor with contextual hints, log verification, foreign install adopt/restore, custom executable override, and JSON diagnostics.
  - **Bulk actions** to install or uninstall across multiple games at once.
  - **In-game overlay badge** (`Off`, `On start`, `Always`), automatic process injector, and **Minimize to Tray** support.
  - Direct **OptiScaler Wiki** links, `Insert` hotkey trigger, screenshot capture, and side-by-side comparison viewer.
- **Modern Dark Desktop UI** with 6 languages (ES, EN, PT-BR, FR, DE, IT).

---

## Requirements

- Windows 10 / 11 (x64).
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
- *(Optional)* [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) on Steam for frame generation and spatial scaling.

---

## Build from Source

Requires [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0):

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```

The compiled executable will be placed in `publish\win-x64\Escaladores.exe`.
