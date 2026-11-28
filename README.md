# OpenTRCC

Aplicação desktop para criar layouts e controlar displays LCD Thermalright. O objetivo do projeto é oferecer compatibilidade ampla entre famílias de dispositivos, com canvas adaptado ao perfil detectado e ferramentas completas de personalização.

> O catálogo de modelos não significa que todos os transportes já foram validados. Consulte [`docs/COMPATIBILITY_AND_UX_HANDOFF.md`](docs/COMPATIBILITY_AND_UX_HANDOFF.md) e [`REVERSE_ENGINEERING_SPEC.md`](REVERSE_ENGINEERING_SPEC.md) para distinguir implementação, evidência estática e validação em hardware.

## Requisitos de desenvolvimento

- Windows 10/11
- .NET 9 SDK
- Visual Studio 2022 ou outro editor compatível com WPF

## Compilar

```powershell
dotnet restore WatercoolerLcd.sln
dotnet build WatercoolerLcd.sln
```

O projeto não inclui o pacote original da Thermalright. A pasta `_backup_original/` é ignorada pelo Git e deve permanecer local. Quando disponíveis e necessários, os auxiliares locais `USBLCD.exe` (transporte legado SPI/SCSI) e `ffmpeg.exe` (operações de mídia) são copiados para a saída pelo projeto; sem eles, os recursos que dependem desses executáveis não estarão disponíveis. Não redistribua esses arquivos sem autorização/licença adequada.

## Estrutura

- `src/WatercoolerLcd.App`: interface WPF e aplicação desktop.
- `src/WatercoolerLcd.Core`: catálogo de dispositivos, drivers e transportes.
- `src/WatercoolerLcd.Renderer`: canvas, renderização, temas e formatos Thermalright.
- `src/WatercoolerLcd.Telemetry`: sensores e telemetria do sistema.
- `tests/WatercoolerLcd.Core.Tests`: testes do Core e dos protocolos.
- `docs/COMPATIBILITY_AND_UX_HANDOFF.md`: estado atual, decisões e continuidade do projeto.
- `REVERSE_ENGINEERING_SPEC.md`: evidências e especificação dos formatos/protocolos investigados.

## Segurança ao validar hardware

Não envie frames especulativos a um perfil desconhecido. Identificação do dispositivo, enquadramento do protocolo e confirmação física são etapas separadas; consulte a documentação antes de marcar um modelo como suportado.
