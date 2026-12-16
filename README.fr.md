<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Upscalers)</h1>

<p align="center">
  <a href="README.md">Español</a> ·
  <a href="README.en.md">English</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <b>Français</b> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.it.md">Italiano</a>
</p>

<p align="center">
  Application de bureau Windows autonome (WPF / .NET 8) pour gérer les upscalers, la génération d'images et les mods d'optimisation de vos jeux Steam.
</p>

---

## Crédits et Projet Original

Ce projet est basé sur le remarquable travail de **[Hooandee](https://github.com/Hooandee)** et son plugin **[Panel de Control](https://github.com/Hooandee/panel-de-control)** pour Steam Deck et PC portables.

Cette application extrait **uniquement le module Upscalers** et l'adapte en une application de bureau Windows autonome, sans Decky Loader ni Xbox Game Bar. Tous les crédits pour le moteur d'upscaling, les recettes de jeux, le catalogue GPU et la conception originale reviennent à **Hooandee** et aux contributeurs du dépôt original.

---

## Fonctionnalités Principales

- **Détection automatique du GPU et de la bibliothèque Steam** : détecte vos bibliothèques, jaquettes, exécutables et API graphiques (DX12, Vulkan, DLSS, FSR, XeSS).
- **Gestion complète des upscalers** : **OptiScaler** (canaux `Recommandée` / `Stable` / `Nightly`, profils de qualité et option **Utiliser la qualité du jeu**), **Mode DLL** (FSR / XeSS), **HelixSR** (INT8 & netteté) et **Mako / Mise à l'échelle spatiale** via Lossless Scaling.
- **Génération d'images (OptiScaler + Lossless Scaling)** : **OptiScaler FG** (pont **DLSS-G → FSR FG**, **OptiFG**, **ANR / Multi-FG**, **Helix FG**), **Lossless Scaling (LSFG)** synchronisé avec `Settings.xml`, boutons rapides **`Configurer Lossless`** / **`Désactiver Lossless`** et **mise à jour automatique** depuis GitHub.
- **Mods d'optimisation Eclipse (Nexus Mods)** : prise en charge `.zip`, `.7z` et `.rar` avec sauvegarde réversible.
- **Outils avancés** : éditeur `OptiScaler.ini`, actions par lot, badge en jeu, réduction dans la barre d'état, Wiki OptiScaler, captures et comparateur côte à côte.

---

## Compiler depuis les sources

Nécessite [.NET 8 SDK](https://dotnet.microsoft.com/fr-fr/download/dotnet/8.0) :

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```
