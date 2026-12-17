# Contexto Portable del Proyecto — Game Enhancer for Windows (Escaladores)

> Este archivo resume toda la arquitectura, decisiones de diseño, preferencias del usuario, historial de cambios e instrucciones de compilación/publicación para poder continuar el desarrollo desde cualquier dispositivo o asistente de IA sin perder contexto.

---

## 1. Resumen del proyecto

- **Nombre**: **Game Enhancer for Windows** (`Escaladores`)
- **Repositorio**: `https://github.com/Mrpapita2124/game-enchancer-for.windows` (rama principal: `main`)
- **Versión actual**: `v1.0.9` (commit base `671ff57`)
- **Origen y créditos**: Adaptación independiente para Windows de escritorio del módulo **Escaladores** del plugin original [Panel de Control](https://github.com/Hooandee/panel-de-control) de **Hooandee** (originalmente hecho para Steam Deck / Decky y widget de Xbox Game Bar).
- **Tecnología**: C# / **.NET 8** (`net8.0-windows` WPF + WinForms tray + `netstandard2.0` Core), publicado como ejecutable **portable single-file `win-x64` self-contained**.
- **Idioma principal**: Español (README principal en español + traducciones en inglés, portugués, francés, alemán e italiano).
- **Identidad visual**: Tema oscuro inspirado en Steam Deck / Decky, con ícono de patata estilo dibujo animado sobre fondo amarillo (`assets/logo.png`, `src/Escaladores.App/app.ico`, `src/Escaladores.App/logo.png`).

---

## 2. Arquitectura del repositorio

```text
escaladores-app/
├── Escaladores.sln
├── Directory.Build.props
├── PROJECT_CONTEXT.md                 # Este archivo de contexto portable
├── README.md (+ .en, .pt-BR, .fr, .de, .it)
├── .github/workflows/release.yml      # CI/CD: al subir un tag v*, compila portable win-x64 y crea GitHub Release
├── assets/
│   └── logo.png
├── data/                              # Catálogos embebidos (builds, recetas, reglas GPU, eclipse.json)
└── src/
    ├── Escaladores.Core/              # Lógica pura (netstandard2.0): escáner de juegos, planner, modelos, INI
    │   └── Upscalers/
    │       ├── GameFolder.cs          # Escanea ejecutables y DLLs nativas (dlss, fsr31, fsr2, xess, dlssg, fsrfg, xefg)
    │       ├── UpscalerPlanner.cs     # Rutas de escalado y Frame Gen (game, optiscaler, anr, helixsr-fg)
    │       ├── UpscalersControl.cs    # DTOs (UpscalerGameSummary, UpscalerGameDetail, etc.)
    │       └── ...
    ├── Escaladores.Engine/            # Servicios de Windows (net8.0-windows)
    │   └── Upscalers/
    │       ├── UpscalerService.cs     # Orquestador principal de juegos, instalaciones y diagnósticos
    │       ├── UpscalerSettingsService.cs
    │       ├── EclipseModService.cs   # Mods Eclipse de Nexus Mods (.zip/.7z/.rar vía UnRAR/7z/tar) con backup reversible
    │       ├── LosslessScalingService.cs # Lectura/escritura de %LocalAppData%\Lossless Scaling\Settings.xml y registro Run
    │       ├── AutoUpdaterService.cs  # Auto-actualizador desde GitHub Releases (API + fallback redirect + robocopy)
    │       ├── InGameBadgeService.cs  # Aviso en el juego
    │       └── UpscalerInjector.cs
    └── Escaladores.App/               # Interfaz WPF (net8.0-windows)
        ├── App.xaml                   # Tema oscuro completo (incluye ControlTemplates oscuros para ComboBox/ComboBoxItem)
        ├── MainWindow.xaml            # Layout principal + modal propio AppDialogOverlay
        ├── MainWindow.xaml.cs         # Lista lateral de juegos, búsqueda, filtros, tarjetas de juegos
        ├── MainWindow.Detail.cs       # Vista detalle del juego, ModelPicker, calidad, acciones principales
        ├── MainWindow.Settings.cs     # Ajustes de imagen, nitidez, INT8, guardado de OptiScaler
        ├── MainWindow.Sources.cs      # Editor OptiScaler.ini, verificación, diagnóstico, exe personalizado
        ├── MainWindow.Extras.cs       # Eclipse, Lossless Scaling (LSFG/Mako), Frame Generation unificado, botones top bar
        └── UpscalerRuntime.cs         # Contenedor de servicios en ejecución
```

---

## 3. Funcionalidades clave y decisiones de diseño

### 3.1 Barra lateral de juegos (`MainWindow.xaml.cs`)
- **Tarjetas limpias estilo Decky**:
  - **Puntito verde** (`8×8`, `SuccessBrush`) en la **esquina superior derecha** de la tarjeta si el juego tiene cualquier ajuste activado (OptiScaler/DLL/HelixSR, Lossless Scaling, Mako o Eclipse). Ámbar (`WarnBrush`) solo si hay advertencia (`Foreign`/`Missing`).
  - **Línea de tecnologías debajo del título**:
    - Sin cambios aplicados: muestra en **gris** (`TextMutedBrush`) las tecnologías **base** detectadas en la carpeta del juego (`DLSS`, `FSR 3.1`, `FSR 2`, `XeSS`, `DLSS FG`, `FSR FG`, `XeFG`).
    - Con cambios aplicados: esas **mismas letras en la misma posición** se vuelven **verdes** (`SuccessBrush`) mostrando las tecnologías por las que fueron reemplazadas (ej. `FSR 4.1.2 · ANR FG` o `FSR 4.1.2 · LSFG ×3`).
- **Filtros**: `Todos`, `Instalados`, `Eclipse`, buscador por nombre/AppID y sección colapsable `⚙ Opciones` (`Aviso en el juego`, `Gestionar varios juegos`).

### 3.2 Reescaladores y calidad
- Selector unificado (`OptiScaler`, `Modo DLL`, `HelixSR`, `Mako`).
- Selector de canal de OptiScaler (`Recomendada`, `Estable`, `Nightly`).
- Opción **Usar la calidad del juego** (`quality = null`) además de los presets (`Nativo`, `Calidad`, `Equilibrado`, `Rendimiento`).

### 3.3 Generación de fotogramas (decisión consolidada en `v1.0.8`)
- **Rutas de OptiScaler (compatibles con AMD, Intel y NVIDIA)**:
  - `OptiScaler · Juego (DLSS-G → FSR FG)`
  - `OptiScaler · OptiFG (Integrado en OptiScaler)`
  - `OptiScaler · ANR (Apex Neural Rendering FG)` — incluye reinstalación automática en 1 clic si hace falta el paquete ANR.
  - `OptiScaler · Helix FG` (en juegos compatibles)
- **Política de Multigeneración (MFG)**:
  - **NO** se incluye selector de multiplicador MFG ni XeFG en OptiScaler.
  - En `UpscalerPlanner.cs`, `DLSSG.InterpolationCount`, `DLSSG.OverrideInterpolationCount`, `FlipMeter.InterpolationCount`, `XeFG.InterpolationCount` y `XeFG.OverrideInterpolationCount` se mantienen en `auto`: si el juego soporta multigeneración nativa, se controla exclusivamente desde los controles del propio juego.
  - La multigeneración externa (`×2`–`×6` y modo Adaptativo) es **exclusivamente mediante `Lossless Scaling (LSFG)`**.

### 3.4 Integración con Lossless Scaling (`LosslessScalingService.cs`)
- Sincroniza perfiles con `%LocalAppData%\Lossless Scaling\Settings.xml` usando el esquema real (`LSFG3Mode1`, `LSFGSize`, `HdrSupport`, `AutoScaleDelay`, `DrawFps`, `StartAtWindowsStartup`, `MinimizeToTray`, `CloseToTray`).
- Botones en la barra superior:
  - **`🦆 Configurar Lossless`**: activa inicio con Windows (minimizado en bandeja), modo rendimiento y oculta el contador de FPS.
  - **`Desactivar Lossless`**: quita el inicio automático con Windows y detiene el proceso en segundo plano.

### 3.5 Mods de Optimización Eclipse (`EclipseModService.cs`)
- Catálogo embebido de 15 juegos (`eclipse.json`) con enlace directo a Nexus Mods y copia de seguridad reversible.
- Extracción de `.zip`, `.7z` y `.rar` usando `7za.exe` embebido + fallback a `UnRAR.exe` (WinRAR), `7z.exe` del sistema y `tar.exe` de Windows 11, filtrando entradas de directorio sin `/` final (`FilterOutDirectoryEntries`).

### 3.6 Auto-actualizador (`AutoUpdaterService.cs`)
- Comprueba automáticamente nuevas releases en GitHub al iniciar y al hacer clic en el botón de versión (`v1.0.9`) en la barra superior.
- Usa la API de GitHub Releases con **fallback por redirección web** (`/releases/latest`) para evitar errores de rate-limit.
- Descarga el ZIP portable y aplica la actualización con un script `apply_update.cmd` basado en **`robocopy` con reintentos** (resiste bloqueos de archivos de OneDrive) y registra logs en `%LocalAppData%\Escaladores\update.log`.

---

## 4. Reglas y preferencias importantes

1. **Nunca usar `MessageBox` nativos de Win32**: todos los avisos y confirmaciones deben mostrarse usando el modal oscuro propio dentro de la ventana (`ShowAppDialog` / `AppDialogOverlay`).
2. **Mantener coherencia visual oscura**: cualquier control nuevo (especialmente `ComboBox`, menús o diálogos) debe usar los estilos oscuros de `App.xaml` para evitar fondos blancos por defecto de WPF.
3. **Portable y sin dependencias externas**: la publicación oficial siempre es `win-x64` self-contained single-file.
4. **Créditos**: mantener siempre el crédito a **Hooandee** en los README.
5. **Versionado**: al sacar una nueva versión, actualizar `<Version>` en `src/Escaladores.App/Escaladores.App.csproj` y el texto `Content="vX.Y.Z"` en `src/Escaladores.App/MainWindow.xaml`.

---

## 5. Cómo compilar y publicar una nueva versión

### Requisitos
- Windows 10/11 x64
- **.NET 8 SDK** (`dotnet --version` >= `8.0.x`)
  *(En el equipo original el SDK estaba instalado localmente en `%USERPROFILE%\.dotnet\dotnet.exe`)*

### Compilar portable local (PowerShell)
```powershell
$pub = ".\publish\portable-win-x64"
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }

dotnet publish .\src\Escaladores.App\Escaladores.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o $pub

New-Item -ItemType Directory -Path ".\release" -Force | Out-Null
Compress-Archive -Path "$pub\*" -DestinationPath ".\release\Game-Enhancer-for-Windows-vX.Y.Z-portable-win-x64.zip" -Force
```

### Publicar release en GitHub
Al hacer push de un tag `v*`, `.github/workflows/release.yml` compila el portable y crea automáticamente la GitHub Release:
```powershell
git add -A
git commit -m "vX.Y.Z: descripción del cambio"
git tag vX.Y.Z
git push origin main
git push origin vX.Y.Z
```

---

## 6. Historial de versiones

- **`v1.0.0`**: Primera release portable para Windows (módulo Escaladores de Hooandee, UI oscura estilo Steam Deck, Eclipse, Lossless Scaling, icono de patata, READMEs multilingües).
- **`v1.0.1`**: Botón `Desactivar Lossless` en barra superior + auto-actualizador desde GitHub.
- **`v1.0.2`**: Restauradas rutas de Generación de fotogramas de OptiScaler (`Juego`, `OptiFG`, `ANR`, `Helix FG`) y actualización de READMEs.
- **`v1.0.3`**: Reinstalación automática en 1 clic para `ANR` / `Helix FG` y estados más claros.
- **`v1.0.4`**: Selector experimental de MFG en OptiScaler (posteriormente retirado en `v1.0.8`).
- **`v1.0.5`**: Fix del auto-actualizador para carpetas en OneDrive (`robocopy` + reintentos + `update.log`), fallback sin rate-limit y botón de versión clicable.
- **`v1.0.6`–`v1.0.7`**: Pruebas de modo nativo y XeFG MFG (retirados en `v1.0.8` por decisión del usuario).
- **`v1.0.8`**: Simplificación de Generación de fotogramas: FG normal completo para AMD (`ANR`/`Apex`, `OptiFG`, `Juego`, `Helix FG`); multigeneración exclusivamente vía Lossless Scaling o controles nativos del juego.
- **`v1.0.9`**: Rediseño de tarjetas de la barra lateral: puntito verde arriba a la derecha si hay cambios activos, tecnologías base del juego en gris que pasan a verde con las tecnologías reemplazadas al aplicar cambios.
