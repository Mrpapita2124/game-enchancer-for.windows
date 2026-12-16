<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Upscaler)</h1>

<p align="center">
  <a href="README.md">Español</a> ·
  <a href="README.en.md">English</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.fr.md">Français</a> ·
  <b>Deutsch</b> ·
  <a href="README.it.md">Italiano</a>
</p>

<p align="center">
  Eigenständige Windows-Desktop-Anwendung (WPF / .NET 8) zur Verwaltung von Upscalern, Frame Generation und Optimierungs-Mods für deine Steam-Spiele.
</p>

---

## Danksagung & Originalprojekt

Dieses Projekt basiert auf der großartigen Arbeit von **[Hooandee](https://github.com/Hooandee)** und dem Plugin **[Panel de Control](https://github.com/Hooandee/panel-de-control)** für Steam Deck und Handheld-PCs.

Diese App extrahiert **ausschließlich das Upscaler-Modul** und passt es als eigenständige Desktop-Anwendung für Windows an — ohne Decky Loader oder Xbox Game Bar. Alle Anerkennung für die Basis-Engine, Spielerezepte, GPU-Kataloge und das ursprüngliche Design gebührt **Hooandee** und den Mitwirkenden des Original-Repositorys.

---

## Hauptfunktionen

- **Automatische GPU- & Steam-Erkennung**: scannt Steam-Bibliotheken, Cover, ausführbare Dateien und Grafik-APIs (DX12, Vulkan, DLSS, FSR, XeSS).
- **Umfassende Upscaler-Verwaltung**: **OptiScaler** (`Empfohlen` / `Stabil` / `Nightly`, Qualitätsstufen & **Spielqualität verwenden**), **DLL-Modus** (FSR / XeSS), **HelixSR** (INT8 & Schärfe) sowie **Mako / Spatial Scaling** über Lossless Scaling.
- **Frame Generation (OptiScaler + Lossless Scaling)**: **OptiScaler FG** (**DLSS-G → FSR FG**-Brücke, **OptiFG**, **ANR / Multi-FG**, **Helix FG**), **Lossless Scaling (LSFG)** mit direkter `Settings.xml`-Synchronisation, **`Lossless konfigurieren`** / **`Lossless deaktivieren`**-Buttons und **automatisches GitHub-Update**.
- **Eclipse Optimierungs-Mods (Nexus Mods)**: unterstützt `.zip`, `.7z` und `.rar` mit umkehrbarem Backup.
- **Erweiterte Werkzeuge**: `OptiScaler.ini`-Editor, Stapelverarbeitung, In-Game-Hinweis, System-Tray, OptiScaler-Wiki, Screenshots und Vergleichsansicht.

---

## Aus dem Quellcode erstellen

Benötigt [.NET 8 SDK](https://dotnet.microsoft.com/de-de/download/dotnet/8.0):

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```
