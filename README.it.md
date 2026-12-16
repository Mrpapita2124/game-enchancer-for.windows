<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Upscaler)</h1>

<p align="center">
  <a href="README.md">Español</a> ·
  <a href="README.en.md">English</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <b>Italiano</b>
</p>

<p align="center">
  Applicazione desktop Windows autonoma (WPF / .NET 8) per gestire upscaler, frame generation e mod di ottimizzazione nei tuoi giochi Steam.
</p>

---

## Crediti e Progetto Originale

Questo progetto si basa sull'eccellente lavoro di **[Hooandee](https://github.com/Hooandee)** e sul suo plugin **[Panel de Control](https://github.com/Hooandee/panel-de-control)** per Steam Deck e PC portatili.

Questa app estrae **solo il modulo Upscaler** e lo adatta in un'applicazione desktop autonoma per Windows, senza Decky Loader né Xbox Game Bar. Tutti i crediti per il motore principale, le ricette dei giochi, il catalogo GPU e il design originale appartengono a **Hooandee** e ai contributori del repository originale.

---

## Funzionalità Principali

- **Rilevamento automatico di GPU e librerie Steam**: scansiona copertine, eseguibili e API grafiche (DX12, Vulkan, DLSS, FSR, XeSS).
- **Gestione completa degli upscaler**: **OptiScaler** (`Consigliata` / `Stabile` / `Nightly`, preset di qualità e opzione **Usa la qualità del gioco**), **Modalità DLL** (FSR / XeSS), **HelixSR** (INT8 e nitidezza) e **Mako / Scaling Spaziale** tramite Lossless Scaling.
- **Frame Generation (OptiScaler + Lossless Scaling)**: **OptiScaler FG** (ponte **DLSS-G → FSR FG**, **OptiFG**, **ANR / Multi-FG**, **Helix FG**), **Lossless Scaling (LSFG)** sincronizzato con `Settings.xml`, pulsanti rapidi **`Configura Lossless`** / **`Disattiva Lossless`** e **aggiornamento automatico** da GitHub.
- **Mod di ottimizzazione Eclipse (Nexus Mods)**: supporto per `.zip`, `.7z` e `.rar` con backup reversibile.
- **Strumenti avanzati**: editor `OptiScaler.ini`, azioni in blocco, avviso in gioco, icona nella barra di sistema, Wiki OptiScaler, screenshot e comparazione affiancata.

---

## Compilazione dal codice sorgente

Richiede [.NET 8 SDK](https://dotnet.microsoft.com/it-it/download/dotnet/8.0):

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```
