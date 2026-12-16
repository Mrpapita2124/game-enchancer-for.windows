<p align="center">
  <img src="assets/logo.png" alt="Game Enhancer for Windows" width="128" height="128" />
</p>

<h1 align="center">Game Enhancer for Windows (Escaladores)</h1>

<p align="center">
  <a href="README.md">Español</a> ·
  <a href="README.en.md">English</a> ·
  <b>Português (BR)</b> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.it.md">Italiano</a>
</p>

<p align="center">
  Aplicativo desktop independente para Windows (WPF / .NET 8) para gerenciar upscalers, geração de quadros e mods de otimização nos seus jogos da Steam.
</p>

---

## Créditos e Projeto Original

Este projeto é baseado no excelente trabalho de **[Hooandee](https://github.com/Hooandee)** e seu plugin **[Panel de Control](https://github.com/Hooandee/panel-de-control)** para Steam Deck e portáteis.

Este aplicativo extrai **apenas o módulo de Escaladores** e o adapta como um programa de desktop independente para Windows, sem precisar de Decky Loader ou Xbox Game Bar. Todos os créditos pelo motor principal, receitas de jogos, catálogo de GPUs e design original pertencem a **Hooandee** e aos colaboradores do repositório original.

---

## Principais Recursos

- **Detecção automática de GPU e bibliotecas da Steam**: identifica capas, executáveis, APIs gráficas (DX12, Vulkan, DLSS, FSR, XeSS) e o status de cada jogo.
- **Gerenciamento completo de upscalers**:
  - **OptiScaler** (seleção de modelos, canais `Recomendada` / `Estável` / `Nightly`, perfis de qualidade e opção **Usar a qualidade do jogo**).
  - **Modo DLL** (substituição direta de bibliotecas FSR / XeSS).
  - **HelixSR** (com suporte a INT8 e nitidez).
  - **Mako / Escalamento Espacial** adaptado ao Windows via Lossless Scaling (`LS1`, `FSR`, `NIS`, `SGSR`, fator de escala e nitidez).
- **Geração de Quadros (OptiScaler + Lossless Scaling)**:
  - **OptiScaler Frame Generation**: ponte do jogo (**DLSS-G → FSR FG**), **OptiFG** (com HUDFix), **ANR** (Multi-FG / substituição) e **Helix FG**, configuráveis antes da instalação ou em tempo real sem reinstalar.
  - **Lossless Scaling (LSFG)**: LSFG 3.0 / 2.3 / 1.1, modo Fixo ou Adaptativo, multiplicador `×2`–`×6`, FPS alvo, Flow Scale, HDR e Auto-Scale, sincronizado com `Settings.xml` + botões **`Configurar Lossless`** e **`Desativar Lossless`**.
- **Atualização automática via GitHub**: detecta novas versões ao abrir e se atualiza sozinho.
- **Mods de Otimização Eclipse (Nexus Mods e pacotes oficiais)**:
  - Suporte a `.zip`, `.7z` e `.rar` com backup reversível para restaurar os arquivos originais a qualquer momento.
- **Ferramentas em tempo real e avançadas**: nitidez, editor `OptiScaler.ini`, verificação de logs, ações em lote, aviso no jogo, minimização para a bandeja, Wiki do OptiScaler, capturas e comparativo lado a lado.

---

## Compilar a partir do código-fonte

Requer [.NET 8 SDK](https://dotnet.microsoft.com/pt-br/download/dotnet/8.0):

```powershell
dotnet build Escaladores.sln -c Release
dotnet publish src\Escaladores.App\Escaladores.App.csproj -c Release -r win-x64 --no-self-contained -o publish\win-x64
```
