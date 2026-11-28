# Especificação Técnica Completa de Engenharia Reversa — Thermalright Control Center (`TRCCCAP`)

> **Documento Técnico de Referência (v2.1 — Auditoria Estática Completa via REA + Disassembly x86 + Decompilação IL)**  
> **Alvo Principal:** Ecossistema Thermalright Control Center (`TRCC.exe` v`2.1.8.2`, `USBLCD.exe` v`4.0.4.5`, `USBLCDNEW.dll` v`2.3.0.0`, `UsbHid.dll` v`2.5.1.3`), cobrindo displays SPI/SCSI (incluindo Frozen Warframe `240×320`), USB HID de alta resolução (`0416:5302`), WinUSB Bulk (`USBLCDNEW.dll`) e Ultrawide (`0418:5304`).

---

## 1. Catálogo de Evidências de Engenharia Reversa (REA & Disassembly)

Toda esta especificação foi extraída diretamente dos binários oficiais em `_backup_original/` utilizando o pipeline **Reverse Engineer Anything (`rea-agents@6.8.0`)**, inspeção de metadados/IL .NET e disassembly nativo x86 de `USBLCD.exe`:

| Artefato Analisado | Ferramenta / Comando REA | Evidence ID (`ev_...`) / Artefato Gerado | Escopo Extraído |
| :--- | :--- | :--- | :--- |
| `_backup_original/` (Pacote completo) | `rea inspect-desktop-application` | `ev_37c568996f7ae7bd7ce1e2d2eccc3e39e874c7ba8217959d9ea16dd486ab84ec` | Inventário PE32/PE32+, frameworks (.NET 4.0/4.5.1, C++ MFC x86), dependências nativas e gerenciadas. |
| `USBLCD.exe` (x86 Native MFC) | `rea inspect-pe-imports` | `ev_b95ce87e0bd0f2fd71e9983ea7ec2c9ed954679724a9cb41bb2eb7a17e1a9a` | Imports `KERNEL32.dll` (`OpenFileMappingA`, `MapViewOfFile`, `DeviceIoControl`, `CreateFileW`), `USER32.dll`, `GDI32.dll`, `gdiplus.dll`. |
| `USBLCD.exe` (`.rsrc` Section) | `rea inspect-pe-resources` | `ev_d327f7e3c8d5ab037038bf5d44c8e7e34a58fdb1e6fa688c1334204817e1a9a` | Recursos binários embutidos `BIN` IDs `164` (`451.584` B) e `165` (`414.208` B), diálogo MFC `"Xsail USB PRC System"`, versão `4.0.4.5`. |
| `USBLCD.exe` (`.text` `0x00406000..0x00411500`) | Disassembly x86 (`dumpbin /disasm` + Python PE analyzer) | `scratch/usblcd_key_funcs.txt` | Protocolo SCSI `IOCTL_SCSI_PASS_THROUGH` (`0x4D004`) e `IOCTL_SCSI_PASS_THROUGH_DIRECT` (`0x4D014`), assinatura `\xF5APIX`, CRC32 (`0x004062A0`) e loop `shareMemory_Image` (`0x00410D00`). |
| `UsbHid.dll` (.NET 4.0) | `rea inspect-managed-artifact` & `inspect-managed-members` | `ev_c1b5967a6efedf7a6f18cacd19cf2289846af519a680088e7fc54b3ab1634e3c` | Decompilação completa de `UsbHid.UsbHidDevice`, `DeviceManagement`, P/Invoke `hid.dll`, `setupapi.dll`, `kernel32.dll`. |
| `TRCC.exe` (Visão Geral) | `rea inspect-managed-members` | `ev_bdd6db75c1ef18524f379bfde03cb812e9cb0d054b3d9040e0d5b216f025aa5d6` | Árvore completa de namespaces (`TRCC`, `TRCC.CZTV`, `TRCC.LCD`, `TRCC.DCUserControl`, `TRCC.Properties.Resources` com 814 recursos). |
| `TRCC.LCD.FormLCD` | `rea inspect-managed-members --type TRCC.LCD.FormLCD` | `ev_6452409eeb0dee8246e53db086e660e32379dddcd7517783585251bb6ea1a403` | Pipeline de telas ultrawide USB HID (`2560x720`, `1920x462`, `1280x480`), pacotes de `512` bytes e cabeçalho `F5 01 01 00`. |
| `TRCC.Form1`, `TRCC.CZTV.FormCZTV`, `TRCC.UCDevice` | `rea inspect-managed-members` | `ev_8bfc399a327034ced49cfd03a4e7234d306d4a4ba03aedb66db656f02900b481` | Roteamento de dispositivos, `ImageTo565`, `GifTo565`, `ImageToJpg`, `config1.dc`, `Theme.zt`, `.tr`, `Theme.dc`, `DownLoadFile`. |
| `TRCC.DCUserControl.*` (15 controles) | `rea inspect-managed-members` | `ev_63d483823fb4e323c2b85f2ceea7ecdba570db5e6d012cd000fc77d768cb5812` | `UCScreenImage` (4 camadas + brilho por software), `UCSystemInfo` (`shareMemory_SysInfo`), `UCVideoCut` (`ffmpeg.exe`), `UCImageCut`, `UCThemeWeb`, `UCThemeMask`, `UCThemeLocal`. |
| `USBLCDNEW.dll` v`2.3.0.0` (`SHA-256: 2f59c462...7de19c`) | `rea inspect-managed-members` | `ev_82b306ea2a07195a615dd26f4b7c1971afc3f813eca7cc26a90fa520c49c8012` | Driver gerenciado WinUSB/LibUsb Bulk (`myDeviceMode = 2`, `shareMemory_ImageRGB`, EP IN `0x81` / EP OUT `0x02`) cobrindo `87AD:70DB`, `0416:5302` (variante Bulk), `0416:5406`, `0416:5408`, `0416:5409` — **ausência confirmada de `0418:5304`**. |
| `UsbHid.dll` v`2.5.1.3` (`SHA-256: 43bba40e...02bb`) | `rea inspect-managed-members` | `ev_cce66ca186c4545b5eb17518db5f0bd85c7ea97a3ef328db5823d817be0b403f` | Implementação completa de `UsbHidDevice`: filtro `!("mi_01" && "kbd")`, relatórios HID `SendReceivedCount + 1` com Report ID `0x00`, escrita síncrona em `FileStream`. |
| `USBLCD.exe` v`4.0.4.5` (`SHA-256: 55e707a3...b802`) | `rea inspect-pe-imports` | `ev_ecc89e72997585afff6925758c44d7fbc0232d0cd02abfe9344a0e66a89d3ab6` | Confirmação de imports nativos C++ MFC restritos a SCSI/GDI (`DeviceIoControl`, `OpenFileMappingA`), sem `hid.dll` ou `winusb.dll`. |
| `TRCC.exe` v`2.1.8.2` (`SHA-256: 7c88463b...7f0f`, MVID `41e36eb7-e945-403f-b0e0-9dcbf2b25e34`) | `rea inspect-managed-members` (`UCDevice`, `FormLCD`, `Form1`, `FormCZTV`, `<PrivateImplementationDetails>`) | `ev_1e1bfe23f30340f085f0c57240177104b07f4dab2a3660a21c1582356774713c`, `ev_4445046d691720d2e646fa58cb7544b22e95f7528103775e909f057dc9b6546e`, `ev_59947e997b2f02afda0249166b2c2f2883917e23bb7e5f0d647a7520590c757f` | Prova em IL dos stubs `nop; ret` de `0418:5304` (`SendDeviceData4`), projeção em monitor secundário Windows `2560×720`/`720×2560` + IPC `TRCCLCDAPP` (`3 MiB`), offsets reais de handshake `0416:5302` (`sub=resp[5]`, `pm=resp[6]`, serial 16B em `resp[21..37]`), descarte de canais pares em `DelegateFormCZTVHid` e teto JPEG `450.000` B. |

---

## 2. Arquitetura Geral do Ecossistema Original (`_backup_original`)

O aplicativo oficial da Thermalright é dividido em **4 processos/bibliotecas principais** que se comunicam via **Memory-Mapped Files (Shared Memory)** e **USB HID / SCSI Pass-Through**:

```mermaid
flowchart TD
    subgraph UI["Processo Gerenciado: TRCC.exe (.NET 4.5.1 WinForms)"]
        F1["TRCC.Form1 (Orquestrador & Tray)"]
        UCD["TRCC.UCDevice (Scanner USB HID)"]
        USI["TRCC.DCUserControl.UCSystemInfo"]
        FCZ["TRCC.CZTV.FormCZTV (Motor LCD Principal: 240x240 .. 1600x720)"]
        FLCD["TRCC.LCD.FormLCD (Motor LCD Ultrawide: 2560x720)"]
        UCSI["TRCC.DCUserControl.UCScreenImage (Compositor GDI+ 4 Camadas)"]
        UCVC["TRCC.DCUserControl.UCVideoCut (Wrapper FFmpeg)"]
    end

    subgraph IPC["Memória Compartilhada (Windows Named Shared Memory)"]
        SMI["shareMemory_Image (38.400.000 bytes)"]
        SMRGB["shareMemory_ImageRGB (34.560.000 bytes)"]
        SMSYS["shareMemory_SysInfo (2.097.152 bytes)"]
    end

    subgraph Drivers["Processos Auxiliares Nativos"]
        USBLCD["USBLCD.exe (C++ MFC x86 - Driver SPI/SCSI)"]
        USBLCDNEW["USBLCDNEW.exe / .dll (Driver RGB/JPEG Bulk)"]
        HWINFO["HWINFO.exe + HWiNFO64.dll (Coletor de Sensores)"]
        FFMPEG["ffmpeg.exe (Transcodificador de Vídeo -> BMP/Theme.zt)"]
    end

    subgraph HW["Hardware Watercooler (Frozen Warframe & Outros)"]
        DEV_SPI["LCD SPI / USB Mass Storage (Frozen Warframe 240x320)"]
        DEV_HID["LCD USB HID (VID 0x0416 / 0x0418)"]
    end

    F1 -->|Cria/Abre| SMI
    F1 -->|Cria/Abre| SMRGB
    F1 -->|Inicia oculto| USBLCD
    F1 -->|Inicia oculto| USBLCDNEW
    USI -->|Cria/Abre| SMSYS
    USI -->|Inicia oculto| HWINFO
    HWINFO -->|Escreve JSON de sensores| SMSYS
    FCZ -->|Usa| UCSI
    FCZ -->|Usa| UCVC
    UCVC -->|Executa CLI| FFMPEG
    FCZ -->|WriteShareMemory (RGB565 + Header)| SMI
    FCZ -->|WriteShareMemoryRGB / USB HID| SMRGB
    USBLCD -->|Polling a cada 5ms| SMI
    USBLCD -->|IOCTL_SCSI_PASS_THROUGH_DIRECT (0x4D014)| DEV_SPI
    UCD -->|UsbHid.dll (P/Invoke hid.dll)| DEV_HID
    FCZ -->|SendSpecifiedDevice (512B)| DEV_HID
    FLCD -->|SendSpecifiedDevice (512B)| DEV_HID
```

---

## 3. Descoberta de Dispositivos, Handshake e Roteamento (`TRCC.Form1` & `TRCC.UCDevice`)

### 3.1. Inicialização de Memória Compartilhada em `TRCC.Form1`
Ao iniciar (`Form1_Load`), `TRCC.exe` executa:
1. **`InitMemorySize()`**: Cria ou abre `MemoryMappedFile.CreateOrOpen("shareMemory_Image", 38400000L)` (~38,4 MB), dividido logicamente em blocos de **`153.600` bytes (`0x25800`)** via `ReadShareMemory(int slot)` e `WriteShareMemory(int slot, byte[] data, int count)`:
   $$\text{Offset}(\text{slot}) = \text{slot} \times 153.600\text{ bytes}$$
2. **`InitMemorySizeRGB()`**: Cria ou abre `MemoryMappedFile.CreateOrOpen("shareMemory_ImageRGB", 34560000L)` (~34,56 MB).
3. **`Timer_One_LCD_event`**: Verifica periodicamente via `Process.GetProcesses()` se `USBLCD` e `USBLCDNEW` estão em execução; caso não estejam, inicia `USBLCD.exe` e `USBLCDNEW.exe` com `ProcessWindowStyle.Hidden`.

### 3.2. Handshake de Dispositivos SPI via `shareMemory_Image` (Frozen Warframe)
No loop `Timer_RGB_LCD_event` (`TRCC.Form1`), o aplicativo varre até 10 possíveis dispositivos SPI (`formCZTVCount = 0..9`):
- Chama `ReadShareMemory(formCZTVCount * 4)` (para o Dispositivo 0, lê os bytes `0 .. 153.599` do Slot `0`).
- Verifica o byte de assinatura mágica no offset **`153598` (`0x257FE`)**:
  - Se **`shareMemoryVal[153598] == 220` (`0xDC`)**, há um display SPI conectado!
  - O byte imediatamente seguinte, **`shareMemoryVal[153599]` (`0x257FF`)**, identifica o modelo/resolução exata reportado pelo hardware ao `USBLCD.exe`:

| Valor em `shareMemoryVal[153599]` | Hex | Resolução Nativa | Tamanho do Frame RGB565 | Endianness RGB565 | Modelo / Série Típica |
| :---: | :---: | :---: | :---: | :---: | :--- |
| **`36`** | `0x24` | `240 × 240` | `115.200` bytes (`0x1C200`) | Little-Endian | Frozen Magic / Frozen Notte (240×240) |
| **`50`** | `0x32` | `240 × 320` / `320 × 240` | `153.600` bytes (`0x25800`) | Little-Endian | **Frozen Warframe** / Elite Vision (`240×320`) |
| **`51`** | `0x33` | `240 × 320` / `320 × 240` | `153.600` bytes (`0x25800`) | Little-Endian | **Frozen Warframe** (Variante `0x33`, `240×320`) |
| **`100`** | `0x64` | `320 × 320` | `204.800` bytes (`0x32000`) | **Big-Endian** (`is320x320 = true`) | Frozen Warframe Pro / Core Vision (`320×320`) |
| **`101`** | `0x65` | `320 × 320` | `204.800` bytes (`0x32000`) | **Big-Endian** (`is320x320 = true`) | Frozen Vision / Mjolnir Vision (`320×320`) |

- Quando detectado, `Form1` instancia `new FormCZTV()` e chama:
  ```csharp
  formCZTV.FormCZTVInit(
      shareMemoryVal[153599], // ID da resolução (ex: 50 = 0x32)
      1,                      // myDeviceMode = 1 (SPI Shared Memory)
      formCZTVCount,          // Índice do dispositivo (0..9)
      100,                    // myDeviceJpgYSL (Qualidade JPEG padrão = 100)
      0,                      // myDevicePingMu
      "",                     // myDeviceName
      0                       // myLddValSub
  );
  ```

### 3.3. Descoberta de Dispositivos USB HID (`TRCC.UCDevice` & `UsbHid.dll`) e Bulk (`USBLCDNEW.dll`)
Paralelamente ao `shareMemory_Image`, `TRCC.UCDevice` (`Timer_event`, token `0x06000088`) instancia 4 listas de dispositivos HID utilizando `UsbHid.UsbHidDevice` (`UsbHid.dll` v`2.5.1.3`, ignorando interfaces compostas cujo caminho contenha `"mi_01"` e `"kbd"`):

| Grupo em `UCDevice` | Vendor ID (`VID`) | Product ID (`PID`) | Payload HID (`+1` Report ID `0x00`) | Comportamento Real Comprovado no IL (`TRCC.exe` v`2.1.8.2`) |
| :--- | :---: | :---: | :---: | :--- |
| **`device1`** | `0x0416` (`1046`) | `0x8001` (`32769`) | `64` bytes (`65` B report) | Controladores RGB / displays LED segmentados (7 segmentos / matriz). |
| **`device2`** | `0x0416` (`1046`) | `0x5302` (`21250`) | `512` bytes (`513` B report) | LCDs USB HID (`FormCZTV`, **`myDeviceMode = 3`**, `myDevicePingMu = 100`). Envia array init `0x04000896` (`[1..4]=DA DB DC DD`, `[13]=0x01`). Em `DeviceDataReceived2` (`0x0600009c`), valida `resp[1..4] == DA DB DC DD` e `resp[13] == 1`, extraindo **`sub = resp[5]`**, **`pm = resp[6]`** e, quando `resp[17] == 16`, o **serial de 16 bytes em `resp[21..37]`**. |
| **`device3`** | `0x0418` (`1048`) | `0x5303` (`21251`) | `64` bytes (`65` B report) | **Stub não implementado** no `TRCC.exe` v`2.1.8.2`: `DeviceDataReceived3` e `SendDeviceData3` são `nop; ret` e o ramo `device == 3` em `Form1.DelegateUCDevice` está vazio. |
| **`device4`** | `0x0418` (`1048`) | `0x5304` (`21252`) | `64` bytes (`65` B report) | **Presença USB HID para Ultrawide (`TRCC.LCD.FormLCD`)**: `DeviceOnConnected4` (`0x060000a0`) **não envia nenhum pacote USB**, e tanto `DeviceDataReceived4` (`0x060000a2`) quanto `SendDeviceData4` (`0x060000a3`) são stubs `nop; ret`! A imagem é exibida em um **monitor secundário Windows `2560×720` ou `720×2560`** (ver §5.3). |

> [!IMPORTANT]
> **Distinção entre `0416:5302` USB HID (`myDeviceMode = 3`) e WinUSB Bulk (`USBLCDNEW.dll` v`2.3.0.0`, `myDeviceMode = 2`):**  
> `USBLCDNEW.dll` (`ev_82b306ea...`) opera sobre `shareMemory_ImageRGB` via WinUSB/LibUsb (EP IN `0x81`, EP OUT `0x02`) para 5 PIDs Bulk: `87AD:70DB`, `0416:5302` (variante Bulk), `0416:5406`, `0416:5408` e `0416:5409`. Já dispositivos `0416:5302` que enumeram como **HID** no Windows usam `UsbHid.dll` (`myDeviceMode = 3`), onde `pm` em `resp[6]` mapeia `36/37` (`240×240`), `49` (`240×320` RGB565 BE), `54/sub=4` (`360×360`), `58/100/101/102` (`320×320`), `59` (`640×172` RGB565 BE c/ padding `176×640`), `60` (`320×176`), `64` (`640×480` no HID vs `1600×720` no Bulk) e `72/129` (`480×480` c/ cabeçalho 20B no HID vs 64B no Bulk).

---

## 4. Engenharia Reversa Nativa do `USBLCD.exe` (Protocolo SCSI / USB Mass Storage)

A análise do código de máquina x86 de `USBLCD.exe` (`0x00406000 .. 0x00411500`, documentada em `scratch/usblcd_key_funcs.txt`) revelou que **o LCD do Frozen Warframe enumera no Windows como um dispositivo USB Mass Storage / SCSI genérico** (sistema *"Xsail USB PRC System"*), e `USBLCD.exe` comunica-se com ele enviando comandos SCSI proprietários via `DeviceIoControl`.

### 4.1. Descoberta da Porta Física (`0x0040C820`)
1. `USBLCD.exe` itera pelas letras de unidade do Windows a partir de `'C'` (`0x43`, `\\.\C:`, `\\.\D:`, etc.) abrindo cada volume com `CreateFileW(..., GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, ...)`.
2. **Passo 1 — SCSI `INQUIRY` (`0x0040C906`)**:
   - Envia `DeviceIoControl(hDevice, IOCTL_SCSI_PASS_THROUGH = 0x0004D004, ...)` com `CDB[0] = 0x12` (`INQUIRY`), `CDB[4] = 0x24` (`36` bytes).
3. **Passo 2 — Handshake Proprietário `\xF5APIX` (`0x0040C9F2`)**:
   - Envia `IOCTL_SCSI_PASS_THROUGH` (`0x0004D004`) com `DataIn = 1`, `DataTransferLength = 0x0C` (`12` bytes) e o seguinte CDB de 16 bytes:
     - `CDB[0..3]` = `F5 41 50 49` (`0x495041F5` little-endian = `\xF5API`)
     - `CDB[4..5]` = `58 B3` (`0xB358` little-endian = `'X'`, `0xB3`)
     - `CDB[6]` = `0x0C` (`12` bytes)
   - Valida os `12` bytes retornados na função `0x0040C510` contra a assinatura em `0x005EE4A8` (`02 04 01 39 00 00 00 00 00 00 00 00`) ou pares `[2..3] == { 0x01, 0x39 }` / `{ 0x03, 0x36 }`.

### 4.2. Estrutura do Cabeçalho de Comando e CRC32 (`0x004062A0` & `0x0040C6A0`)
Para todas as operações de leitura de status e escrita de frames, `USBLCD.exe` constrói uma estrutura de comando de **`20` bytes (`0x14`)** onde os primeiros 16 bytes são protegidos por um **CRC32 padrão** (calculado em `0x004062A0` usando a tabela em `0x00595418`):

| Offset | Tamanho | Tipo | Descrição |
| :---: | :---: | :---: | :--- |
| `0x00` | `4` bytes | `uint32` | **Opcode / Índice de Bloco** (`0x000000F5` = Poll Status; `0x000001F5` = Init Display; `0x000101F5` = Chunk 0; `0x010101F5` = Chunk 1; `0x020101F5` = Chunk 2; `0x030101F5` = Chunk 3) |
| `0x04` | `8` bytes | `uint64` | Reservado (`0x0000000000000000`) |
| `0x0C` | `4` bytes | `uint32` | **Tamanho da Transferência (`TransferLength`)** em bytes (ex: `0xE100` = `57.600`, `0x9600` = `38.400`, `0x10000` = `65.536`) |
| `0x10` | `4` bytes | `uint32` | **`CRC32(initial=0, buffer[0..15], 16)`** |

Quando enviado via `IOCTL_SCSI_PASS_THROUGH_DIRECT` (`0x0004D014` em `0x0040C6A0`), se o flag de assinatura estiver ativo, os primeiros 5 bytes do CDB são sobrescritos com `F5 41 50 49 58` (`\xF5APIX`), `TimeOutValue = 48` segundos (`0x30`), e em caso de erro `ERROR_GEN_FAILURE` (`0x1F`) a operação é repetida até 3 vezes.

### 4.3. Loop da Thread `shareMemory_Image` (`0x00410D00`)
A função `0x00410D00` em `USBLCD.exe` é o coração da ponte entre `TRCC.exe` e o hardware:
1. Abre `"shareMemory_Image"` via `OpenFileMappingA(0xF001F, FALSE, "shareMemory_Image")` e mapeia o ponteiro base em `esi` (`MapViewOfFile`).
2. **Polling Inicial de Hardware (`0x00410D72`)**:
   - Envia o comando `0x000000F5` lendo `0xE100` bytes para `esi`.
   - Se `esi[4..7] == { 0xA1, 0xA2, 0xA3, 0xA4 }` (dispositivo ocupado/inicializando), aguarda `3.000` ms (`Sleep(0xBB8)`) e repete.
   - Lê o byte `al = esi[0]` retornado pelo LCD e escreve a palavra de handshake em `esi + 0x257FE` (offsets **`153598`** e **`153599`**):
     - `al == 0x24` (`36`) $\rightarrow$ `ebx = 1` (`240×240`), escreve `0x24DC` (`[153598]=0xDC, [153599]=0x24`).
     - `al == 0x32` (`50`) $\rightarrow$ `ebx = 2` (`240×320`), escreve `0x32DC` (`[153598]=0xDC, [153599]=0x32`).
     - `al == 0x33` (`51`) $\rightarrow$ `ebx = 2` (`240×320`), escreve `0x33DC` (`[153598]=0xDC, [153599]=0x33`).
     - `al == 0x64` (`100`) $\rightarrow$ `ebx = 3` (`320×320`), escreve `0x64DC` (`[153598]=0xDC, [153599]=0x64`).
     - `al == 0x65` (`101`) $\rightarrow$ `ebx = 3` (`320×320`), escreve `0x65DC` (`[153598]=0xDC, [153599]=0x65`).
3. **Loop de Transmissão de Frames (`0x00410E42`)**:
   - Verifica se **`esi[2] == 1`** (flag de "Novo Frame Pronto"). Caso seja `0`, executa `Sleep(5)` (`5` ms) e volta ao início do loop!
   - Quando `esi[2] == 1` e `esi[0] == 0` (Modo Streaming Contínuo de Frame Único) e `esi[1] == 1`:
     - Limpa imediatamente **`esi[2] = 0`** (`00410ECC`).
     - Lê os pixels RGB565 a partir de **`esi + 0x25800` (offset `153.600`, Slot 1)** e transmite em blocos via `IOCTL_SCSI_PASS_THROUGH_DIRECT`:
       - **Para `ebx == 2` (`240×320` / `320×240` — Frozen Warframe, `153.600` bytes):**
         1. **Chunk 0**: Comando `0x000101F5`, `57.600` bytes (`0xE100`) de `esi + 0x25800` (`153.600 .. 211.199`).
         2. **Chunk 1**: Comando `0x010101F5`, `57.600` bytes (`0xE100`) de `esi + 0x33900` (`211.200 .. 268.799`).
         3. **Chunk 2**: Comando `0x020101F5`, `38.400` bytes (`0x9600`) de `esi + 0x41A00` (`268.800 .. 307.199`).
       - **Para `ebx == 1` (`240×240`, `115.200` bytes):**
         1. **Chunk 0**: Comando `0x000101F5`, `57.600` bytes (`0xE100`) de `esi + 0x25800`.
         2. **Chunk 1**: Comando `0x010101F5`, `57.600` bytes (`0xE100`) de `esi + 0x33900`.
       - **Para `ebx == 3` (`320×320`, `204.800` bytes):**
         1. **Chunk 0**: Comando `0x000101F5`, `65.536` bytes (`0x10000`) de `esi + 0x25800`.
         2. **Chunk 1**: Comando `0x010101F5`, `65.536` bytes (`0x10000`) de `esi + 0x35800`.
         3. **Chunk 2**: Comando `0x020101F5`, `65.536` bytes (`0x10000`) de `esi + 0x45800`.
         4. **Chunk 3**: Comando `0x030101F5`, `8.192` bytes (`0x2000`) de `esi + 0x55800`.

> [!TIP]
> **Implicação para o nosso projeto (`WatercoolerLcd`):**  
> Como `USBLCD.exe` dorme apenas `5` ms quando ocioso e limpa `esi[2] = 0` assim que inicia o envio SCSI dos 3 chunks (`57.600 + 57.600 + 38.400` B), podemos monitorar `esi[2] == 0` antes de escrever um novo frame (evitando tearing), ou até mesmo implementar um **Driver Nativo Direto SCSI (`IOCTL_SCSI_PASS_THROUGH_DIRECT`) em C#** para eliminar completamente a necessidade do processo `USBLCD.exe`!

---

## 5. Pipelines de Conversão de Imagem e Protocolos de Envio (`FormCZTV` & `FormLCD`)

### 5.1. Conversão RGB565 e Orientação (`FormCZTV.ImageTo565`)
`FormCZTV.ImageTo565(Image img)` recebe o `Bitmap` já composto em `UCScreenImage.GenerateImage` e aplica:
1. **Rotação física pré-empacotamento (`RotateImg`)**:
   - `directionB == 0` (`0°`): Rotaciona `90°` (`RotateImg(img, 90f)`) — converte `320×240` paisagem para `240×320` retrato nativo do controlador SPI!
   - `directionB == 90` (`90°`): Rotaciona `0°` (`RotateImg(img, 0f)`).
   - `directionB == 180` (`180°`): Rotaciona `270°` (`RotateImg(img, 270f)`).
   - `directionB == 270` (`270°`): Rotaciona `180°` (`RotateImg(img, 180f)`).
   - Exceção: quando `is240x320 == true` (modo retrato nativo), o mapeamento de ângulos é deslocado em `-90°`.
2. **Empacotamento de Pixels (BGRA32 $\rightarrow$ RGB565)**:
   - Para cada pixel `(B = src[j], G = src[j+1], R = src[j+2])`:
   - **Modo Little-Endian** (Padrão para **Frozen Warframe** `240×320` / `320×240`, onde `is320x320 == false`, `myDeviceMode == 1`, `myDeviceSPIMode != 2`):
     ```csharp
     out[i]     = (byte)(((G << 3) & 0xE0) + (B >> 3)); // Low byte:  GGGbbbbb
     out[i + 1] = (byte)((R & 0xF8) + (G >> 5));        // High byte: rrrrrGGG
     ```
   - **Modo Big-Endian** (Usado quando `is320x320 == true || myDeviceMode == 10 || myDeviceSPIMode == 2`):
     ```csharp
     out[i]     = (byte)((R & 0xF8) + (G >> 5));        // High byte: rrrrrGGG
     out[i + 1] = (byte)(((G << 3) & 0xE0) + (B >> 3)); // Low byte:  GGGbbbbb
     ```
3. **Caso Especial `is640x172`**:
   - Faz padding de cada linha de `172` pixels (`344` bytes) para `176` pixels (`352` bytes, adicionando `4` bytes de offset), gerando um buffer de `225.280` bytes (`640 × 176 × 2`).
4. **Escrita na Memória Compartilhada (`myDeviceMode == 1`)**:
   - Escreve os `153.600` bytes da imagem no **Slot `1 + myDeviceCount * 4`** (offset `153.600` para Device 0).
   - Escreve os `4` bytes de controle **`{ 0x00, 0x01, 0x01, 0x1E }`** (`{ 0, 1, 1, 30 }`) no **Slot `myDeviceCount * 4`** (offset `0` para Device 0):
     - Byte `0` = `0x00` (Modo Frame Único)
     - Byte `1` = `0x01` (1 Frame)
     - Byte `2` = `0x01` (Flag Ready — dispara o envio no `USBLCD.exe`)
     - Byte `3` = `0x1E` (`30` ms / FPS hint)

### 5.2. Modo JPEG e RGB565 sobre USB HID `0416:5302` (`FormCZTV.ImageToJpg`, `ImageTo565` & `Form1.DelegateFormCZTVHid`)
Para telas USB HID (`VID 0x0416, PID 0x5302`, `myDeviceMode == 3`, `myDevicePingMu == 100`):
1. **Compressão e Teto Global de Firmware (`ImageToJpg`, `0x060007c0`, `IL_4360..4424`)**:
   - Comprime o `Bitmap` em JPEG (`CompressionImage(bitmap, myTempDeviceJpgYSL)`), iniciando em qualidade `100` (HID) ou `95`.
   - `TRCC.exe` v`2.1.8.2` impõe o teto estrito **`if (jpgBytes.Length >= 450000) { myTempDeviceJpgYSL -= 5; return; }`** (`450.000` bytes), reduzindo a qualidade em passos de **`5`** até `10`.
2. **Cabeçalhos de Payload (`20` ou `64` bytes)**:
   - **Cabeçalho JPEG de `20` bytes** (`480×480` quando `PingMu == 100` no HID, `360×360`, `320×176`, `240×320` JPEG, `1280×480` quando `sub <= 2`): assinatura `DA DB DC DD` em `[0..3]`, modo `0x02` em `[4]`, largura `int32 LE` em `[8..11]`, altura `int32 LE` em `[12..15]` e tamanho JPEG `int32 LE` em `[16..19]`.
   - **Cabeçalho RGB565 de `20` bytes** (`pm == 49` `240×320` Big-Endian e `pm == 59` `640×172` Big-Endian com padding para `225.280` B em `ImageTo565`): assinatura `DA DB DC DD` em `[0..3]`, modo **`0x01`** em `[4]`, largura `int32 LE` em `[8..11]`, altura `int32 LE` em `[12..15]` e tamanho RGB565 `int32 LE` em `[16..19]`.
   - **Cabeçalho JPEG de `64` bytes** (`240×240`, `320×320`, `640×480`, `800×480`, `854×480`, `960×540`, `960×320`, `1280×480` `sub > 2`, `1600×720`, `1920×462`, `1920×440`): assinatura `12 34 56 78` em `[0..3]`, modo `0x02` em `[4]`, largura `int32 LE` em `[8..11]`, altura `int32 LE` em `[12..15]`, marcador `0x02` em `[56]` e tamanho JPEG `int32 LE` em `[60..63]`.
3. **Roteamento de Canais e Fila Assíncrona (`Form1.DelegateFormCZTVHid`, `0x06000032`)**:
   - `FormCZTV` emite 3 chamadas de delegate por quadro: canal par `2*idx` (`[0,0,0,30]`), canal ímpar `2*idx + 1` (`cabeçalho + payload`) e canal par `2*idx` (`[0,1,1,30]`).
   - Em `DelegateFormCZTVHid`, **todos os canais pares são descartados imediatamente** (`if (ch % 2 == 0) return;`); apenas o payload contínuo do canal ímpar segue para `UCDevice.SendDeviceData2`.
   - `SendDeviceData2` mantém uma fila limitada a **no máximo 2 quadros pendentes** (descartando novos quadros se ocupada para não bloquear a UI) e `SendHidData2` fatia o payload em blocos de até **`512` bytes**, enviando cada bloco em um relatório HID de **`513` bytes** (`report[0] = 0x00` + até `512` bytes preenchidos com zeros no último relatório).

### 5.3. Arquitetura Real do Ultrawide `0418:5304` (`TRCC.LCD.FormLCD` + Monitor Secundário Windows `2560×720`)
> [!NOTE]
> **Correção de Engenharia Reversa (`ev_1e1bfe23...` e `ev_4445046d...`):**  
> A hipótese preliminar anterior mencionava comandos `F5 01 01 00` e canal bulk de 512 bytes para `0418:5304`. A decompilação integral de `UCDevice`, `Form1` e `TRCC.LCD.FormLCD` em `TRCC.exe` v`2.1.8.2` provou que **`0418:5304` jamais recebe bytes de imagem via USB HID ou Bulk**:
1. **Presença USB HID Silenciosa (`UCDevice`)**:
   - `Timer_event` abre `UsbHidDevice(0x0418, 0x5304)` com `SendReceivedCount = 64` (relatório de `65` B) apenas uma vez (`if (hidNameList4.Count == 0)`), ignorando a interface composta `"mi_01" + "kbd"`.
   - `DeviceOnConnected4` (`0x060000a0`) dispara imediatamente `delegateUcDevice(cmd=1, device=4, pm=257, serial=null, sub=1)` **sem escrever nenhum pacote USB**.
   - `DeviceDataReceived4` (`0x060000a2`) e `SendDeviceData4` (`0x060000a3`) possuem corpo IL vazio (`nop; ret`).
2. **Descoberta de Monitor Secundário Windows (`FormLCD.FormCZTVInit`, `0x06000485`, `IL_0048..0352`)**:
   - `Form1.DelegateUCDevice` instancia `TRCC.LCD.FormLCD` e chama `FormCZTVInit(257, 257, count4, 100, 257, serial, sub)`.
   - `FormCZTVInit` percorre `System.Windows.Forms.Screen.AllScreens` procurando o `count4`-ésimo monitor cujas dimensões sejam **`2560 × 720`** (paisagem) ou **`720 × 2560`** (retrato).
   - Posiciona janelas fullscreen sem bordas diretamente nas coordenadas `(screenX, screenY, width, height)` desse monitor secundário conectado via cabo de vídeo (HDMI/DP/USB-C DisplayPort Alt-Mode).
3. **Memória Compartilhada IPC `TRCCLCDAPP` (`InitMemorySize` `0x06000476` & `SendConfigurationToMemory` `0x0600047d`)**:
   - Cria `MemoryMappedFile` nomeada `"TRCCLCDAPP" + pm + count` (`"TRCCLCDAPP2570"`) com **`3.145.728` bytes** (`3 × 1.048.576` B = 3 slots de 1 MiB) e tenta iniciar o player auxiliar `LCD\TRCCLCDAPP.exe` (ausente em `_backup_original/`), gravando metadados de tela/rotação/caminho de mídia no Slot `0` (offset `0`) e PNG de overlay no Slot `1` (offset `1.048.576`).
   - No **Open-TRCC**, `UltrawideMonitorTransport` + `UltrawideDisplayWindow` reproduzem esse comportamento nativamente em WPF sem depender de `TRCCLCDAPP.exe` e sem jamais transmitir bytes USB para `0418:5304`.

---

## 6. Motor de Composição Gráfica de 4 Camadas e Brilho (`UCScreenImage`)

A classe `TRCC.DCUserControl.UCScreenImage` (métodos `GenerateImage`, `GenerateImage1`, `GenerateImage2`) realiza toda a renderização visual antes da conversão para RGB565/JPEG:

```mermaid
flowchart LR
    L1["Camada 1: Fundo (bitmapBGK)<br/>00.png / Frame Theme.zt / Vídeo / Captura de Tela"] --> L2
    L2["Camada 2: Máscara (bitmapMB)<br/>01.png (PNG Transparente em XvalMB, YvalMB)"] --> L3
    L3["Camada 3: Widgets (arrayXianshi)<br/>Lista de UCXiTongXianShiSub (Texto GDI+ AntiAlias)"] --> L4
    L4["Camada 4: Bezel & Brilho (myBrightness)<br/>Overlay Preto Alpha: (100 - myBrightness) * 255 / 100"] --> OUT["Bitmap Final 32bpp<br/>-> ImageTo565 / ImageToJpg"]
```

### Detalhes Críticos Descobertos no IL de `UCScreenImage.GenerateImage`:
1. **Qualidade de Renderização GDI+**:
   - `Graphics.SmoothingMode = SmoothingMode.HighQuality` (`2`) ou `AntiAlias` (`4`).
   - `Graphics.CompositingQuality = CompositingQuality.HighQuality` (`2`).
   - `Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit` (`3`) / `ClearTypeGridFit` (`5`).
2. **Camada 1 — Imagem/Animação de Fundo (`bitmapBGK`)**:
   - Limpa o canvas com `Brushes.Black` (`FillRectangle`).
   - Se `isDrawBGK == true` e `bitmapBGK != null`, desenha `bitmapBGK` centralizado em `(Xval - Wval/2, Yval - Hval/2, Wval, Hval)`.
3. **Camada 2 — Máscara / Overlay PNG Transparente (`bitmapMB`)**:
   - Se `isDrawMB == true` e `bitmapMB != null` (`01.png`), desenha com canal Alpha em `(XvalMB - WvalMB/2, YvalMB - HvalMB/2, WvalMB, HvalMB)`.
   - Isso permite que medidores circulares, molduras cyberpunk/anime e barras translúcidas fiquem **acima** do vídeo/GIF de fundo, mas **abaixo** dos textos de sensores!
4. **Camada 3 — Widgets de Telemetria (`arrayXianshi` / `UCXiTongXianShiSub`)**:
   - Se `isDrawXianshi == true`, itera sobre `arrayXianshi`:
     - Cada item (`UCXiTongXianShiSub`) possui:
       - `myMode` (Categoria: `0` = CPU, `1` = GPU, `2` = Memória, `3` = HD, `4` = Rede, `5` = FAN, `6` = Data/Hora, `7` = Texto Customizado)
       - `mySubMode` (Índice do sensor dentro da categoria: `1..6`)
       - `myX`, `myY` (Coordenada do **centro** do texto no canvas!)
       - `myFont` (`Font`: família, tamanho, estilo) e `myColor` (`Color`)
       - `myText` (Valor atual formatado) e `myTitle` (Rótulo customizado)
     - Calcula `SizeF size = g.MeasureString(text, font)` e desenha em:
       $$X_{\text{draw}} = \text{myX} - \frac{\text{size.Width}}{2} + 1, \quad Y_{\text{draw}} = \text{myY} - \frac{\text{size.Height}}{2} + 1$$
5. **Camada 4 — Controle de Brilho por Software (`myBrightness`)**:
   - O display SPI do Frozen Warframe **não usa comando de backlight PWM via USB**; em vez disso, `UCScreenImage.GenerateImage` (`IL_0d53..0d94`) aplica um **overlay preto semitransparente** sobre toda a imagem final caso `myBrightness < 100`:
     ```csharp
     if (this.myBrightness < 100)
     {
         int alpha = (100 - this.myBrightness) * 255 / 100;
         using (SolidBrush brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
         {
             g.FillRectangle(brush, 0, 0, width, height);
         }
     }
     ```

---

## 7. Especificação Byte-a-Byte dos Formatos de Arquivo Binários

### 7.1. `config1.dc` (Configuração de Um Tema — `ReadConfiguration` / `WriteConfiguration`)
Localizado em `Data\USBLCD\Theme{Res}\{NomeDoTema}\config1.dc` (acompanhado de `00.png` [fundo], `01.png` [máscara], `Theme.png` [thumbnail] e opcionalmente `Theme.zt` [animação]). Codificado via `System.IO.BinaryWriter` / `BinaryReader` (strings com prefixo de comprimento 7-bit `LEB128` padrão do .NET):

| Ordem | Tipo (`BinaryReader`) | Campo em `FormCZTV` / `UCScreenImage` | Descrição |
| :---: | :--- | :--- | :--- |
| 1 | `byte` | Magic Byte = **`0xDC` (`220`)** | Assinatura obrigatória do arquivo |
| 2 | `int32` | `myMode` | Modo de fundo (`0` = Imagem/Theme.zt, `48` = Vídeo MP4, `16` = Espelhamento de Tela) |
| 3 | `int32` | `mySubMode` | Submodo de fundo |
| 4 | `boolean` | `ucScreenImage.isDrawXianshi` | Exibir camada de sensores/textos (`true`/`false`) |
| 5 | `boolean` | `ucScreenImage.isDrawMB` | Exibir camada de máscara `01.png` (`true`/`false`) |
| 6 | `string` | `filePathMB` | Caminho original da máscara |
| 7 | `boolean` | `ucScreenImage.isDrawBGK` | Exibir camada de fundo `00.png` (`true`/`false`) |
| 8 | `int32` | `ucXiTongXianShi1.myJianju` | Espaçamento/layout dos blocos de sistema |
| 9 | `int32` | `ucXiTongXianShi1.myMode` | Modo de preset de sensores |
| 10 | `int32` | `count` (`arrayXianshi.Count`) | Quantidade $N$ de widgets de telemetria |
| 11..$10+N$ | **Bloco de Widget ($\times N$)** | `UCXiTongXianShiSub` | Para cada widget $i \in [0, N-1]$:<br/>• `int32 myMode` (Categoria `0..7`)<br/>• `int32 mySubMode` (Sensor `1..6`)<br/>• `int32 myX`, `int32 myY` (Posição central)<br/>• `int32 myFontIndex`<br/>• `string fontName`<br/>• `single (float) fontSize`<br/>• `byte fontStyle` (`FontStyle`)<br/>• `byte fontUnit` (`GraphicsUnit`)<br/>• `byte fontGdiCharSet`<br/>• `byte colorA`, `byte colorR`, `byte colorG`, `byte colorB`<br/>• `string myText`<br/>• `string myTitle` |
| $11+N$ | `int32` | `directionB` | Rotação da tela (`0`, `90`, `180`, `270`) |
| $12+N$ | `boolean` | `isGifMode` | Indica se o tema usa `Theme.zt` animado (`true`/`false`) |
| $13+N$ | `string` | `wmpFileName` | Nome do arquivo de vídeo no player (`UCBoFangQiKongZhi`) |
| $14+N$ | `int32`, `int32`, `int32`, `int32` | `JpX`, `JpY`, `JpW`, `JpH` | Retângulo de captura do Espelhamento de Tela (`UCTouPingXianShi`) |
| $15+N$ | `double` (`float64`) | `sfblJP` | Fator de escala DPI da captura de tela |

### 7.2. `Theme.zt` (Arquivo de Fundo Animado / Sequência de JPEGs)
Gerado a partir de GIFs ou vídeos recortados (`UCVideoCut.BmpToThemeFile`):
1. **`byte` Magic**: **`0xDC` (`220`)**
2. **`int32` FrameCount ($F$)**: Total de quadros da animação.
3. **`int32[F]` Delays**: Array de $F$ inteiros de 32 bits contendo o tempo de exibição de cada quadro em milissegundos (ex: para 25 FPS no `UCVideoCut`, grava `40` ms em todos os quadros).
4. **Payloads JPEG ($\times F$)**: Para cada quadro $k \in [0, F-1]$:
   - `int32 size`: Tamanho em bytes do JPEG do quadro $k$.
   - `byte[size] jpegData`: Bytes brutos da imagem JPEG codificada com qualidade `95`.

### 7.3. `.tr` / `.lzt` (Pacote de Exportação/Importação de Tema — `buttonDCZT_Click` / `buttonDRZT_Click`)
Permite exportar e compartilhar um tema completo em um único arquivo `.tr`:
1. **`byte` Magic**:
   - `0xDC` (`220`): Tema para resolução `320×240` / `240×320` (**Frozen Warframe**).
   - `0xDD` (`221`): Tema para `240×240`.
   - `0xDE` (`222`): Tema para `320×320`.
   - `0xDF` (`223`): Tema para `1600×720`.
   - `0xE0 + code`: Demais resoluções (`360×360`, `480×480`, `640×480`, `800×480`, `854×480`, `960×540`, `1280×480`, `1920×462`, etc.).
2. **Bloco `config1.dc`**: `int32 length` + `byte[length]`.
3. **Bloco `Theme.png` (Preview)**: `int32 length` + `byte[length]`.
4. **Bloco `00.png` (Fundo)**: `int32 length` + `byte[length]`.
5. **Bloco `01.png` (Máscara)**: `int32 length` (`0` se não houver máscara) + `byte[length]`.
6. **Bloco `Theme.zt` (Animação)**: `int32 length` (`0` se não houver `Theme.zt`) + `byte[length]`.

### 7.4. `Theme.dc` (Estado Global, Carrossel e Brilho — `ReadFileThemeSub`)
Localizado na raiz da pasta de temas (`Data\USBLCD\Theme320240\Theme.dc`):
1. `byte` Magic = `0xDC` (`220`)
2. `int32` `myTheme`: Índice do tema ativo
3. `boolean` `isLunbo`: Carrossel (Slideshow automático de temas) ativado (`true`/`false`)
4. `int32` `lunboTime`: Intervalo do carrossel em segundos (mínimo `3`s)
5. `int32` `lunboCount`: Quantidade de temas selecionados no carrossel
6. `int32[6]` `lunboArray`: Índices dos até 6 temas participantes do carrossel
7. `int32` `myLddVal`: Modo de borda/rotação especial
8. `byte` `myBrightness`: Nível de brilho global (`0..100`, padrão `100`)
9. `int32` `powerModeVal` & `boolean` `isPowerMode`: Configurações de economia de energia.

---

## 8. Servidor em Nuvem Oficial e Catálogo Online (`czhorde.com` / `czhorde.cc`)

A engenharia reversa de `FormCZTV.DownLoadFile`, `GetWebBackgroundHttpDirectory`, `GetWebThemeHttpDirectory`, `CheakWebFile` e `UCThemeWeb` revelou toda a infraestrutura de nuvem da Thermalright:

### 8.1. URLs Base e Espelho Internacional
- **Servidor Primário (Chinês Simplificado, `Language == 1`)**: `http://www.czhorde.com/tr/`
- **Servidor Espelho Global (Inglês/Outros, `Language >= 2`)**: `http://www.czhorde.cc/tr/` (`DownLoadFile` executa `.Replace("www.czhorde.com", "www.czhorde.cc")` automaticamente!).

### 8.2. Endpoints por Resolução e Orientação
Para o **Frozen Warframe (`240×320` / `320×240`)**:
- **Fundos em Nuvem (Vídeos `.mp4` / Animações)**:
  - Paisagem (`320×240`): `http://www.czhorde.cc/tr/bj320240/{ID}.mp4`
  - Retrato (`240×320`): `http://www.czhorde.cc/tr/bj240320/{ID}.mp4`
- **Temas Completos em Nuvem (`.tr`)**:
  - Paisagem (`320×240`): `http://www.czhorde.cc/tr/zt320240/{ID}.tr`
  - Retrato (`240×320`): `http://www.czhorde.cc/tr/zt240320/{ID}.tr`
- **Lista completa dos 28 diretórios de resolução suportados no servidor**:
  `bj240240`, `bj240320`, `bj320240`, `bj320320`, `bj360360`, `bj480480`, `bj640480`, `bj480640`, `bj640172`, `bj172640`, `bj800480`, `bj480800`, `bj854480`, `bj480854`, `bj960540`, `bj540960`, `bj960320`, `bj320960`, `bj1280480`, `bj4801280`, `bj1600720`, `bj1600720u`, `bj1600720l`, `bj1920462`, `bj4621920`, `bj1920480`, `bj4801920` (e seus equivalentes `zt*`).

### 8.3. Sistema de Categorias de Temas Online (`CheakWebFile`)
As miniaturas `.png` das galerias online ficam pré-instaladas localmente em `Data\Web\320240\` (ex: `0001a.png`, `0002b.png`) e são filtradas pelo sufixo do nome do arquivo em `CheakWebFile`:
- **Filtro `0` (Todos)**: Todos os arquivos `.png`.
- **Filtro `1` (`'a'`)**: Categoria A (Tech / Sci-Fi / Cyberpunk).
- **Filtro `2` (`'b'`)**: Categoria B (Anime / Personagens).
- **Filtro `3` (`'c'`)**: Categoria C (Natureza / Paisagens).
- **Filtro `4` (`'d'`)**: Categoria D (Minimalista / Dashboard).
- **Filtro `5` (`'e'`)**: Categoria E (Abstrações / Efeitos).
- **Filtro `6` (`'y'`)**: Categoria Y (Custom / Outros).
Quando o usuário clica em uma miniatura (ex: `0015a`), se `0015a.mp4` ainda não existir em `Data\Web\320240\`, `DownLoadFile` baixa `http://www.czhorde.cc/tr/bj320240/0015a.mp4` com buffer de `1 MB` (`1.048.576` bytes) e carrega no `UCVideoCut`!

---

## 9. Ferramentas Avançadas de Mídia, Captura e Telemetria

### 9.1. Recorte e Transcodificação de Vídeo via `ffmpeg.exe` (`UCVideoCut`)
O controle `TRCC.DCUserControl.UCVideoCut` permite abrir qualquer vídeo local ou baixado da nuvem, selecionar um trecho na timeline (`ucVideoTime1`), aplicar rotação/crop visual e converter para `Theme.zt`:
1. **Inspeção de Metadados (`GetVideoRatio`)**:
   ```cmd
   ffmpeg -i "{videoPath}" > "{tempDir}\log.txt" 2>&1
   ```
   Faz o parse do `log.txt` procurando o padrão `WxH` ao redor do caractere `'x'` para descobrir a proporção original do vídeo.
2. **Extração de Frame de Preview (`GetFramesImage`)**:
   ```cmd
   ffmpeg -display_rotation {angle} -ss {timeHHMMSSFF} -i "{videoPath}" -y -s {W}x{H} -frames:v 1 -f image2 "{outFile}"
   ```
3. **Extração de Sequência de Quadros (`CutConvertVideo` $\rightarrow$ `BmpToThemeFile`)**:
   ```cmd
   ffmpeg -display_rotation {angle} -ss {startTime} -t {duration} -i "{videoPath}" -y -r 24 -s {W}x{H} -f image2 "{tempDir}\%04d.bmp"
   ```
   Em seguida, `BmpToThemeFile` lê cada `%04d.bmp`, recorta a região de interesse (`Rectangle` de crop), codifica em JPEG (qualidade `95`) e empacota tudo no arquivo `Theme.zt` (com delay de `40` ms por quadro).

### 9.2. Espelhamento de Tela em Tempo Real ("Push Flow" — `UCTouPingXianShi` & `FormScreenshot`)
Quando `myMode == 16`:
- O usuário posiciona uma caixa de captura redimensionável (`FormScreenshot`) sobre qualquer região do desktop (ex: barra de status de um jogo, letra de música, vídeo do YouTube).
- A cada `4` ticks do timer (`TPXSCount == 4`), `FormCZTV` captura a região `(JpX * sfblJP, JpY * sfblJP, JpW * sfblJP, JpH * sfblJP)` usando `Graphics.CopyFromScreen`, redimensiona para `320×240` / `240×320`, compõe com a máscara (`01.png`) e sensores (`arrayXianshi`), e envia ao LCD!

### 9.3. Telemetria via `HWINFO.exe` e `shareMemory_SysInfo` (`UCSystemInfo`)
- `UCSystemInfo` cria/abre `MemoryMappedFile` `"shareMemory_SysInfo"` (`2.097.152` bytes) e executa `HWINFO.exe` oculto.
- `HWINFO.exe` popula a memória compartilhada com uma seção de cabeçalho de drives (`drive: ` e `s.m.a.r.t.: `) seguida por um documento **JSON** (iniciado em `'{'`) contendo objetos de sensores classificados por `"type":"temperature"`, `"type":"fan"`, `"type":"clock"`, `"type":"usage"`, `"type":"power"`, `"type":"other"`.
- Sensores específicos mapeados por nome exato em `UCSystemInfo.ReadSystemInfo`:
  - **CPU**: Temperatura (`CPU [°C]`), Uso (`Total CPU Usage [%]`), Clock (`MHz`), Potência (`CPU Package Power [W]`).
  - **GPU**: Temperatura, Uso, Clock, Potência (`Total Graphics Power (TGP)` / `GPU Power` / `GPU ASIC Power`).
  - **DRAM**: Temperatura (`SPD Hub Temperature`), Uso (`Physical Memory Load`), Clock (`Memory Clock`), Memory Used (`Physical Memory Used`), Timings (`Tcas`, `Trcd`, `Trp`, `Tras`, `Trc`, `Trfc`).
  - **Drives (NVMe/SSD)**: Temperatura (`Drive Temperature`), Atividade (`Total Activity`), Leitura (`Read Rate`), Escrita (`Write Rate`).
  - **Rede & Fans**: Taxas de Upload/Download (via `PerformanceCounter` `"Network Interface"`) e rotações RPM (`"type":"fan"`).

---

## 10. Estado Atual e Matriz de Validação (Código vs. Hardware)

Esta seção registra o estado consolidado do repositório **Open-TRCC** após a refatoração modular de transportes e auditoria estática completa dos binários originais. **Validação estática e testes unitários não substituem validação física em bancada**: apenas o **Frozen Warframe (`240×320` SPI/SCSI)** encontra-se disponível fisicamente neste ambiente. Um modelo da mesma linha ou com LCD/controlador e protocolo comprovadamente equivalentes pode ser usado como unidade representativa; um painel do mesmo tipo, mas com protocolo diferente, valida apenas imagem/renderização e características visuais, não o transporte USB. Toda equivalência precisa ser registrada junto ao resultado.

| Subsistema | Implementado e Verificado Estaticamente / Testes Unitários | Pendente (Validação Física em Hardware ou Servidor) |
| :--- | :--- | :--- |
| **SPI / Memória Compartilhada (`LcdDriver.cs`)** | Handshake `0xDC` em `153598..153599`, sincronismo no byte `[2]` e envio RGB565 para perfis `0x24`, `0x32`, `0x33`, `0x64` e `0x65`. **Operacional no hardware de referência Frozen Warframe (`0x32`).** | Validar fisicamente painéis SPI `0x24`, `0x64` e `0x65` quando disponíveis. |
| **SCSI Direto (`LcdDriver.cs`)** | Handshake `\xF5APIX`, CRC32 e 3 chunks `IOCTL_SCSI_PASS_THROUGH_DIRECT` (`0x4D014`) preservados integralmente para o Frozen Warframe `240×320`. | Confirmar em hardware outros modelos SPI antes de expandir o modo SCSI direto. |
| **USB HID `0416:5302` (`HighResHidPacketBuilder`, `HighResHidTransport`)** | Filtro `!("mi_01" && "kbd")`, init de `513`B (`0x04000896`), parse corrigido (`sub=resp[5]`, `pm=resp[6]`, serial 16B em `resp[21..37]`), headers de 20B/64B (JPEG e RGB565 BE com padding `640×172` -> `225.280`B), teto de firmware `< 450.000`B, fila assíncrona limitada (2 quadros) e bloqueio `UnsupportedVariant` para `pm/sub` desconhecidos. Coberto em `WatercoolerLcd.Core.Tests`. | **Validação física do transporte pendente**: requer unidade `0416:5302` ou modelo da mesma linha com LCD/controlador e protocolo comprovadamente equivalentes. Painel equivalente com protocolo diferente valida apenas apresentação visual. |
| **WinUSB Bulk (`USBLCDNEW.dll` v`2.3.0.0`)** | Mapeamento de perfis Bulk documentado separadamente em `LcdDeviceCatalog.TryGetBulkUsbProfile` (`87AD:70DB`, `0416:5302` Bulk, `0416:5406`, `0416:5408`, `0416:5409`); análise estática mostra workers distintos por PID, endpoints IN `0x81` e OUT `0x02`, sem um enquadramento comum confirmado para todos os modelos. | Coletar descritores e captura de uma unidade real; implementar e validar framing/handshake por perfil antes de habilitar escrita Bulk. |
| **Ultrawide `0418:5304` (`UltrawidePacketBuilder`, `UltrawideMonitorTransport`, `UltrawideDisplayWindow`)** | Detecção de presença HID `0418:5304` **sem jamais enviar bytes USB** (`SendDeviceData4 = nop` verificado no PE), escolha automática quando existe um monitor compatível e associação manual persistida em `Display e sistema` quando há várias telas `2560×720` / `720×2560`; janela WPF borderless fullscreen com posicionamento físico `SetWindowPos`, fila de apresentação limitada a um callback e estado `UnsupportedVariant` em caso de ausência/ambiguidade, sem fallback automático para outro transporte. | Projeção de frames pode ser visualmente validada em monitor Windows da resolução compatível; validação da presença e associação requer dongle `0418:5304` ou equivalente comprovado. Seleção de dongle individual pendente se mais de um HID estiver conectado. |
| **Renderização, Calibração e UI (`LcdRenderer.cs`, `MainWindow.xaml`)** | Shaders procedurais, máscaras vetoriais e sliders/limites de coordenadas totalmente proporcionais para qualquer canvas (`240×240` até `2560×720`), **Padrão de Calibração** embutido (bordas 1px, cantos coloridos, barras R/G/B/W, orientação `0°`), pausa de transmissão USB e exportação de diagnóstico JSON sem mídia pessoal. | Prosseguir iterativamente no refinamento de UX/organização visual conforme feedback do usuário. |
