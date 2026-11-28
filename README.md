# Open-TRCC

<p align="center">
  <img src="src/WatercoolerLcd.App/Assets/app_logo.png" alt="Open-TRCC logo" width="112">
</p>

<p align="center">
  <strong>A modern Windows studio for Thermalright LCD displays.</strong><br>
  Design a screen, arrange live system information, preview it at the display's resolution, and send it to compatible hardware.
</p>

<p align="center">
  <a href="https://github.com/ropcastr/Open-TRCC/releases/latest">Download Open-TRCC 1.0</a>
  · <a href="https://github.com/ropcastr/Open-TRCC/issues">Report a problem</a>
</p>

![Open-TRCC Studio interface](assets/open-trcc-studio.png)

## What it does

Open-TRCC is an open-source desktop application for creating and managing layouts for LCDs found on Thermalright liquid coolers and related displays. Its editor adapts the logical canvas to the selected or detected display profile instead of assuming one fixed panel size.

- Arrange display elements by dragging them on the preview or editing their properties.
- Add CPU/GPU temperatures and usage, memory, pump/fan data, graphs, clocks, and custom text.
- Customize color, typography, size, rotation, position, background, and other widget settings.
- Work with images and video backgrounds, save and load themes, and use the online gallery when available.
- Preview themes locally without a connected display.
- Keep the display and image rotations in a saved theme.
- Minimize to the system tray and optionally start with Windows.

The interface is available in English (United States) and Portuguese (Brazil). It follows the Windows display language on first launch and remembers the language selected in **Display & system**. The application is designed to support multiple Thermalright display families; a catalog entry alone does not mean that a transport has been confirmed on hardware.

## Compatibility status

The only physical device used for validation so far is the **Frozen Warframe / Elite Vision 320 × 240** SPI/SCSI display. Other profiles and transports may be implemented or identified from protocol analysis, but still need validation with the corresponding hardware.

| Device family | Status |
| --- | --- |
| Frozen Warframe / Elite Vision 320 × 240 | Physically validated on the available device |
| Other SPI/SCSI model codes | Cataloged; verify the exact model and helper requirements |
| USB HID `0416:5302` | Transport implemented; physical validation is pending |
| Ultrawide USB HID `0418:5304` | Detection and monitor association are present; frame transport is not validated and must be treated as experimental |
| Other Thermalright USB devices | May be detected or cataloged without having a supported display transport |

Do not force an unverified device profile or send speculative frames to unknown hardware. If your display is not detected correctly, use local preview and open an issue with the model name, USB VID/PID, panel resolution, and an exported diagnostic report. Remove serial numbers and other private information before attaching diagnostic files.

## Install on Windows

1. Open the [latest release](https://github.com/ropcastr/Open-TRCC/releases/latest) and download `Open-TRCC-Setup-v1.0.0.exe`.
2. Run the installer. It installs Open-TRCC for the current Windows user and does not require an administrator account.
3. Choose whether to add a desktop shortcut or start Open-TRCC with Windows.
4. Launch **Open-TRCC** from the Start menu.

The installer includes the .NET runtime required by the application. During uninstall, Windows offers to remove the user's themes, preferences, cache, and logs; choosing **No** keeps them for a later reinstall.

### Thermalright helper files

Open-TRCC does not redistribute executables from Thermalright's original application. If the legacy shared-memory transport cannot find `USBLCD.exe`, reconnecting offers to try the integrated direct SCSI transport; Windows will ask for administrator permission only for that attempt. Video import and conversion may require `ffmpeg.exe`. These original helper files are not included in the source repository or installer.

The modern HID and ultrawide code paths do not make every cataloged model supported. Consult the compatibility table above and report hardware validation separately from detection or static protocol analysis.

## First use

1. Connect the cooler's USB cable and start Open-TRCC. If no supported display is connected, the editor still works in local preview mode.
2. Check the resolution badge above the preview. Set the canvas to **Auto (display connected)** or choose a documented resolution manually.
3. In **Elements**, click an element to add it, then drag it on the display preview. Select it in the layer list to edit its details on the right.
4. Use the **Background**, **Themes**, and **Gallery** tabs to choose a starting point. Adjust the display rotation and image rotation separately when the panel is mounted in portrait orientation.
5. Click **Save Theme** to save a reusable JSON theme, or use the theme export/import controls for compatible Thermalright formats.

The preview is a design surface and does not prove that a particular USB transport is compatible. When using Auto resolution, Open-TRCC follows the active detected profile; manual selection is useful for offline design and preview.

## Build from source

### Requirements

- Windows 10 or 11, x64
- .NET 9 SDK
- Inno Setup 6 or 7 to build the Windows installer

Clone the repository, then run:

```powershell
dotnet restore WatercoolerLcd.sln
dotnet build WatercoolerLcd.sln -c Release
```

To publish a self-contained test build, run `builder.bat`. To create the installer, run `build_installer.bat`. The installer is written to `installer_output/` and is intentionally ignored by Git; attach it to a GitHub Release instead of committing it to the source tree.

The project does not include the reverse-engineered original package, `USBLCD.exe`, or `ffmpeg.exe`. The local `_backup_original/` directory is ignored by Git. Build output and release artifacts are created locally and should be reviewed before distribution.

## Project layout

- `src/WatercoolerLcd.App` — WPF desktop interface and application lifecycle.
- `src/WatercoolerLcd.Core` — device profiles, detection, and display transports.
- `src/WatercoolerLcd.Renderer` — logical canvas, themes, image rendering, and Thermalright formats.
- `src/WatercoolerLcd.Telemetry` — system and hardware metrics.
- `tests/WatercoolerLcd.Core.Tests` — protocol and core tests.
- `REVERSE_ENGINEERING_SPEC.md` — protocol and format research notes.

The `docs/` folder contains local development handoff material and is intentionally excluded from Git. Community-facing setup and compatibility information belongs in this README and the issue tracker.

## Contributing and support

Please include the cooler/display model, Windows version, expected and detected resolution, and a diagnostic export when reporting a transport problem. Do not include private logs or diagnostic data without reviewing them first. Contributions that add a device profile should state whether the result is based on static analysis, emulator/local preview, or physical hardware validation.

## License and trademarks

Open-TRCC is distributed under the [MIT License](LICENSE). Thermalright and product names are trademarks of their respective owners. Open-TRCC is an independent community project and is not affiliated with or endorsed by Thermalright.

---

## Português

O Open-TRCC é um estúdio para Windows para criar e gerenciar layouts para displays LCD de watercoolers e outros dispositivos Thermalright. O canvas segue a resolução selecionada ou detectada e permite posicionar elementos arrastando na prévia. Temas podem ser salvos e carregados, e as rotações do display e da imagem são independentes.

Baixe o instalador na página de [releases](https://github.com/ropcastr/Open-TRCC/releases/latest). A interface está disponível em português do Brasil e inglês dos Estados Unidos; por padrão, segue o idioma do Windows e salva a escolha feita em **Display e sistema**. A única unidade validada fisicamente até agora é o **Frozen Warframe / Elite Vision 320 × 240**. O HID `0416:5302` ainda aguarda validação em hardware e o ultrawide `0418:5304` deve ser considerado experimental. Não confunda um modelo catalogado ou detectado com transporte validado.

O instalador não redistribui executáveis do aplicativo original da Thermalright. Se o transporte legado não encontrar `USBLCD.exe`, ao reconectar o display a aplicação oferece tentar o transporte SCSI direto integrado; o Windows solicitará elevação apenas para essa tentativa. Recursos de vídeo podem precisar de `ffmpeg.exe`. Esses auxiliares não acompanham o instalador.
