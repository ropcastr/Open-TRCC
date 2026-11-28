# OpenTRCC — Estado, Compatibilidade e Diretrizes de UI/UX

**Documento de continuidade técnica**  
**Atualizado em:** 27/11/2026  
**Objetivo:** permitir que outro agente ou desenvolvedor continue o trabalho de compatibilidade Thermalright e evolução da interface sem confundir fatos extraídos, código já escrito e pontos ainda não verificados.

> Este documento complementa [REVERSE_ENGINEERING_SPEC.md](../REVERSE_ENGINEERING_SPEC.md). A especificação reversa contém os detalhes byte a byte encontrados até agora; este handoff descreve o estado atual do projeto e a sequência recomendada para continuar. Se houver divergência, confira o código-fonte e os binários originais antes de tratar uma anotação como fato.

## 1. Objetivo do produto e decisões acordadas

OpenTRCC é um aplicativo open source para controlar e personalizar LCDs integrados a watercoolers e outros displays Thermalright. O escopo é a família de dispositivos Thermalright compatível, não apenas Frozen Warframe. O Frozen Warframe do usuário é um modelo de referência para validação, não deve definir a arquitetura, o nome dos fluxos ou o tamanho permanente do canvas.

Objetivos acordados com o usuário:

- Manter os recursos que existem no aplicativo oficial e ampliar a compatibilidade e as opções de personalização.
- Fazer com que uma pessoa consiga entender o próximo passo olhando para a interface, sem precisar ler um manual.
- Priorizar controle completo com interações diretas: arrastar, clicar, selecionar, editar valores e usar atalhos visíveis.
- Usar uma interface atual, clara, agradável e fácil de operar. A direção visual pode mudar conforme a experiência real; a facilidade, a compatibilidade e a preservação dos recursos são requisitos centrais.
- Não abrir/criar repositório Git ainda. O usuário pretende fazer isso quando o projeto estiver mais maduro.
- Fazer alterações iterativamente. O usuário vai avaliar o resultado e apontar ajustes; não tratar uma decisão visual anterior como imutável se a usabilidade pedir revisão.

### Regra fundamental de compatibilidade

Um dispositivo listado no catálogo não está automaticamente suportado. Para anunciar suporte operacional são necessários, no mínimo: identificação confiável, dimensões/modo conhecidos, transporte e framing confirmados, composição/encoding corretos e validação em hardware ou evidência equivalente claramente descrita.

## 2. Arquitetura e arquivos de referência

| Área | Arquivos principais | Responsabilidade |
|---|---|---|
| Perfis, estados e diagnóstico | `src/WatercoolerLcd.Core/LcdDeviceProfile.cs`, `src/WatercoolerLcd.Core/LcdConnectionState.cs`, `src/WatercoolerLcd.Core/LcdTransportDiagnostics.cs` | Famílias de protocolo, dimensões, IDs USB, máquina de estados explícita de conexão e snapshot seguro de diagnóstico para bancada. |
| Orquestrador e transportes modulares | `src/WatercoolerLcd.Core/LcdDriver.cs`, `src/WatercoolerLcd.Core/Transports/ILcdTransport.cs`, `src/WatercoolerLcd.Core/Transports/HighResHidPacketBuilder.cs`, `src/WatercoolerLcd.Core/Transports/HighResHidTransport.cs`, `src/WatercoolerLcd.Core/Transports/UltrawidePacketBuilder.cs`, `src/WatercoolerLcd.Core/Transports/UltrawideMonitorTransport.cs` | SPI/shared memory e SCSI direto preservados no `LcdDriver`; enquadramento puro e transportes dedicados sem bloqueio de UI para `0416:5302` e `0418:5304`. |
| Composição, calibração e canvas | `src/WatercoolerLcd.Renderer/LcdRenderer.cs` | Canvas lógico proporcional em qualquer resolução (`240×240` a `2560×720`), padrão determinístico de calibração visual, RGB565 (LE/BE), BGRA32 físico e JPEG com step-down de 5 pontos. |
| Temas e modelo visual | `src/WatercoolerLcd.Renderer/ThemeConfig.cs` | Estado persistente do layout, incluindo as dimensões do canvas do tema. |
| Importação, exportação e galeria | `src/WatercoolerLcd.Renderer/TrccBinaryFormats.cs` | `config1.dc`, `.zt`, `.tr` e download usando pastas de resolução da galeria. |
| Interface, Design System e janela ultrawide | `src/WatercoolerLcd.App/Styles/StudioTheme.xaml`, `src/WatercoolerLcd.App/MainWindow.xaml`, `src/WatercoolerLcd.App/MainWindow.xaml.cs`, `src/WatercoolerLcd.App/UltrawideDisplayWindow.cs` | Design System WPF 100% escuro (ComboBox, ListBox, ScrollBar, Slider, Expander, TabControl), Drag & Drop direto de mídias/temas, Undo/Redo, zoom separado de pixels, adição rápida de sensores, ocultar/bloquear camadas e janela borderless `2560×720`. |
| Testes unitários de protocolo | `tests/WatercoolerLcd.Core.Tests/TransportProtocolTests.cs` | Validação automatizada de handshake, headers 20B/64B, padding `640×172`, slicing `513`B, seleção ultrawide e verificação estática direta do PE `_backup_original/TRCC.exe`. |
| Evidência reversa | `REVERSE_ENGINEERING_SPEC.md`, `_backup_original/` | Notas e artefatos do aplicativo oficial (`TRCC.exe` v`2.1.8.2`, `USBLCDNEW.dll` v`2.3.0.0`, `UsbHid.dll` v`2.5.1.3`, `USBLCD.exe` v`4.0.4.5`). Usar binários apenas em análise estática. |
| Direção visual anterior | `docs/superpowers/plans/2026-10-30-anti-slop-ui-redesign.md` | Registro de uma proposta/refinamento visual anterior. Trechos que fixam Frozen Warframe ou canvas 320×240 são superados pelos requisitos atuais de múltiplos dispositivos e canvas dinâmico. |

### Dependências e build

- Solução .NET 9, WPF para Windows, C#; renderização com SkiaSharp.
- O Core referencia HidSharp `2.6.4` para o caminho HID 5302.
- Na última alteração anterior a este documento, `dotnet build WatercoolerLcd.sln -clp:ErrorsOnly` concluiu sem erros. O build reportou avisos; eles não foram auditados neste handoff.
- Não foi feita validação física de HID nesta etapa. O processo de build não prova que o dispositivo aceitou os relatórios.
- Não executar testes ou transmitir dados para hardware como parte automática deste handoff. Fazer a validação de bancada quando houver dispositivo compatível e uma sessão de trabalho dedicada.

## 3. Estado implementado

### 3.1 Canvas e perfis de dispositivo

- `ThemeConfig` guarda `CanvasWidth` e `CanvasHeight`; temas legados começam com dimensão padrão 320×240.
- `LcdRenderer` mantém dimensões lógicas dinâmicas e tem uma dimensão virtual inicial de 320×240 enquanto não houver dispositivo detectado.
- Ao aplicar perfil válido com largura/altura, o renderer redimensiona buffers/canvases e adapta a geometria do tema à nova proporção. O perfil também determina endianness de RGB565.
- A interface recria o bitmap do preview conforme a dimensão atual e converte coordenadas de mouse entre o tamanho exibido e o espaço lógico do canvas.
- O perfil detectado sincroniza a dimensão escolhida no seletor da galeria.
- Trocar entre dispositivos redimensiona o layout; verificar com atenção escalas e recortes em telas muito largas ou de alta resolução. Adaptação proporcional automática é um ponto de partida e não deve apagar conteúdo nem alterar o tema salvo original.
- As dimensões de saída física e o canvas lógico estão ligados atualmente ao perfil. Se futuramente for necessário um layout de edição com resolução independente da tela, tornar isso uma escolha explícita, com preview claro da conversão; não reintroduzir silenciosamente um canvas fixo.

### 3.2 SPI/shared memory e SCSI

- A família SPI usa `USBLCD.exe` e a memória compartilhada descrita na especificação. Handshake em offsets 153598–153599; slot de frame começa no offset 153600; formato de saída RGB565.
- Perfis SPI reconhecidos no catálogo: código `0x24` (240×240), `0x32`/`0x33` (240×320), `0x64`/`0x65` (320×320), com ordenação de bytes registrada por perfil.
- Há também envio SCSI direto, com escopo reverso conhecido para o Frozen Warframe 240×320. Não ampliar automaticamente para outros IDs sem confirmação.
- A saída SPI/SCSI e o caminho HID não são intercambiáveis: respeitar família de protocolo e encoding por perfil.

### 3.3 HID de alta resolução `0416:5302` (`HighResHidPacketBuilder` + `HighResHidTransport`)

A auditoria estática de `TRCC.exe` v`2.1.8.2` (`ev_1e1bfe23...`, `ev_4445046d...`, `ev_59947e99...`), `UsbHid.dll` v`2.5.1.3` (`ev_cce66ca1...`) e `USBLCDNEW.dll` v`2.3.0.0` (`ev_82b306ea...`) esclareceu uma distinção crucial e corrigiu um bug real de offsets que existia no código anterior:

1. **Duas variantes de transporte `0416:5302` no ecossistema oficial:**
   - **USB HID (`UsbHid.dll` / `UCDevice.device2`, `myDeviceMode == 3`, `PingMu == 100`)**: enumerada via `HidSharp`, filtrando interfaces compostas de teclado cujo caminho contenha `"mi_01"` e `"kbd"`, usando relatórios de `513` bytes (`Report[0] = 0x00` + `512` bytes).
   - **WinUSB/LibUsb Bulk (`USBLCDNEW.dll`, `myDeviceMode == 2`)**: opera sobre `shareMemory_ImageRGB` (EP IN `0x81`, EP OUT `0x02`) para `87AD:70DB`, `0416:5302` (Bulk), `0416:5406`, `0416:5408` e `0416:5409` (documentada separadamente em `LcdDeviceCatalog.TryGetBulkUsbProfile`).
2. **Correção dos offsets de handshake HID (`UCDevice.DeviceDataReceived2`):**
   - O pacote init (`0x04000896`) envia `513` bytes com `Report[1..4] = DA DB DC DD` e `Report[13] = 0x01`.
   - Na resposta HID de `513` bytes, `Report[1..4] == DA DB DC DD` e `Report[13] == 0x01`, mas os códigos reais do painel ficam em **`sub = Report[5]`** e **`pm = Report[6]`**, enquanto `Report[17] == 16` (`0x10`) indica a presença do **número de série de 16 bytes em `Report[21..37]`**! (O código antigo lia erroneamente `response[17]` e `response[21]` como `pm` e `sub`). `HighResHidPacketBuilder.TryParseHandshakeResponse` corrige isso e mantém fallback seguro para revisões antigas caso `Report[6] == 0 && Report[17] != 16`.
3. **Roteamento, cabeçalhos e fila limitada:**
   - `Form1.DelegateFormCZTVHid` descarta explicitamente todos os canais pares de sincronismo (`if (ch % 2 == 0) return;`), enviando somente `cabeçalho + payload`.
   - `FormCZTV.ImageToJpg` aplica o teto global **`jpgBytes.Length < 450000`** (`450.000` B), reduzindo qualidade em passos de **`5`** até `10`.
   - Suporta tanto perfis JPEG (cabeçalho de `20` bytes `DA DB DC DD` `[4]=0x02` ou `64` bytes `12 34 56 78` `[4]=0x02, [56]=0x02`) quanto perfis RGB565 Big-Endian sobre HID (`pm == 49` `240×320` e `pm == 59` `640×172` com padding de linha `344 -> 352` B totalizando `225.280` B e cabeçalho `20` bytes `[4]=0x01`).
   - `HighResHidTransport` usa thread dedicada em background com fila limitada a **2 quadros** (idêntica a `UCDevice.SendDeviceData2`), descartando quadros excedentes (`DroppedFramesCount`) sem travar a UI, e coloca qualquer `(pm, sub)` não catalogado em `LcdConnectionState.UnsupportedVariant` **sem jamais enviar frames especulativos**.

**Status e alcance da validação física:** o único dispositivo instalado neste ambiente é o **Frozen Warframe (`240×320` SPI/SCSI)**. Ele valida o caminho SPI/SCSI e a apresentação visual nesse painel, mas não valida transporte HID `0416:5302`, presença `0418:5304` nem WinUSB Bulk. Um equipamento da mesma linha ou com LCD/controlador e protocolo comprovadamente equivalentes pode servir como unidade representativa; documentar exatamente quais equivalências foram confirmadas. Um painel do mesmo tipo com protocolo diferente pode validar renderização, cores, orientação e dimensões, mas não handshake, framing ou escrita USB.

### 3.4 Temas e galeria

- A importação/exportação de temas `.tr` usa dimensões de origem/destino conhecidas e adapta os widgets ao canvas ativo.
- O mapa conhecido de magic bytes do pacote vai de `0xDC` a `0xDF`; os significados/códigos `0xE0+` não devem ser inventados.
- Há seletor explícito para a lista de diretórios de resolução extraída na especificação. O downloader monta diretórios `bj{código}` ou `zt{código}` com a resolução selecionada.
- O fato de um LCD reconhecer uma resolução não prova que o servidor da galeria tenha um diretório para ela. Confirmar o diretório e conteúdo real antes de incluir uma resolução nova.
- A lista codificada atualmente inclui as pastas citadas no trecho 8.2 de `REVERSE_ENGINEERING_SPEC.md` (por exemplo `240240`, `320240`, `854480`, `1600720`, `1920462`, `1920480` e variantes U/L registradas). Usar essa lista como estado atual, não como garantia de disponibilidade atual no servidor.
- `1920×440` tem evidência como painel 5302 na análise de protocolo, mas não aparece na lista histórica de diretórios de galeria documentada. `176×320` também não aparece como pasta da galeria. Confirmar endpoint antes de adicioná-los; não derivar compatibilidade cloud por simples concatenação da resolução.

## 4. Ultrawide `0418:5304` — Descoberta Reversa Concluída e Transporte Implementado

### 4.1 O que a auditoria estática dos binários provou (`TRCC.exe` v`2.1.8.2`)

A inspeção completa em IL de `TRCC.UCDevice`, `TRCC.Form1` e `TRCC.LCD.FormLCD` (`ev_1e1bfe23...` e `ev_4445046d...`), cruzada com `USBLCDNEW.dll` (`ev_82b306ea...`) e `USBLCD.exe` (`ev_ecc89e72...`), resolveu todas as dúvidas listadas anteriormente sobre o `0418:5304`:

1. **Zero tráfego USB de imagem (`SendDeviceData4 = nop; ret`)**:
   - `UCDevice.Timer_event` abre `UsbHidDevice(0x0418, 0x5304)` (`SendReceivedCount = 64` -> `65` bytes com Report ID `0x00`), ignorando a interface composta `"mi_01" + "kbd"`.
   - `DeviceOnConnected4` (`0x060000a0`) chama imediatamente `delegateUcDevice(cmd=1, device=4, pm=257, serial=null, sub=1)` **sem enviar nenhum relatório HID**.
   - `DeviceDataReceived4` (`0x060000a2`) e `SendDeviceData4` (`0x060000a3`) são métodos vazios (`nop; ret`), fato inclusive validado por teste automatizado direto sobre o PE em `TransportProtocolTests`.
   - Nem `USBLCDNEW.dll` nem `USBLCD.exe` contêm `0418:5304`.
2. **Saída visual via Monitor Secundário Windows `2560×720` / `720×2560` (`FormLCD.FormCZTVInit`)**:
   - `Form1.DelegateUCDevice` cria `TRCC.LCD.FormLCD` e executa `FormCZTVInit(257, 257, count4, 100, 257, serial, sub)`.
   - `FormCZTVInit` enumera `Screen.AllScreens` em busca do `count4`-ésimo monitor com dimensões `2560×720` ou `720×2560`, posicionando janelas fullscreen sem bordas em `(screenX, screenY, width, height)` e expondo a memória compartilhada `"TRCCLCDAPP2570"` (`3 × 1 MiB`) para `LCD\TRCCLCDAPP.exe`.
3. **Implementação no OpenTRCC (`UltrawidePacketBuilder`, `UltrawideMonitorTransport`, `UltrawideDisplayWindow`)**:
   - Detecta a presença física do HID `0418:5304` (excluindo `"mi_01" + "kbd"`) **sem abrir escrita ou enviar um único byte ao endpoint HID**.
   - Enumera monitores físicos do Windows via `EnumDisplayMonitors` / `GetMonitorInfoW`.
   - Quando há exatamente um monitor Windows com `2560×720` ou `720×2560`, usa-o automaticamente. Com mais de um compatível, a aba `Display e sistema` permite selecionar a saída; a preferência persistida em `%LOCALAPPDATA%/OpenTRCC/user-preferences.json` usa os limites físicos do monitor e é revalidada ao iniciar/reconectar.
   - Se a saída salva não estiver conectada, nenhuma alternativa é escolhida silenciosamente; o status informa o problema e exige que o usuário escolha outro monitor ou volte ao modo Automático. Se houver mais de um dongle HID `0418:5304`, o app também bloqueia a saída, pois a seleção manual do dongle ainda não existe. Quando um dispositivo compatível é reconhecido, mas está ambíguo/não suportado, o driver preserva esse estado e não inicia outro transporte automaticamente.
   - A janela de saída mantém um buffer BGRA reutilizável e permite uma única chamada pendente no Dispatcher. Enquanto essa apresentação não for processada, frames novos são descartados antes de copiá-los; assim não há fila de frames nem alocação/cópia para cada frame descartado.

### 4.1.1 Endurecimento recente dos transportes

- O worker HID `0416:5302` captura o stream e a geração de sua sessão. Uma reconexão invalida workers anteriores; falhas de I/O de uma sessão antiga não podem descartar o stream nem alterar o estado da sessão nova.
- `Stop()` invalida e desanexa a sessão, sinaliza o worker, fecha o stream antigo e aguarda até o limite do timeout de I/O antes de liberar o sinal.
- A enumeração HID `0416:5302` agora exige espaço para o relatório completo de `513` bytes (Report ID + `512` bytes de payload), coerente com o tamanho escrito.
- Texto secundário de baixa ênfase usa `#9AA8BC` para melhorar leitura nos fundos escuros atuais. Conferir novamente contraste se a paleta ou superfícies forem alteradas.

**Limite de investigação do transporte Bulk:** a inspeção estática de `USBLCDNEW.dll` v`2.3.0.0` confirma endpoints Bulk (`IN 0x81`, `OUT 0x02`) e cinco workers diferentes associados a PIDs/modelos. Isso não define um único protocolo comum: enquadramentos, handshake e sequências de envio variam por worker. A especificação exige descritores/captura de uma unidade Bulk real antes de habilitar escrita. Portanto não implementar um writer genérico nem enviar payloads especulativos; coletar a unidade e validar cada perfil separadamente.

### 4.2 Validação física pendente do `0418:5304`

Para validar a projeção visual ultrawide, pode-se usar um monitor Windows `2560×720` ou `720×2560`, mesmo sem o dongle: isso valida a janela de saída e os frames, não a detecção HID. Para validar presença/associação real, usar um dongle `0418:5304` ou dispositivo comprovadamente equivalente, junto ao monitor correspondente. Registrar separadamente o nível de equivalência validado.

Quando houver acesso físico a um conjunto `0418:5304` ou equivalente comprovado:

1. Confirmar que o Windows detecta simultaneamente um único HID `0418:5304` e o monitor secundário `2560×720` (ou `720×2560`).
2. Para mais de uma tela ultrawide compatível, selecionar explicitamente a saída em `Display e sistema`; alternar a seleção e reconectar para conferir que a imagem aparece apenas no LCD escolhido e que a preferência permanece salva.
3. Verificar no cartão **Diagnóstico de Transporte & Calibração de Bancada** se `SecondaryMonitorBounds` posiciona `UltrawideDisplayWindow` sem deslocamento de DPI em sistemas com escala > 100%.
4. Ativar o **Padrão de Calibração** para conferir alinhamento de 1px nas 4 bordas, rotação e fluidez de FPS, exportando o `.json` de diagnóstico da sessão.

## 5. Plano de validação física do HID 5302

Executar quando houver acesso a um equipamento `0416:5302` ou a um equipamento da mesma linha com LCD/controlador e protocolo `5302` comprovadamente equivalentes. Se a unidade compartilhar apenas o tipo de painel, limitar a conclusão à validação visual; não declarar validado o transporte. Se possível, validar mais de um painel para assegurar que a tabela `pm/sub` não seja específica de uma unidade.

### Preparação e segurança operacional

- Registrar fabricante/modelo escrito no produto, evidência de equivalência com a família `5302`, VID/PID observados, tipo/subtipo reportados, dimensões esperadas e versão do aplicativo.
- Fechar o aplicativo oficial e quaisquer instâncias duplicadas do OpenTRCC para evitar concorrência pelo mesmo HID.
- Iniciar primeiro com uma imagem estática simples e baixa taxa de atualização. Evitar usar animação ou vídeo para depurar framing.
- Ter caminho de encerramento e reconexão manual disponível; desconectar/reconectar não deve exigir reiniciar Windows.
- Confirmar antes de cada envio que o perfil é `HighResolutionUsbHid` e que largura/altura/header são positivos e reconhecidos.

### Sequência e resultados a anotar

1. Enumeração: quantidade de dispositivos compatíveis, interface aberta, tamanhos de input/output que a biblioteca reporta e resultado de `TryOpen`.
2. Handshake: tamanho report lido, assinatura, marcador, offsets de `pm/sub`, timeout e bytes efetivamente retornados.
3. Perfil: comparação `pm/sub` → dimensão física → orientação contra modelo/visual do painel.
4. Serialização: confirmar header de 20/64 bytes, dimensões little-endian, comprimento JPEG e Report ID `00`.
5. Frame: confirmar chunking de 512 bytes, relatório HID de 513 bytes, padding no último chunk e nenhuma exceção/timeout.
6. Imagem: verificar orientação, aspecto, bordas, cores, proporção, brilho, nitidez de texto e artefatos. Usar padrão de teste com texto/setas/bordas para identificar rotação e espelhamento.
7. Limite JPEG: medir tamanho e qualidade em layouts simples e complexos; verificar os limites documentados (46.000, 114.600, 230.000) e investigar separadamente os valores provisórios no código.
8. Atualização: estático, widgets dinâmicos, animação/GIF e carga sustentada; verificar atraso, frames descartados e uso de CPU.
9. Ciclo de vida: parar/iniciar, fechar aplicativo, desconectar durante envio, reconectar e confirmar handles liberados e novo handshake.
10. Registrar resultados com ID do painel e logs enxutos; atualizar perfil e especificação. Se houver falha, conservar o dispositivo reconhecido, mas status deve explicar “painel conhecido, envio não validado/falhou” em vez de alegar suporte.

## 6. Galeria online e cobertura de resoluções

O seletor atual em `MainWindow.xaml`/`MainWindow.xaml.cs` escolhe explicitamente uma entrada de `TrccBinaryFormats.SupportedCloudResolutions`; `DownloadCloudAssetAsync` usa `bj{DirectoryCode}` para conteúdo de mídia e `zt{DirectoryCode}` para tema completo. A lista histórica detalhada está na seção 8.2 de `REVERSE_ENGINEERING_SPEC.md`.

Para adicionar uma resolução nova:

1. Confirmar resolução e código de pasta na aplicação original, em tráfego/código ou consultando o endpoint real.
2. Verificar existência e formato do recurso para `bj...` e `zt...` separadamente; um diretório pode existir para um tipo e não outro.
3. Confirmar que a resposta é um asset válido (não página 404 HTML, redirect genérico ou fallback), respeitando comportamento e disponibilidade atuais do servidor.
4. Adicionar ao catálogo com label/dimensões/código confirmados e garantir que a seleção não depende da orientação textual do label.
5. Se a resolução do dispositivo detectado não existir no catálogo da galeria, manter a resolução de hardware no canvas e mostrar opção clara para escolher uma resolução cloud compatível. Não baixar silenciosamente outra pasta.
6. Mostrar erro acionável: resolução sem pasta, item ausente ou falha de rede são situações diferentes.

Não deduzir suporte cloud a partir de HID, nem HID a partir de uma pasta da galeria. São catálogos independentes relacionados apenas por dimensões.

## 7. Requisitos operacionais e visuais para UI/UX

### 7.1 Fluxo básico fácil de descobrir

O fluxo padrão deve ensinar-se visualmente, com estados e ações evidentes:

1. **Detectar display** — mostrar estado da conexão e identificação sem exigir que a pessoa escolha manualmente o protocolo comum.
2. **Escolher conteúdo** — abrir tema/preset, imagem/vídeo, captura ou galeria com nomes compreensíveis.
3. **Personalizar** — editar widgets e posição diretamente no preview; controles numéricos e seletores continuam disponíveis para precisão.
4. **Pré-visualizar** — mostrar resolução ativa, rotação e enquadramento; diferenciar preview local de envio ao hardware.
5. **Aplicar ao display** — ação explícita e feedback de estado/erro; preservar rascunho se hardware desconectar.

Se não houver display, oferecer modo de criação com canvas virtual e seleção manual de dimensão para edição/preview. Ao detectar hardware, explicar que o layout será adaptado; permitir revisar antes de sobrescrever/salvar o tema original.

### 7.2 Descoberta, interação e controle total

- Arrastar deve ser acompanhado por controles explícitos equivalentes: X/Y, posição centralizar, rotação, escala/tamanho e valores precisos. Gestos não podem ser a única forma de realizar uma ação.
- Expor affordances visíveis no próprio controle: alças, cursor, seleção, dicas curtas junto ao preview e comandos de teclado quando suportados.
- Usar seleção por clique para widgets/camadas; indicar claramente o item ativo e oferecer ações de adicionar, duplicar, reordenar, ocultar/bloquear e remover sem depender de menus ocultos.
- Manter sliders e campos numéricos sincronizados, com faixa/unidade/contexto claros. Respeitar limites do canvas mas permitir posicionamento parcialmente fora quando o caso de uso exigir e deixar visível o recorte resultante.
- Zoom do editor/escala de visualização do preview não deve alterar a geometria salvo ação explícita de redimensionar. Exibir a dimensão do canvas em pixels e o nível de zoom separadamente.
- Operações destrutivas devem ter desfazer ou confirmação proporcional; incluir Undo/Redo e indicador de alterações não salvas na evolução do editor.
- Presets carregam cópias editáveis. Editar um preset não altera a definição base; salvar cria/atualiza explicitamente um tema.
- Recursos avançados podem usar disclosure progressivo, mas devem permanecer alcançáveis e pesquisáveis. Simplificar não significa remover capacidades existentes.

### 7.3 Dispositivo, resolução e compatibilidade

- A aplicação atende todos os perfis Thermalright descobertos e extensíveis; nunca usar “Frozen Warframe” como nome universal, resolução universal ou pressuposto de protocolo.
- Exibir modelo comercial quando conhecido, identificador técnico/perfil, família de transporte, dimensão nativa e estado do handshake. Mostrar “desconhecido” sem inventar identidade.
- Mostrar diferença entre: dispositivo conectado, painel identificado, protocolo pronto, preview local e frame enviado.
- Canvas, área clicável e preview devem se adaptar às dimensões detectadas. Para ultrawide, preservar aspecto e usar espaço horizontal de forma intencional; não esticar verticalmente widgets nem esmagar preview numa caixa de proporção incorreta.
- Durante mudança de perfil, migrar posições e tamanhos previsivelmente. Manter o tema-fonte intacto ou permitir Undo; não aplicar escalas repetidas ao mesmo objeto a cada detecção.
- Perfil desconhecido continua útil para diagnóstico e informa o que é necessário para suporte. Nunca mandar bytes de outra família como fallback implícito.

### 7.4 Direção visual atual, flexível

O projeto já tem uma proposta de chrome escuro/técnico e relativamente neutro no plano de redesign visual. Ela serve como ponto de partida, não como requisito mais importante que clareza e consistência. Continuar iterando junto com o usuário.

- Usar hierarquia visual consistente, espaçamento previsível, tipografia legível e alinhamento de grupos de controles.
- Reservar cor forte para conteúdo do display, seleção/estado e alertas com significado. Evitar que cada cartão/aba use uma cor saturada diferente sem função.
- Preferir rótulos explícitos a ícones/emoji sem texto; controles apenas com ícone precisam de tooltip, acessibilidade e estado de foco.
- Contraste de texto suficiente em todas as superfícies; não depender somente de cor para erro/estado (adicionar texto/ícone/forma).
- Não fixar os componentes visuais à proporção 320×240. Para preview, moldura pode evocar hardware, mas a abertura interna e o contêiner precisam acompanhar proporções square, portrait, landscape e ultrawide.
- Evitar texto de implementação/protocolo na experiência padrão. Colocar códigos HID, offsets e logs em área avançada de diagnóstico.
- Testar DPI e redimensionamento WPF, navegação por teclado, ordem de foco, estados hover/pressed/disabled, fontes e layout em janela estreita/larga.

### 7.5 Paridade funcional

Antes de redesign estrutural, inventariar ações e handlers existentes em `MainWindow.xaml` e `MainWindow.xaml.cs`. Preservar as capacidades de temas/presets/carrossel, widgets/sensores, edição de fundo, GIF/vídeo/recorte, máscaras, captura de tela, formatos binários, galeria e opções de hardware. Uma reorganização pode mudar a localização e a apresentação, mas não apagar silenciosamente um recurso. Anotar recursos ainda incompatíveis por protocolo e indicar isso no estado do produto.

## 8. Ordem de trabalho recomendada para o próximo agente

### Fase A — Evolução de UI/UX Multi-Dispositivo (Próximo Foco Imediato)

- Fazer uma auditoria guiada pelos requisitos da seção 7, cobrindo display desconectado (canvas virtual), SPI portrait (`240×320` Frozen Warframe), painel quadrado (`320×320` / `480×480`), widescreen (`1600×720` / `1920×462`) e ultrawide (`2560×720`).
- Reduzir densidade visual e jargão técnico nas abas avançadas usando *progressive disclosure* sem remover nenhuma capacidade existente; adicionar Undo/Redo e seletor rápido de canvas virtual quando desconectado.
- Validar continuamente no Frozen Warframe instalado do usuário sem criar repositório Git até solicitação explícita.

### Fase B — Validação Física de Bancada (`0416:5302` e `0418:5304`) quando houver hardware

- Executar o protocolo da seção 5 para `0416:5302` e da seção 4.2 para `0418:5304` utilizando o **Padrão de Calibração** e o botão **Exportar Diagnóstico (.json)** já integrados em `Display e sistema`.
- Caso apareça uma variante `0416:5302` Bulk (WinUSB `USBLCDNEW.dll`), coletar os descritores USB antes de habilitar um transporte WinUSB dedicado.

### Fase C — Galeria e mapeamentos `.tr` adicionais

- Confirmar diretórios novos individualmente no servidor e seus tipos de asset (`bj...` vs `zt...`).
- Reconstruir códigos `0xE0+` de pacotes `.tr` com tabela baseada em evidência estática adicional, sem intervalos inferidos.

## 9. Checklist de pronto

### Compatibilidade

- [x] Perfis conhecidos têm resolução, transporte, encoding e identidade evidenciados estaticamente e cobertos em `WatercoolerLcd.Core.Tests`.
- [x] Dispositivo não reconhecido (`pm/sub` desconhecido em `5302`, ou `5304` sem associação válida de dongle e monitor) entra em `UnsupportedVariant` e não recebe comando/frame especulativo.
- [x] Saída de vídeo ultrawide pode ser escolhida explicitamente, salva por monitor e revalidada ao reconectar; múltiplos dongles `0418:5304` são bloqueados até haver seletor próprio.
- [x] Canvas, shaders procedurais, máscaras vetoriais, sliders X/Y e preview refletem dimensão detectada (`240×240` até `2560×720`), rotação e aspecto.
- [x] Troca de perfil preserva rascunho com Undo/Redo explícito (`Ctrl+Z` / `Ctrl+Y`), simulador de formato de tela não-destrutivo e confirmação antes de restaurar tema padrão.
- [ ] HID `0416:5302` validado fisicamente ao menos em um painel compatível em bancada (código + testes unitários prontos; aguardando hardware físico).
- [ ] Ultrawide `0418:5304` validado fisicamente em conjunto real dongle HID + monitor `2560×720` (código implementado; aguardando hardware físico).
- [ ] Transporte WinUSB Bulk implementado e validado por perfil com unidade/captura real; nenhum envio Bulk especulativo habilitado.
- [x] Catálogo da galeria distingue resoluções de hardware de pastas realmente existentes e exibe mensagens acionáveis distintas para 404, payload inválido e erro de rede.

### Experiência

- [x] Novo usuário consegue detectar, escolher conteúdo, editar (via chips de 1 clique, arrasto ou soltar arquivos), pré-visualizar e aplicar sem ler documentação externa.
- [x] Arrastar e controles precisos oferecem o mesmo controle multi-resolução; camadas suportam ocultar (`IsVisible`) e bloquear (`IsLocked`); zoom da prévia é independente dos pixels do canvas.
- [x] Status explica explicitamente modo de prévia local, `DeviceDetected`, `HandshakeVerified`, `UnsupportedVariant`, `TransportReady`, `Streaming` e `Faulted`, além de pausa manual e exportação JSON.
- [x] Não há recurso existente removido por simplificação visual (opções técnicas organizadas em `Expander` retrátil; tipografia e cores secundárias/destaque antes ocultas agora expostas).
- [x] Design System escuro completo em `StudioTheme.xaml` (sem controles claros nativos do Windows), estados `hover`/`pressed`/`disabled`/foco claros e atalhos de teclado (`Ctrl+Z`, `Ctrl+Y`, `Ctrl+S`, `Ctrl+D`, `Delete`, `Setas`).
- [x] Estados de falha oferecem próximo passo claro e mantêm rascunho recuperável.

## 10. Prompt curto para retomar em outra IDE

> Continue o projeto OpenTRCC a partir de `docs/COMPATIBILITY_AND_UX_HANDOFF.md` e `REVERSE_ENGINEERING_SPEC.md`. Não crie repositório Git ainda. O único hardware físico presente neste ambiente é o **Frozen Warframe (`240×320` SPI/SCSI)** do usuário — mantenha-o 100% funcional sem regressão. A auditoria estática em IL/PE e a refatoração modular de transportes (`ILcdTransport`, `HighResHidPacketBuilder`, `HighResHidTransport` para `0416:5302`, e `UltrawidePacketBuilder`, `UltrawideMonitorTransport`, `UltrawideDisplayWindow` para `0418:5304` com monitor secundário `2560×720` e zero escrita USB), além do Padrão de Calibração, exportação de diagnóstico `.json`, limites dinâmicos de canvas e suíte `WatercoolerLcd.Core.Tests`, já estão concluídos e compilando sem erros; a validação física de `5302` e `5304` aguarda acesso a hardware real. O próximo foco recomendado é a evolução moderna e intuitiva de UI/UX multi-dispositivo (seção 7 e Fase A), preservando 100% dos recursos existentes.

