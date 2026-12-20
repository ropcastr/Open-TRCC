using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace WatercoolerLcd.App;

public partial class App
{
    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["Open-TRCC"] = "Open-TRCC",
        ["  •  "] = "  •  ",
        ["30 FPS • 100%"] = "30 FPS • 100%",
        ["Painel universal Thermalright"] = "Thermalright Universal Dashboard",
        ["Medidor de °C"] = "Temperature gauge",
        ["Memória RAM"] = "RAM",
        ["Rotação em RPM"] = "Fan speed in RPM",
        ["Gráfico vivo"] = "Live graph",
        ["Curva histórica"] = "History curve",
        ["Relógio"] = "Clock",
        ["Travar posição na prévia"] = "Lock position in preview",
        ["↑ Subir"] = "↑ Move up",
        ["↓ Descer"] = "↓ Move down",
        ["Limpo e legível em retrato ou paisagem • Hora + 6 cartões"] = "Clean and readable in portrait or landscape • Clock + 6 cards",
        ["Frozen Warframe Mecha Pro"] = "Frozen Warframe Mecha Pro",
        ["Anéis duplos CPU/GPU + potência e moldura tática"] = "Dual CPU/GPU rings + power and tactical frame",
        ["Cyberpunk Night City"] = "Cyberpunk Night City",
        ["Minimalist Glass Dashboard"] = "Minimalist Glass Dashboard",
        ["Cartões translúcidos modernos de leitura rápida"] = "Modern translucent cards at a glance",
        ["Reactor Sparkline Monitor"] = "Reactor Sparkline Monitor",
        ["4 gráficos históricos ao vivo + memória"] = "4 live history graphs + memory",
        ["Synthwave Outrun 1984"] = "Synthwave Outrun 1984",
        ["Horizonte retrô animado com medidores neon"] = "Animated retro horizon with neon gauges",
        ["Dual Gauges Clássico"] = "Classic Dual Gauges",
        ["Fundo limpo ideal para vídeos ou GIFs próprios"] = "Clean background, ideal for your own videos or GIFs",
        ["0 encontrados"] = "0 found",
        ["Vídeo, GIF, foto ou efeito de fundo"] = "Video, GIF, photo, or background effect",
        ["Escolher vídeo, GIF ou imagem…"] = "Choose video, GIF, or image…",
        ["Caminho da mídia atual"] = "Current media path",
        ["Ajuste do conteúdo ao display"] = "Fit content to display",
        ["Proporcional Automático (Preencher tela)"] = "Auto proportion (fill screen)",
        ["Proporcional Automático (Caber inteiro)"] = "Auto proportion (fit entire image)",
        ["Auto (Tela)"] = "Auto (screen)",
        ["Adapta altura e largura proporcionalmente preenchendo a tela"] = "Scales proportionally to fill the screen",
        ["Só Largura"] = "Width only",
        ["Ajusta 100% na largura mantendo proporção"] = "Fits width while preserving aspect ratio",
        ["Só Altura"] = "Height only",
        ["Ajusta 100% na altura mantendo proporção"] = "Fits height while preserving aspect ratio",
        ["Enquadramento H / V:"] = "Horizontal / vertical framing:",
        ["Eixo X:"] = "X axis:",
        ["Eixo Y:"] = "Y axis:",
        ["Mídia Própria (Vídeo/GIF/Foto) ou Cor Sólida"] = "Custom media (video/GIF/photo) or solid color",
        ["Efeito: Núcleo Mecha"] = "Effect: Mecha Core",
        ["Efeito: Grade Cyberpunk 3D"] = "Effect: Cyberpunk 3D Grid",
        ["Efeito: Horizonte Synthwave"] = "Effect: Synthwave Horizon",
        ["Efeito: Chuva Digital Matrix"] = "Effect: Matrix Digital Rain",
        ["Efeito: Fibra de Carbono"] = "Effect: Carbon Fiber",
        ["MOLDURA & MÁSCARA SOBREPOSTA"] = "OVERLAY FRAME & MASK",
        ["Moldura: Mecha Tático"] = "Frame: Tactical Mecha",
        ["Moldura: Cantoneiras Cyberpunk"] = "Frame: Cyberpunk Corners",
        ["Moldura: Anéis Duplos"] = "Frame: Dual Rings",
        ["Moldura: Barra Superior Glass"] = "Frame: Glass Top Bar",
        ["Moldura: Grade Tática"] = "Frame: Tactical Grid",
        ["PNG..."] = "PNG...",
        ["Acabamento das bordas:"] = "Edge finish:",
        ["Chanfro industrial"] = "Industrial bevel",
        ["Recorte de Vídeo (FFmpeg) & Theme.zt"] = "Video trimming (FFmpeg) & Theme.zt",
        ["Início (seg):"] = "Start (sec):",
        ["Duração (seg):"] = "Duration (sec):",
        ["Aplicar Recorte ao Vídeo"] = "Apply video trim",
        ["Transmitir região da área de trabalho"] = "Stream desktop region",
        ["X (px):"] = "X (px):",
        ["Y (px):"] = "Y (px):",
        ["Centro 640×480"] = "Center 640×480",
        ["Pasta de resolução:"] = "Resolution folder:",
        ["Código da animação:"] = "Animation code:",
        ["0001a Sci-Fi"] = "0001a Sci-Fi",
        ["0002a Mecha"] = "0002a Mecha",
        ["0003a HUD"] = "0003a HUD",
        ["0001b Anime"] = "0001b Anime",
        ["0001c Paisagem"] = "0001c Landscape",
        ["0001e Abstrato"] = "0001e Abstract",
        ["320 × 240 px"] = "320 × 240 px",
        ["Simule telas diferentes ou siga o watercooler conectado"] = "Simulate different displays or follow the connected cooler",
        ["Auto (display conectado)"] = "Auto (connected display)",
        ["320 × 240 — Paisagem Padrão (Warframe)"] = "320 × 240 — Standard landscape (Warframe)",
        ["240 × 320 — Retrato"] = "240 × 320 — Portrait",
        ["240 × 240 — Quadrado Compacto"] = "240 × 240 — Compact square",
        ["320 × 320 — Quadrado Vision Pro"] = "320 × 320 — Vision Pro square",
        ["480 × 480 — Quadrado HD"] = "480 × 480 — HD square",
        ["1280 × 480 — Widescreen Compacto"] = "1280 × 480 — Compact widescreen",
        ["1600 × 720 — Widescreen HD"] = "1600 × 720 — HD widescreen",
        ["1920 × 462 — Panorâmico"] = "1920 × 462 — Panoramic",
        ["2560 × 720 — Ultrawide"] = "2560 × 720 — Ultrawide",
        ["Imã 5px"] = "5 px snap",
        ["X: -- | Y: --"] = "X: -- | Y: --",
        ["Posição do bloco e da imagem na prévia"] = "Position of the display and image in the preview",
        ["Girar conteúdo"] = "Rotate content",
        ["CPU"] = "CPU",
        ["-- °C • -- %"] = "-- °C • --%",
        ["-- MHz • -- W"] = "-- MHz • -- W",
        ["GPU"] = "GPU",
        ["RAM & SSD"] = "RAM & SSD",
        ["-- % (-- GB)"] = "--% (-- GB)",
        ["SSD: -- °C"] = "SSD: -- °C",
        ["REDE & USB"] = "NETWORK & USB",
        ["↓ 0 • ↑ 0 KB/s"] = "↓ 0 • ↑ 0 KB/s",
        ["Quadros: 0"] = "Frames: 0",
        ["Informação e formato visual"] = "Data and visual format",
        ["Gráfico em Tempo Real"] = "Real-time graph",
        ["Cartão Digital"] = "Digital card",
        ["Rótulo / Título:"] = "Label / title:",
        ["Unidade (°C, %, W):"] = "Unit (°C, %, W):",
        ["#00F0FF"] = "#00F0FF",
        ["#1E293B"] = "#1E293B",
        ["Cor secundária:"] = "Secondary color:",
        ["Cor automática por temperatura (Verde → Vermelho)"] = "Automatic temperature color (green → red)",
        ["FONTE, TAMANHO & ROTAÇÃO DO ELEMENTO"] = "FONT, SIZE & ELEMENT ROTATION",
        ["Segoe UI"] = "Segoe UI",
        ["Bahnschrift"] = "Bahnschrift",
        ["Consolas"] = "Consolas",
        ["Trebuchet MS"] = "Trebuchet MS",
        ["Arial Black"] = "Arial Black",
        ["Impact"] = "Impact",
        ["Verdana"] = "Verdana",
        ["Sombra legível"] = "Readable shadow",
        ["15 pt"] = "15 pt",
        ["Raio / Largura:"] = "Radius / width:",
        ["42 px"] = "42 px",
        ["Espessura / Alt.:"] = "Thickness / height:",
        ["6 px"] = "6 px",
        ["1.00x"] = "1.00x",
        ["0.5x"] = "0.5x",
        ["0.75x"] = "0.75x",
        ["1.0x"] = "1.0x",
        ["1.5x"] = "1.5x",
        ["2.0x"] = "2.0x",
        ["Ângulo do elemento:"] = "Element angle:",
        ["-5°"] = "-5°",
        ["+5°"] = "+5°",
        ["POSIÇÃO FINA (320 × 240 px)"] = "FINE POSITION (320 × 240 px)",
        ["160"] = "160",
        ["px"] = "px",
        ["-5"] = "-5",
        ["-1"] = "-1",
        ["Centro"] = "Center",
        ["+1"] = "+1",
        ["+5"] = "+5",
        ["120"] = "120",
        ["Conecte o cabo USB ou edite livremente na prévia."] = "Connect the USB cable or edit freely in the preview.",
        ["Ativar Padrão de Calibração"] = "Enable calibration pattern",
        ["Restaurar Tema Padrão"] = "Restore default theme",
        ["30 FPS"] = "30 FPS",
        ["Transporte Avançado & Diagnóstico"] = "Advanced transport & diagnostics",
        ["Modo de comunicação:"] = "Communication mode:",
        ["Automático [Recomendado]"] = "Automatic [Recommended]",
        ["Forçar USB HID (0416:5302)"] = "Force USB HID (0416:5302)",
        ["Forçar Ultrawide (0418:5304)"] = "Force ultrawide (0418:5304)",
        ["Monitor de saída do ultrawide 0418:5304"] = "Ultrawide 0418:5304 output monitor",
        ["Exportar Diagnóstico (.json)"] = "Export diagnostics (.json)",
        ["Open-TRCC Studio • Thermalright LCD"] = "Open-TRCC Studio • Thermalright LCD",
        ["ESTÚDIO"] = "STUDIO",
        ["Estúdio visual para displays Thermalright"] = "Visual studio for Thermalright displays",
        ["Seu trabalho é restaurado automaticamente na próxima abertura. Exporte um pacote Open-TRCC com mídias incluídas ou um arquivo JSON."] = "Your work is restored automatically the next time you open the app. Export an Open-TRCC package with media included or a JSON file.",
        ["Tema:"] = "Theme:",
        ["Não exportado"] = "Not exported",
        ["Estado atual da conexão USB com o watercooler"] = "Current USB connection status",
        ["Procurando display..."] = "Searching for display...",
        ["Pausar USB"] = "Pause USB",
        ["Calibração"] = "Calibration",
        ["Exibir mira e barras RGB para testar alinhamento físico"] = "Show a crosshair and RGB bars to check physical alignment",
        ["↶ Desfazer"] = "↶ Undo",
        ["Desfazer (Ctrl+Z)"] = "Undo (Ctrl+Z)",
        ["↷ Refazer"] = "↷ Redo",
        ["Refazer (Ctrl+Y)"] = "Redo (Ctrl+Y)",
        ["Abrir..."] = "Open...",
        ["Abrir pacote Open-TRCC ou tema JSON"] = "Open an Open-TRCC package or JSON theme",
        ["Salvar Tema"] = "Save Theme",
        ["Exportar pacote Open-TRCC ou JSON (Ctrl+S)"] = "Export an Open-TRCC package or JSON (Ctrl+S)",
        ["Bandeja"] = "Tray",
        ["Minimizar para a bandeja do Windows"] = "Minimize to the Windows system tray",
        ["Elementos"] = "Elements",
        ["O que vai no seu display?"] = "What goes on your display?",
        ["Clique para adicionar • arraste para posicionar"] = "Click to add • drag to position",
        ["Temp. CPU"] = "CPU Temp.",
        ["Temp. GPU"] = "GPU Temp.",
        ["Uso do sistema"] = "System usage",
        ["Carga CPU / GPU (%)"] = "CPU / GPU load (%)",
        ["Uso e capacidade (%)"] = "Usage and capacity",
        ["Bomba / fans"] = "Pump / fans",
        ["Hora atual"] = "Current time",
        ["Texto livre"] = "Free text",
        ["Nome ou frase"] = "Name or phrase",
        ["Camadas no display"] = "Display layers",
        ["0 elementos"] = "0 elements",
        ["+ Novo"] = "+ New",
        ["Duplicar"] = "Duplicate",
        ["Duplicar selecionado (Ctrl+D)"] = "Duplicate selected (Ctrl+D)",
        ["Excluir"] = "Delete",
        ["Remover selecionado (Delete)"] = "Remove selected (Delete)",
        ["Ocultar"] = "Hide",
        ["Mostrar ou ocultar camada"] = "Show or hide layer",
        ["Bloquear"] = "Lock",
        ["Temas"] = "Themes",
        ["Temas prontos"] = "Ready-made themes",
        ["Escolha uma base e personalize"] = "Choose a starting point and customize it",
        ["Painel Universal Thermalright"] = "Thermalright Universal Dashboard",
        ["Grade 3D neon, medidores circulares e barras"] = "Neon 3D grid, circular gauges and bars",
        ["IMPORTAR & EXPORTAR ARQUIVOS"] = "IMPORT & EXPORT FILES",
        ["Salvar .json"] = "Save .json",
        ["Abrir .json"] = "Open .json",
        ["Importar .tr / .lzt"] = "Import .tr / .lzt",
        ["Exportar .tr"] = "Export .tr",
        ["Alternar temas automaticamente"] = "Rotate themes automatically",
        ["Trocar a cada:"] = "Switch every:",
        ["15 segundos"] = "15 seconds",
        ["Temas legados do TRCC oficial"] = "Official TRCC legacy themes",
        ["Aplicar Pasta"] = "Apply folder",
        ["Atualizar"] = "Refresh",
        ["Abrir config1.dc manualmente..."] = "Open config1.dc manually...",
        ["Fundo"] = "Background",
        ["Limpar"] = "Clear",
        ["Adaptar Somente pela Largura"] = "Fit by width only",
        ["Adaptar Somente pela Altura"] = "Fit by height only",
        ["Esticar na Largura e Altura"] = "Stretch to width and height",
        ["Centralizar"] = "Center",
        ["Ou escolha um efeito animado integrado:"] = "Or choose a built-in animated effect:",
        ["Cor de fundo:"] = "Background color:",
        ["Cor de destaque:"] = "Accent color:",
        ["Repetir vídeo/animação em loop"] = "Loop video/animation",
        ["Sem máscara sobreposta"] = "No overlay mask",
        ["PNG Transparente Personalizado"] = "Custom transparent PNG",
        ["Opacidade da moldura:"] = "Frame opacity:",
        ["Sem borda externa"] = "No outer border",
        ["Cantos arredondados"] = "Rounded corners",
        ["Exportar como Theme.zt"] = "Export as Theme.zt",
        ["Galeria"] = "Gallery",
        ["Espelhar a tela do PC ao vivo"] = "Mirror the PC screen live",
        ["Largura:"] = "Width:",
        ["Altura:"] = "Height:",
        ["Tela Inteira"] = "Full screen",
        ["Galeria Thermalright online"] = "Online Thermalright gallery",
        ["Baixar Vídeo (.mp4)"] = "Download video (.mp4)",
        ["Baixar Tema (.tr)"] = "Download theme (.tr)",
        ["Pronto para buscar na nuvem."] = "Ready to search the cloud.",
        ["Prévia do display"] = "Display preview",
        ["Clique, arraste e ajuste direto na prévia"] = "Click, drag, and edit directly in the preview",
        ["Grade"] = "Grid",
        ["Ajustar"] = "Fit",
        ["Girar display"] = "Rotate display",
        ["Gira a imagem renderizada na tela e enviada ao USB"] = "Rotates the rendered image sent over USB",
        ["Editar elemento"] = "Edit element",
        ["Elemento:"] = "Element:",
        ["Sensor exibido:"] = "Displayed sensor:",
        ["Estilo do medidor:"] = "Gauge style:",
        ["Medidor Circular (Arco)"] = "Circular gauge (arc)",
        ["Barra de Progresso"] = "Progress bar",
        ["Texto Limpo"] = "Clean text",
        ["Anel Duplo (Temp + Uso %)"] = "Dual ring (temp + usage %)",
        ["Texto personalizado (para Texto Livre):"] = "Custom text (for free text):",
        ["Cores do elemento"] = "Element colors",
        ["Cor principal:"] = "Primary color:",
        ["Ciano"] = "Cyan",
        ["Azul"] = "Blue",
        ["Rosa"] = "Pink",
        ["Amarelo"] = "Yellow",
        ["Verde"] = "Green",
        ["Roxo"] = "Purple",
        ["Laranja"] = "Orange",
        ["Branco"] = "White",
        ["Negrito"] = "Bold",
        ["Tamanho da fonte:"] = "Font size:",
        ["Escala geral:"] = "Overall scale:",
        ["Horizontal (X):"] = "Horizontal (X):",
        ["Vertical (Y):"] = "Vertical (Y):",
        ["Display e sistema"] = "Display & system",
        ["Reconectar Display USB"] = "Reconnect USB display",
        ["Pausar Envio ao Hardware"] = "Pause hardware output",
        ["Brilho e fluidez"] = "Brightness and performance",
        ["Brilho da tela:"] = "Screen brightness:",
        ["Taxa de quadros (FPS alvo):"] = "Frame rate (target FPS):",
        ["Iniciar minimizado na bandeja com o Windows"] = "Start minimized to tray with Windows",
        ["SCSI Pass-Through Direto (Admin)"] = "Direct SCSI Pass-Through (Admin)",
        ["Atualizar lista de monitores"] = "Refresh monitor list",
        ["Inverter bytes RGB565 (Big-Endian)"] = "Swap RGB565 bytes (big-endian)",
        ["Aguardando telemetria..."] = "Waiting for telemetry...",
        ["Idioma / Language"] = "Language / Idioma",
        ["Português (Brasil)"] = "Português (Brasil)",
        ["English (United States)"] = "English (United States)",
        ["Não foi possível iniciar o Open-TRCC:"] = "Open-TRCC could not start:",
        ["Detalhes gravados em:"] = "Details saved to:",
        ["Open-TRCC — Erro na Inicialização"] = "Open-TRCC — Startup Error",
        ["Display não conectado"] = "Display not connected",
        ["Nenhum dispositivo Thermalright compatível respondeu ao handshake SCSI."] = "No compatible Thermalright device responded to the SCSI handshake.",
        ["O auxiliar USBLCD.exe não foi encontrado ao lado do Open-TRCC. Clique em Reconectar para tentar o transporte SCSI integrado."] = "The USBLCD.exe helper was not found next to Open-TRCC. Click Reconnect to try the built-in SCSI transport.",
        ["O auxiliar USBLCD.exe não foi encontrado ao lado do Open-TRCC.\n\nDeseja tentar o transporte SCSI integrado? O Windows pedirá elevação e o Open-TRCC será reaberto como administrador."] = "The USBLCD.exe helper was not found next to Open-TRCC.\n\nWould you like to try the built-in SCSI transport? Windows will request elevation and reopen Open-TRCC as administrator.",
        ["Auxiliar USB legado não encontrado"] = "Legacy USB helper not found",
        ["Não foi possível localizar o executável do Open-TRCC."] = "Could not locate the Open-TRCC executable.",
        ["Não foi possível reabrir o Open-TRCC com elevação:"] = "Could not relaunch Open-TRCC with elevation:",
        ["Falha ao reconectar o display:"] = "Failed to reconnect the display:",
        ["Erro ao alternar modo de comunicação:"] = "Could not change the communication mode:",
        ["O modo SCSI Pass-Through Direto exige abrir o Open-TRCC como Administrador para acessar volumes físicos (\\\\.\\X:).\n\nMantendo o modo Automático recomendado."] = "Direct SCSI Pass-Through requires running Open-TRCC as administrator to access physical volumes (\\\\.\\X:).\n\nKeeping the recommended Automatic mode.",
        ["Permissão de Administrador Necessária"] = "Administrator permission required",
        ["Dispositivo"] = "Device",
        ["Dispositivo detectado com bloqueio preventivo"] = "Device detected; communication blocked as a precaution",
        ["Verificando comunicação com o display…"] = "Checking display communication…",
        ["O driver iniciou e aguarda confirmação do modelo pelo cabo USB."] = "The transport started and is waiting to identify the model over USB.",
        ["Falha de comunicação com o display"] = "Display communication failed",
        ["Verifique o cabo USB e clique em Reconectar Display USB."] = "Check the USB cable and click Reconnect USB display.",
        ["Modo de criação local (nenhum display USB ativo)"] = "Local creation mode (no USB display active)",
        ["Você pode criar, pré-visualizar e salvar temas normalmente. Ao conectar o USB, o envio iniciará sozinho."] = "You can create, preview, and save themes as usual. Output starts automatically when USB is connected.",
        ["Retomar USB"] = "Resume USB",
        ["Retomar Envio ao Hardware"] = "Resume hardware output",
        ["Abrir Open-TRCC"] = "Open Open-TRCC",
        ["Girar Tela 90°"] = "Rotate display 90°",
        ["Próximo Tema Pronto"] = "Next ready-made theme",
        ["Sair do Open-TRCC"] = "Exit Open-TRCC",
        ["Envio pausado • "] = "Output paused • ",
        ["Transmitindo ao vivo • "] = "Streaming live • ",
        ["Display identificado e pronto • "] = "Display identified and ready • ",
        ["Verifique a conexão USB e tente novamente."] = "Check the USB connection and try again.",
        ["CPU — Temperatura (°C)"] = "CPU — Temperature (°C)",
        ["GPU — Temperatura (°C)"] = "GPU — Temperature (°C)",
        ["CPU — Uso (%)"] = "CPU — Usage (%)",
        ["GPU — Uso (%)"] = "GPU — Usage (%)",
        ["RAM — Uso (%)"] = "RAM — Usage (%)",
        ["RAM — Usada (GB)"] = "RAM — Used (GB)",
        ["CPU — Clock (MHz)"] = "CPU — Clock (MHz)",
        ["GPU — Clock (MHz)"] = "GPU — Clock (MHz)",
        ["CPU — Potência (W)"] = "CPU — Power (W)",
        ["GPU — Potência (W)"] = "GPU — Power (W)",
        ["CPU — Tensão (V)"] = "CPU — Voltage (V)",
        ["GPU — HotSpot (°C)"] = "GPU — Hotspot (°C)",
        ["GPU — Uso VRAM (%)"] = "GPU — VRAM usage (%)",
        ["Cooler — Fan CPU (RPM)"] = "Cooler — CPU fan (RPM)",
        ["Watercooler — Bomba (RPM)"] = "Water cooler — Pump (RPM)",
        ["GPU — Fan (RPM)"] = "GPU — Fan (RPM)",
        ["SSD/NVMe — Temperatura (°C)"] = "SSD/NVMe — Temperature (°C)",
        ["SSD/NVMe — Atividade (%)"] = "SSD/NVMe — Activity (%)",
        ["SSD/NVMe — Leitura (MB/s)"] = "SSD/NVMe — Read (MB/s)",
        ["SSD/NVMe — Escrita (MB/s)"] = "SSD/NVMe — Write (MB/s)",
        ["Rede — Download (KB/s)"] = "Network — Download (KB/s)",
        ["Rede — Upload (KB/s)"] = "Network — Upload (KB/s)",
        ["Relógio — Hora (HH:mm)"] = "Clock — Time (HH:mm)",
        ["Relógio — Hora (HH:mm:ss)"] = "Clock — Time (HH:mm:ss)",
        ["Calendário — Data (dd/MM/yyyy)"] = "Calendar — Date (MM/dd/yyyy)",
        ["Texto Livre Customizado"] = "Custom free text",
        ["Open-TRCC Studio • Thermalright LCD • Prévia offline"] = "Open-TRCC Studio • Thermalright LCD • Offline preview",
        ["Prévia local • USB desativado"] = "Local preview • USB disabled",
        ["Prévia Local • "] = "Local preview • ",
        [" • Brilho "] = " • Brightness ",
        ["Open-TRCC • Thermalright LCD Studio"] = "Open-TRCC • Thermalright LCD Studio",
        ["Rodando na bandeja do sistema."] = "Running in the system tray."
    };

    static App()
    {
        var additions = new (string Portuguese, string English)[]
        {
            ("elemento", "element"), ("elementos", "elements"), ("Mostrar", "Show"), ("Desbloquear", "Unlock"),
            ("POSIÇÃO FINA ({0} × {1} px)", "FINE POSITION ({0} × {1} px)"),
            ("quadros enviados ao display.", "frames sent to the display."), (" segundos", " seconds"), ("{0} encontrados", "{0} found"),
            ("Nenhuma pasta legada encontrada automaticamente", "No legacy theme folder found automatically"),
            ("Baixando vídeo '{0}.mp4' ({1})...", "Downloading video '{0}.mp4' ({1})..."),
            ("Baixando tema '{0}.tr' ({1})...", "Downloading theme '{0}.tr' ({1})..."),
            ("O pacote .tr foi baixado, mas possui estrutura não reconhecida.", "The .tr package was downloaded, but its structure is not recognized."),
            ("Desativar Padrão de Calibração", "Disable calibration pattern"), ("Calibração: ON", "Calibration: ON"),
            ("Automático (só quando houver uma tela compatível)", "Automatic (only when a compatible display is available)"),
            ("Saída salva indisponível", "Saved output unavailable"),
            ("Nenhum monitor 2560 × 720 ou 720 × 2560 foi detectado.", "No 2560 × 720 or 720 × 2560 monitor was detected."),
            ("A saída salva não está conectada. Escolha outra tela ou use Automático.", "The saved output is disconnected. Choose another display or use Automatic."),
            ("Há mais de uma tela compatível. Escolha onde o LCD está conectado.", "More than one compatible display was found. Choose where the LCD is connected."),
            ("A seleção fica salva neste computador e é validada ao reconectar.", "This selection is saved on this computer and checked when reconnecting."),
            ("Salvar Tema do Display (.json)", "Save display theme (.json)"), ("Abrir Tema (.json)", "Open theme (.json)"),
            ("Exportar Tema", "Export Theme"), ("Abrir Tema", "Open Theme"),
            ("Pacote Open-TRCC com mídias (*.otrcc)|*.otrcc|Arquivo de Tema JSON (*.json)|*.json", "Open-TRCC package with media (*.otrcc)|*.otrcc|JSON theme file (*.json)|*.json"),
            ("Temas Open-TRCC e JSON (*.otrcc;*.json)|*.otrcc;*.json|Pacote Open-TRCC (*.otrcc)|*.otrcc|Arquivo de Tema JSON (*.json)|*.json", "Open-TRCC and JSON themes (*.otrcc;*.json)|*.otrcc;*.json|Open-TRCC package (*.otrcc)|*.otrcc|JSON theme file (*.json)|*.json"),
            ("Não foi possível exportar o tema:", "Could not export theme:"), ("Não foi possível abrir o tema:", "Could not open theme:"),
            ("Tema JSON salvo junto com a pasta de mídias .assets.", "JSON theme saved with its .assets media folder."),
            ("Escolha a extensão .otrcc ou .json para exportar o tema.", "Choose the .otrcc or .json extension to export the theme."),
            ("Importar Pacote de Tema Thermalright (.tr / .lzt)", "Import Thermalright theme package (.tr / .lzt)"),
            ("Pacotes de Tema Thermalright (*.tr;*.lzt)|*.tr;*.lzt|Todos os Arquivos (*.*)|*.*", "Thermalright theme packages (*.tr;*.lzt)|*.tr;*.lzt|All files (*.*)|*.*"),
            ("Exportar Pacote de Tema (.tr)", "Export theme package (.tr)"),
            ("Pacote de Tema Thermalright (*.tr)|*.tr", "Thermalright theme package (*.tr)|*.tr"),
            ("Selecionar config1.dc de uma pasta de tema TRCC", "Select config1.dc from a TRCC theme folder"),
            ("Configuração de Tema TRCC (config1.dc;*.dc)|config1.dc;*.dc", "TRCC theme configuration (config1.dc;*.dc)|config1.dc;*.dc"),
            ("Escolher Vídeo, GIF, Animação .zt ou Imagem de Fundo", "Choose video, GIF, .zt animation, or background image"),
            ("Todas as Mídias (*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.webp)|*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.jpeg;*.webp|Animação Thermalright (*.zt)|*.zt|Vídeos (*.mp4;*.mkv;*.avi;*.mov;*.webm)|*.mp4;*.mkv;*.avi;*.mov;*.webm|GIF Animado (*.gif)|*.gif|Imagens (*.png;*.jpg;*.webp)|*.png;*.jpg;*.jpeg;*.webp", "All media (*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.webp)|*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.jpeg;*.webp|Thermalright animation (*.zt)|*.zt|Videos (*.mp4;*.mkv;*.avi;*.mov;*.webm)|*.mp4;*.mkv;*.avi;*.mov;*.webm|Animated GIF (*.gif)|*.gif|Images (*.png;*.jpg;*.webp)|*.png;*.jpg;*.jpeg;*.webp"),
            ("Exportar Animação como Theme.zt", "Export animation as Theme.zt"), ("Animação Thermalright (Theme.zt;*.zt)|Theme.zt;*.zt", "Thermalright animation (Theme.zt;*.zt)|Theme.zt;*.zt"),
            ("Escolher Máscara PNG Transparente", "Choose transparent PNG mask"), ("Imagem PNG Transparente (*.png)|*.png", "Transparent PNG image (*.png)|*.png"),
            ("Exportar Diagnóstico Técnico (.json)", "Export technical diagnostics (.json)"), ("Relatório JSON (*.json)|*.json", "JSON report (*.json)|*.json"),
            ("Falha ao associar a saída ultrawide ao monitor selecionado:", "Failed to associate the ultrawide output with the selected monitor:"),
            ("Saída Ultrawide", "Ultrawide output"), ("Não foi possível abrir o arquivo solto:", "Could not open the dropped file:"), ("Arquivo", "File"),
            ("Tema salvo com sucesso!", "Theme saved successfully!"), ("Tema Salvo", "Theme saved"), ("Erro ao ler JSON:", "Could not read JSON:"),
            ("Pacote '{0}' importado e adaptado à sua tela!\nArquivos extraídos em: {1}", "Package '{0}' imported and adapted to your display!\nFiles extracted to: {1}"),
            ("Importação Concluída", "Import complete"), ("O arquivo selecionado não pôde ser lido como um pacote .tr válido.", "The selected file could not be read as a valid .tr package."),
            ("Erro na Importação", "Import error"), ("Pacote .tr exportado com sucesso!", ".tr package exported successfully!"), ("Exportação .tr", ".tr export"),
            ("Não foi possível ler o arquivo config1.dc selecionado.", "Could not read the selected config1.dc file."),
            ("Escolha primeiro um arquivo de vídeo ou GIF.", "Choose a video or GIF file first."),
            ("Carregue primeiro um vídeo MP4, GIF ou foto no plano de fundo para exportá-lo como Theme.zt.", "Load an MP4 video, GIF, or photo as the background before exporting it as Theme.zt."),
            ("Sem Mídia Carregada", "No media loaded"), ("Arquivo '{0}' exportado com sucesso ({1} frames)!", "File '{0}' exported successfully ({1} frames)!"),
            ("Exportação Concluída", "Export complete"), ("Diagnóstico exportado com sucesso (sem imagens ou mídias pessoais):", "Diagnostics exported successfully (no images or personal media):"),
            ("Diagnóstico Exportado", "Diagnostics exported"), ("Erro ao salvar diagnóstico:", "Could not save diagnostics:"),
            ("Existem edições não salvas no tema atual. Deseja restaurar o tema padrão mesmo assim? (Você ainda poderá clicar em Desfazer.)", "The current theme has unsaved changes. Restore the default theme anyway? (You can still click Undo.)"),
            ("Centralizar horizontalmente (", "Center horizontally ("), ("Centralizar verticalmente (", "Center vertically ("),
            ("O aplicativo continua ativo na bandeja do sistema.", "The app is still running in the system tray."),
            ("Quadros enviados:", "Frames sent:"),
            ("Girar conteúdo 90°", "Rotate content 90°"),
            ("A resolução atual da tela ({0} × {1}) não possui pasta dedicada conhecida no catálogo online. Escolha abaixo uma pasta compatível para baixar o recurso — o formato da sua tela será preservado.", "The current display resolution ({0} × {1}) does not have a dedicated folder in the online catalog. Choose a compatible folder below — your display aspect will be preserved."),
            ("Clique para escolher uma cor visualmente", "Click to pick a color visually"),
            ("Nenhum elemento selecionado — clique em um elemento na prévia ou escolha um na lista à esquerda para editar cor, fonte e tamanho.", "No element selected — click an element in the preview or choose one from the list on the left to edit color, font, and size."),
            ("Raio do anel:", "Ring radius:"),
            ("Espessura do arco:", "Arc thickness:"),
            ("Largura:", "Width:"),
            ("Altura:", "Height:"),
            ("Apagar display ao bloquear a sessão do Windows (Win+L)", "Turn off display when Windows session locks (Win+L)"),
            ("Temperatura de CPU e rotação de fans exigem permissão de Administrador no Windows.", "CPU temperature and fan RPM sensors require Administrator privileges on Windows."),
            ("Reabrir como Administrador", "Relaunch as Administrator"),
            ("Tema salvo na galeria!", "Theme saved to gallery!"),
            ("Tema .otrcc exportado!", ".otrcc theme exported!"),
            ("Tema exportado com sucesso!", "Theme exported successfully!"),
            ("Diagnóstico exportado com sucesso!", "Diagnostics exported successfully!"),
            ("Dispositivo USB desconectado ou ponte SPI sem resposta.", "USB device disconnected or SPI bridge unresponsive."),
            ("Falha de comunicação SCSI; reconexão necessária.", "SCSI communication failure; reconnection required."),
            ("🔒 Clique p/ ativar °C e W (Admin)", "🔒 Click to enable °C & W (Admin)"),
            ("Seletor de Cores", "Color Picker"),
            ("Cores em uso no tema", "Theme colors"),
            ("Cores do fundo atual", "Current background colors"),
            ("Extrair do fundo", "Extract from background"),
            ("Cancelar", "Cancel"),
            ("Aplicar Cor", "Apply Color"),
            ("Automático", "Automatic"),
            ("Troca automática por jogo / app", "Auto-switch by game / app"),
            ("Processo do jogo ou app (ex: cs2):", "Game or app process (e.g. cs2):"),
            ("Vincular tema atual", "Bind current theme"),
            ("Remover regra", "Remove rule"),
            ("Duração detectada:", "Detected duration:"),
            ("Esq", "Left"),
            ("Dir", "Right"),
            ("Topo", "Top"),
            ("Base", "Bottom"),
            ("Apagar display quando o monitor desligar por inatividade", "Turn off display when monitor sleeps for inactivity"),
            ("Sensores & Alerta Térmico", "Sensors & Thermal Alert"),
            ("GPU preferida:", "Preferred GPU:"),
            ("Bomba (AIO Pump):", "Pump (AIO Pump):"),
            ("Fan da CPU:", "CPU Fan:"),
            ("SSD / NVMe:", "SSD / NVMe:"),
            ("Atualizar sensores", "Refresh sensors"),
            ("Pulsar borda vermelha ao atingir temperatura crítica", "Pulse red border on critical temperature"),
            ("Limite CPU (°C):", "CPU threshold (°C):"),
            ("Limite GPU (°C):", "GPU threshold (°C):"),
            ("Bem-vindo ao Open-TRCC Studio", "Welcome to Open-TRCC Studio"),
            ("Configure rapidamente seu display em poucos segundos:", "Quickly set up your display in a few seconds:"),
            ("Idioma / Language:", "Language:"),
            ("Orientação física do bloco LCD:", "Physical LCD block orientation:"),
            ("Paisagem Padrão (0°)", "Standard Landscape (0°)"),
            ("Retrato (90°)", "Portrait (90°)"),
            ("Retrato Invertido (270°)", "Inverted Portrait (270°)"),
            ("Iniciar com o Windows com sensores completos (CPU °C e W)", "Start with Windows with full sensors (CPU °C & W)"),
            ("Pular", "Skip"),
            ("Aplicar e Começar", "Apply & Start"),
            ("Elemento copiado (Ctrl+V para colar).", "Element copied (Ctrl+V to paste)."),
            ("Informe o nome do processo (ex: cs2).", "Enter the process name (e.g. cs2)."),
            ("Regra automática salva!", "Auto-switch rule saved!"),
            ("Inicialização com o Windows", "Windows Startup"),
            ("Abrir Log de Desconexões USB", "Open USB Disconnect Log")
        };
        foreach (var item in additions)
            English.TryAdd(item.Portuguese, item.English);

        foreach (var pair in English)
        {
            ReversePortuguese.TryAdd(pair.Value, pair.Key);
        }
        ReversePortuguese["Center"] = "Centro";
    }

    private static readonly Dictionary<string, string> ReversePortuguese = new(StringComparer.Ordinal);
    private static readonly DependencyProperty SourceTextProperty = DependencyProperty.RegisterAttached(
        "SourceText", typeof(string), typeof(App), new PropertyMetadata(null));
    private static readonly DependencyProperty SourceToolTipProperty = DependencyProperty.RegisterAttached(
        "SourceToolTip", typeof(string), typeof(App), new PropertyMetadata(null));

    public static string CurrentLanguage { get; private set; } = "pt-BR";

    public static string Translate(string portuguese)
    {
        if (string.IsNullOrEmpty(portuguese)) return portuguese;
        if (CurrentLanguage == "en-US")
            return English.TryGetValue(portuguese, out string? translated) ? translated : portuguese;
        return ReversePortuguese.TryGetValue(portuguese, out string? original) ? original : portuguese;
    }

    public static void SetLanguage(string language)
    {
        CurrentLanguage = language == "en-US" ? "en-US" : "pt-BR";
        var culture = CultureInfo.GetCultureInfo(CurrentLanguage);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    public static void ApplyLocalization(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        Apply(root);

        static string GetOrStoreSource(DependencyObject target, DependencyProperty prop, string current)
        {
            if (target.GetValue(prop) is string stored && !string.IsNullOrEmpty(stored))
            {
                return stored;
            }
            string canonical = ReversePortuguese.TryGetValue(current, out string? pt) ? pt : current;
            target.SetValue(prop, canonical);
            return canonical;
        }

        void Apply(DependencyObject node)
        {
            if (!seen.Add(node)) return;
            switch (node)
            {
                case Window window:
                    window.Title = Translate(GetOrStoreSource(window, SourceTextProperty, window.Title));
                    break;
                case TextBlock text when text.GetBindingExpression(TextBlock.TextProperty) == null:
                    text.Text = Translate(GetOrStoreSource(text, SourceTextProperty, text.Text));
                    break;
                case ContentControl control when control.GetBindingExpression(ContentControl.ContentProperty) == null && control.Content is string content:
                    control.Content = Translate(GetOrStoreSource(control, SourceTextProperty, content));
                    break;
            }
            if (node is HeaderedContentControl headered && headered.Header is string header)
                headered.Header = Translate(GetOrStoreSource(headered, SourceTextProperty, header));
            if (node is FrameworkElement element && element.ToolTip is string tip)
                element.ToolTip = Translate(GetOrStoreSource(element, SourceToolTipProperty, tip));
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependencyChild) Apply(dependencyChild);
            if (node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
            {
                int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < count; i++) Apply(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
            }
        }
    }

    public static string GetSystemLanguage()
        => CultureInfo.CurrentUICulture.Name.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? "pt-BR" : "en-US";

    public static string LoadSavedLanguage()
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Open-TRCC", "user-preferences.json");
            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.TryGetProperty("LanguageCode", out var value) || document.RootElement.TryGetProperty("languageCode", out value))
                {
                    string? code = value.GetString();
                    if (code is "pt-BR" or "en-US") return code;
                }
            }
        }
        catch { }
        return GetSystemLanguage();
    }
}
