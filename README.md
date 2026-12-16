<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Escaladores)</h1>

<p align="center">
  <b>Español</b> ·
  <a href="README.en.md">English</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.it.md">Italiano</a>
</p>

<p align="center">
  Aplicación de escritorio independiente para Windows (WPF / .NET 8) diseñada para gestionar escaladores, generación de fotogramas y mods de optimización en tus juegos de Steam.
</p>

---

## Créditos y proyecto original

Este proyecto está basado en el excelente trabajo de **[Hooandee](https://github.com/Hooandee)** y su plugin **[Panel de Control](https://github.com/Hooandee/panel-de-control)** para Steam Deck / handhelds.

Esta aplicación extrae **únicamente el módulo de Escaladores** y lo adapta en una aplicación de escritorio independiente para Windows, sin necesidad de Decky Loader ni Xbox Game Bar. Todos los créditos por el motor base de escaladores, recetas de juegos, catálogo de GPUs y diseño original pertenecen a **Hooandee** y a los colaboradores del repositorio original.

---

## Características principales

- **Detección automática de GPU y biblioteca de Steam**: escanea todas tus bibliotecas de Steam, carátulas, ejecutables, APIs gráficas (DX12, Vulkan, DLSS, FSR, XeSS) y estado de cada juego.
- **Gestión completa de escaladores**:
  - **OptiScaler** (con selector de modelo, canal `Recomendada` / `Estable` / `Nightly`, perfiles de calidad `Nativa` / `Calidad` / `Equilibrado` / `Rendimiento` y opción **Usar la calidad del juego**).
  - **Modo DLL** (reemplazo directo de librerías FSR / XeSS).
  - **HelixSR** (con soporte de configuración INT8 y nitidez).
  - **Mako / Escalado Espacial** adaptado a Windows a través de Lossless Scaling (`LS1`, `FSR`, `NIS`, `SGSR`, factor de escala y nitidez).
- **Generación de fotogramas (OptiScaler + Lossless Scaling)**:
  - **OptiScaler Frame Generation y Multigeneración (MFG en AMD/Intel/NVIDIA)**: puente del juego (**DLSS-G → FSR FG**), **OptiFG** (con HUDFix), **ANR** (desbloquea DLSS FG nativo ×2 en 1 clic), **Helix FG** y **Intel XeSS 3 XeFG / MFG** (descarga e instala automáticamente `libxess_fg.dll` + `libxell.dll` para multigeneración real **`×2` / `×3` / `×4`** tanto incrustada en OptiScaler como controlada desde el menú del juego).
  - **Lossless Scaling (LSFG)**: LSFG 3.0 / 2.3 / 1.1, modo Fijo o Adaptativo, multiplicador `×2`–`×6`, FPS objetivo, Flow Scale con presets y modo manual, HDR y Auto-escalar, sincronizado directamente con `%LocalAppData%\Lossless Scaling\Settings.xml`.
  - Botones rápidos **`Configurar Lossless`** (iniciar con Windows, modo rendimiento y ocultar FPS) y **`Desactivar Lossless`** (quitar del inicio automático y detenerlo) en la barra superior.
- **Actualización automática desde GitHub**: comprueba nuevas releases al abrir la app y se actualiza y reinicia sola cuando hay una nueva versión.
- **Mods de Optimización Eclipse (Nexus Mods / Packs oficiales)**:
  - Catálogo integrado para los juegos compatibles (incluyendo *Silent Hill 2*, *Cyberpunk 2077*, *The Witcher 3*, *S.T.A.L.K.E.R. 2*, *Black Myth: Wukong*, *Clair Obscur: Expedition 33*, entre otros).
  - Soporte para archivos `.zip`, `.7z` y `.rar` con copia de seguridad reversible para restaurar los archivos originales en cualquier momento.
- **Ajustes en vivo y herramientas avanzadas**:
  - Control de nitidez (Sharpness), editor de claves `OptiScaler.ini` con ayuda contextual, verificación de logs, adopción/restauración de instalaciones externas, selector de ejecutable manual y diagnóstico JSON.
  - **Acciones en lote** para instalar o desinstalar en varios juegos a la vez.
  - **Aviso en el juego** (`No`, `Al empezar`, `Siempre`), inyector automático y botón **Bandeja** para dejar la app activa en segundo plano.
  - Enlace directo a la **Wiki de OptiScaler**, envío de tecla `Insert`, captura de pantalla y visor de comparativa lado a lado.
- **Interfaz moderna en tema oscuro** y soporte multilenguaje (ES, EN, PT-BR, FR, DE, IT).

---

## Requisitos

- Windows 10 / 11 (x64).
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/es-es/download/dotnet/8.0).
- *(Opcional)* [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) en Steam para la generación de fotogramas y escalado espacial.

---

## Compilar desde el código fuente

Requiere [.NET 8 SDK](https://dotnet.microsoft.com/es-es/download/dotnet/8.0):

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```

El ejecutable se generará en `publish\win-x64\Escaladores.exe`.

---

## Licencia

Basado en [Hooandee/panel-de-control](https://github.com/Hooandee/panel-de-control). Consulta la licencia y avisos de terceros del proyecto original.
