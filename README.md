# Open-TRCC

<p align="center">
  <img src="src/WatercoolerLcd.App/Assets/app_logo.png" alt="Open-TRCC logo" width="112">
</p>

<p align="center">
  <strong>A modern Windows studio for Thermalright LCD displays.</strong><br>
  Design a screen, arrange live system information, preview it at the display's resolution, and send it to compatible hardware.
</p>

<p align="center">
  <a href="https://github.com/ropcastr/Open-TRCC/releases/latest">Download Open-TRCC 1.1</a>
  · <a href="https://github.com/ropcastr/Open-TRCC/issues">Report a problem</a>
</p>

![Open-TRCC Studio interface](assets/Open-TRCC.png)

---

## English

Open-TRCC is an open-source Windows application for creating and managing layouts for LCDs found on Thermalright liquid coolers and related displays. Its editor follows the selected or detected display profile instead of assuming one fixed canvas size.

### Features

- Arrange display elements by dragging them on the preview, using smart alignment guides (canvas center and widget-to-widget snapping), quick alignment buttons, `Ctrl+C`/`Ctrl+V`, `Alt+Scroll` rotation, or editing their properties in a contextual inspector.
- Add CPU/GPU temperatures, wattage (`CPU W` / `GPU W`), clock, memory, pump and fan RPM, real-time graphs, clocks, and custom text — with manual sensor mapping for multi-GPU, pump, fan, and SSD selection.
- Customize colors with a built-in dark HSV color picker featuring dominant-color extraction from the active background, theme color swatches, and preset thumbnails.
- Work with images, GIFs, videos (including visual FFmpeg trim sliders), and Thermalright `.zt` animations.
- Automatically switch themes by active game/application and optionally pulse a red thermal alert border when CPU/GPU temperatures cross your threshold.
- Sleep the LCD automatically when the Windows session locks (`Win+L`) or when the monitor turns off for inactivity, and auto-reconnect after sleep or USB hot-plug.
- Shield virtual LCD storage devices (`USBLCD USB PRC System`) from SMART polling, use shared-memory backpressure, and inspect detailed USB events via `usb_diagnostics.log`.
- Single-instance protection, immediate background streaming when launched `--minimized`, and elevated Windows logon startup via Scheduled Task (no UAC prompt at boot).
- Preview themes locally without a connected display and use the online gallery when available.

The interface is available in English (United States) and Portuguese (Brazil). It follows the Windows display language on first launch and remembers the language selected in **Display & system**.

### Theme files

- **`.otrcc`** is the recommended format for sharing a complete theme. It is a single portable file containing the theme and its background and mask media.
- **JSON** is available for direct editing and automation. Export creates a sibling `name.assets` folder and stores relative media paths in the JSON. Keep the JSON and its `.assets` folder together when sharing them. On import, Open-TRCC copies the media into the current user's `%LOCALAPPDATA%\Open-TRCC\ImportedThemes` folder.
- **Thermalright `.tr` / `.lzt`** files can be imported and exported. Open-TRCC `.tr` exports include the standard Thermalright payload and a private metadata extension that preserves Open-TRCC settings and media when the file is reimported into Open-TRCC. The original Thermalright application may ignore that extension; use `.otrcc` to share every Open-TRCC feature with other Open-TRCC users.

### Compatibility status

The only physical device used for validation so far is the **Frozen Warframe / Elite Vision 320 × 240** SPI/SCSI display. A catalog entry or successful USB detection does not by itself mean that a model's display transport has been physically validated.

| Device family | Status |
| --- | --- |
| Frozen Warframe / Elite Vision 320 × 240 | Physically validated on the available device |
| Other SPI/SCSI model codes | Cataloged; check the exact model and helper requirements |
| USB HID `0416:5302` | Transport implemented; physical validation is pending |
| Ultrawide USB HID `0418:5304` | Detection and monitor association are present; frame transport is experimental and not validated |
| Other Thermalright USB devices | May be detected or cataloged without a supported display transport |

Do not force an unverified device profile or send speculative frames to unknown hardware. If your display is not detected correctly, use local preview and open an issue with the cooler model, USB VID/PID, panel resolution, and an exported diagnostic report. Review diagnostic files and remove private information before attaching them.

### Install on Windows

1. Open the [latest release](https://github.com/ropcastr/Open-TRCC/releases/latest) and download `Open-TRCC-Setup-v1.1.0.exe`.
2. Run the installer. Open-TRCC requests administrator privileges so it can read direct CPU/motherboard sensors (`CPU °C`, `CPU W`, fan RPMs) and optionally register an elevated Windows logon Scheduled Task (no UAC prompt at boot).
3. Choose whether to add a desktop shortcut or start Open-TRCC with Windows.
4. Launch **Open-TRCC** from the Start menu.

The installer includes the .NET runtime required by the application, `USBLCD.exe` for legacy SPI/SCSI shared-memory displays, and `ffmpeg.exe` for video background import and trimming. Third-party license information is installed alongside the application in `THIRD-PARTY-NOTICES.md`. During uninstall, Windows offers to remove the user's themes, preferences, cache, and logs; choosing **No** keeps them for a later reinstall.

If `USBLCD.exe` is removed or blocked, clicking **Reconnect USB display** offers to try the integrated direct SCSI transport. Windows requests administrator permission only for that attempt.

### First use

1. Connect the cooler's USB cable and start Open-TRCC. If no supported display is connected, the editor still works in local preview mode.
2. Check the resolution badge above the preview. Choose **Auto (connected display)** or select a documented resolution manually.
3. In **Elements**, click an element to add it, then drag it on the display preview. Select it in the layer list to edit its details on the right.
4. Use the **Background**, **Themes**, and **Gallery** tabs to choose a starting point. Adjust display rotation and image rotation separately when the panel is mounted in portrait orientation.
5. Click **Save Theme** and choose `.otrcc` for one-file sharing, or choose JSON and keep its generated `.assets` folder beside it.

The preview is a design surface; it does not prove that a particular USB transport is compatible. Manual resolution selection is useful for offline design and preview.

### Build from source

Requirements:

- Windows 10 or 11, x64
- .NET 9 SDK
- Inno Setup 6 or 7 to build the installer
- `USBLCD.exe` and a static x64 `ffmpeg.exe` in `thirdparty/` to package the helper tools

```powershell
dotnet restore WatercoolerLcd.sln
dotnet build WatercoolerLcd.sln -c Release
```

Run `builder.bat` to publish a self-contained test build. Run `build_installer.bat` to create the Windows installer in `installer_output/`. The installer and local third-party binaries are intentionally excluded from Git; attach the installer to a GitHub Release.

### Project layout

- `src/WatercoolerLcd.App` — WPF interface and application lifecycle.
- `src/WatercoolerLcd.Core` — device profiles, detection, and display transports.
- `src/WatercoolerLcd.Renderer` — logical canvas, themes, rendering, and theme formats.
- `src/WatercoolerLcd.Telemetry` — system and hardware metrics.
- `tests/WatercoolerLcd.Core.Tests` — core and protocol tests.
- `REVERSE_ENGINEERING_SPEC.md` — protocol and format research notes (local development material).

The `docs/` folder contains local development handoff material and is intentionally excluded from Git. Public setup and compatibility information belongs in this README and the issue tracker.

### Contributing and support

When reporting a transport issue, include the cooler/display model, Windows version, expected and detected resolution, and a diagnostic export. Do not attach private logs or diagnostics without reviewing them. Contributions that add a device profile should state whether the result is based on static analysis, local preview, or physical hardware validation.

### License and trademarks

Open-TRCC is distributed under the [MIT License](LICENSE). Bundled third-party helper binaries and open-source dependencies are covered by their respective licenses documented in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). Thermalright and product names are trademarks of their respective owners. Open-TRCC is an independent community project and is not affiliated with or endorsed by Thermalright.

---

## Português (Brasil)

O Open-TRCC é um aplicativo open source para Windows que permite criar e gerenciar layouts para LCDs de watercoolers Thermalright e displays relacionados. O editor acompanha o perfil selecionado ou detectado, sem depender de um canvas fixo.

### Recursos

- Posicione elementos arrastando-os na prévia com guias magnéticas de alinhamento (centro do display e entre elementos), botões de alinhamento rápido, `Ctrl+C`/`Ctrl+V`, `Alt+Scroll` para girar ou editando pelo inspetor contextual.
- Adicione temperaturas e consumo (`CPU W` / `GPU W`), clock, memória, rotação de bomba e ventoinhas (`RPM`), gráficos ao vivo, relógio e texto livre — com mapeamento manual de GPU, bomba, fan da CPU e SSD.
- Personalize cores com seletor visual escuro integrado (HSV + extração automática das cores dominantes do fundo), miniaturas reais nos temas prontos e notificações não-bloqueantes.
- Use imagens, GIFs, vídeos (com barra de recorte visual FFmpeg) e animações Thermalright `.zt`.
- Troque de tema automaticamente por jogo ou aplicativo ativo e habilite alerta térmico visual (borda vermelha pulsante ao atingir a temperatura limite).
- Apague o display automaticamente ao bloquear o Windows (`Win+L`) ou quando o monitor desligar por inatividade, com reconexão automática após suspensão ou hot-plug USB.
- Blindagem automática contra sondagem SMART/SCSI no disco virtual do LCD (`USBLCD USB PRC System`), controle de fluxo (*backpressure*) em memória compartilhada e log forense USB (`usb_diagnostics.log`).
- Proteção de instância única, conexão imediata ao LCD ao iniciar `--minimized` na bandeja e inicialização com o Windows via Tarefa Agendada elevada (sem popup de UAC no boot).
- Edite temas em prévia local mesmo sem um display conectado e acesse a galeria online quando disponível.

A interface está disponível em português do Brasil e inglês dos Estados Unidos. Na primeira execução, ela segue o idioma do Windows e depois lembra o idioma escolhido em **Display e sistema**.

### Arquivos de tema

- **`.otrcc`** é o formato recomendado para compartilhar um tema completo. É um único arquivo portátil que contém o tema e as mídias de fundo e máscara.
- **JSON** está disponível para edição direta e automação. A exportação cria uma pasta irmã `nome.assets` e grava caminhos relativos para as mídias no JSON. Mantenha o JSON e sua pasta `.assets` juntos ao compartilhar. Na importação, o Open-TRCC copia as mídias para `%LOCALAPPDATA%\Open-TRCC\ImportedThemes` do usuário atual.
- **Arquivos Thermalright `.tr` / `.lzt`** podem ser importados e exportados. Os `.tr` exportados pelo Open-TRCC incluem o payload padrão Thermalright e uma extensão privada que preserva as configurações e mídias do Open-TRCC quando o arquivo é reimportado no Open-TRCC. O aplicativo original da Thermalright pode ignorar essa extensão; use `.otrcc` para compartilhar todos os recursos com outros usuários do Open-TRCC.

### Compatibilidade

O único dispositivo validado fisicamente até agora é o display SPI/SCSI **Frozen Warframe / Elite Vision 320 × 240**. Um modelo estar no catálogo ou ser detectado via USB não significa, por si só, que o transporte de vídeo foi validado fisicamente.

| Família de dispositivos | Estado |
| --- | --- |
| Frozen Warframe / Elite Vision 320 × 240 | Validado fisicamente no dispositivo disponível |
| Outros códigos de modelo SPI/SCSI | Catalogados; confira o modelo e os requisitos do auxiliar |
| USB HID `0416:5302` | Transporte implementado; validação física pendente |
| USB HID ultrawide `0418:5304` | Detecção e associação de monitor disponíveis; transporte de quadros experimental e não validado |
| Outros dispositivos USB Thermalright | Podem ser detectados ou catalogados sem transporte de display suportado |

Não force um perfil não verificado nem envie quadros especulativos a dispositivos desconhecidos. Se o display não for detectado corretamente, use a prévia local e abra uma issue informando o modelo do watercooler, VID/PID USB, resolução do painel e um relatório de diagnóstico exportado. Revise o diagnóstico e remova dados privados antes de anexá-lo.

### Instalação no Windows

1. Acesse a [release mais recente](https://github.com/ropcastr/Open-TRCC/releases/latest) e baixe `Open-TRCC-Setup-v1.1.0.exe`.
2. Execute o instalador. O Open-TRCC utiliza permissão de administrador para ler diretamente os sensores da CPU e placa-mãe (`CPU °C`, `CPU W`, `RPM`) e, se desejar, registrar a Tarefa Agendada de inicialização com o Windows sem popup de UAC no boot.
3. Escolha se deseja criar um atalho na área de trabalho e se quer iniciar o Open-TRCC com o Windows.
4. Abra o **Open-TRCC** pelo menu Iniciar.

O instalador inclui o runtime .NET necessário, o `USBLCD.exe` para displays SPI/SCSI legados com memória compartilhada e o `ffmpeg.exe` para importar e recortar vídeos. As licenças de terceiros ficam junto ao aplicativo em `THIRD-PARTY-NOTICES.md`. Ao desinstalar, o Windows pergunta se deve remover temas, preferências, cache e logs do usuário; escolher **Não** mantém esses arquivos para uma instalação futura.

Se o `USBLCD.exe` for removido ou bloqueado, ao clicar em **Reconectar Display USB** o aplicativo oferece tentar o transporte SCSI direto integrado. O Windows pede elevação de administrador somente nessa tentativa.

### Primeira utilização

1. Conecte o cabo USB do watercooler e abra o Open-TRCC. Se nenhum display compatível estiver conectado, o editor ainda funciona em prévia local.
2. Confira a resolução acima da prévia. Selecione **Auto (display conectado)** ou escolha manualmente uma resolução documentada.
3. Em **Elementos**, clique em um item para adicioná-lo e arraste-o na prévia do display. Selecione-o na lista de camadas para editar suas propriedades à direita.
4. Use as abas **Fundo**, **Temas** e **Galeria** para escolher uma base. Se o painel estiver montado em retrato, ajuste separadamente a rotação física do display e a rotação da imagem.
5. Clique em **Salvar Tema** e escolha `.otrcc` para compartilhar um único arquivo ou JSON mantendo junto a pasta `.assets` criada na exportação.

A prévia serve para criar o layout e não comprova a compatibilidade de um transporte USB. A seleção manual de resolução é útil para criar e visualizar temas offline.

### Compilar o projeto

Requisitos:

- Windows 10 ou 11, x64
- .NET 9 SDK
- Inno Setup 6 ou 7 para compilar o instalador
- `USBLCD.exe` e uma build estática x64 do `ffmpeg.exe` na pasta `thirdparty/` para incluir os auxiliares

```powershell
dotnet restore WatercoolerLcd.sln
dotnet build WatercoolerLcd.sln -c Release
```

Execute `builder.bat` para gerar uma build autocontida de teste. Execute `build_installer.bat` para criar o instalador do Windows em `installer_output/`. O instalador e os binários locais de terceiros são excluídos do Git; anexe o instalador a uma GitHub Release.

### Estrutura do projeto

- `src/WatercoolerLcd.App` — interface WPF e ciclo de vida do aplicativo.
- `src/WatercoolerLcd.Core` — perfis de dispositivos, detecção e transportes de display.
- `src/WatercoolerLcd.Renderer` — canvas lógico, temas, renderização e formatos de tema.
- `src/WatercoolerLcd.Telemetry` — métricas do sistema e do hardware.
- `tests/WatercoolerLcd.Core.Tests` — testes do núcleo e dos protocolos.
- `REVERSE_ENGINEERING_SPEC.md` — notas de pesquisa de protocolos e formatos (material local de desenvolvimento).

A pasta `docs/` contém material local de continuidade do desenvolvimento e é intencionalmente excluída do Git. Informações públicas de instalação e compatibilidade ficam neste README e no rastreador de issues.

### Contribuições e suporte

Ao relatar um problema de transporte, informe o modelo do watercooler/display, versão do Windows, resoluções esperada e detectada e um diagnóstico exportado. Não anexe logs ou diagnósticos privados sem revisá-los. Contribuições que adicionem perfis de dispositivos devem informar se o resultado veio de análise estática, prévia local ou validação física.

### Licença e marcas

O Open-TRCC é distribuído sob a [Licença MIT](LICENSE). Os binários auxiliares e dependências open source de terceiros seguem suas próprias licenças, descritas em [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). Thermalright e nomes de produtos são marcas registradas de seus respectivos proprietários. O Open-TRCC é um projeto comunitário independente, sem afiliação ou endosso da Thermalright.
