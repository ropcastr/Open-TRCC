# Redesign Estético e Profissional da UI (Anti-Slop Audit) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Transformar a interface do Thermalright Frozen Warframe LCD Studio Pro de um visual com "tells" de template/IA (emojis na navegação, cards de telemetria em arco-íris, botões saturados soltos e bordas de neon) em um estúdio de hardware de alta precisão e nível de produto comercial (estilo *Teenage Engineering* / *Apple Pro Tools* / *NZXT CAM*), em total conformidade com a skill `design-taste-frontend` (`references/app-screens.md`).

**Architecture:** Refatorar o XAML de [`MainWindow.xaml`](file:///c:/Users/dasmi/OneDrive/Documents/Antigravity/TRCCCAP/src/WatercoolerLcd.App/MainWindow.xaml) e a lógica de apresentação em [`MainWindow.xaml.cs`](file:///c:/Users/dasmi/OneDrive/Documents/Antigravity/TRCCCAP/src/WatercoolerLcd.App/MainWindow.xaml.cs). O motor funcional (4 camadas, SCSI direto, sincronização tear-free e manipulação de widgets no canvas) permanece 100% intacto, enquanto a camada de apresentação recebe: (1) purga de emojis na moldura, (2) paleta de chrome neutra com cor apenas nos dados reais, (3) carcaça industrial simulando o bloco de bomba do watercooler físico, (4) controles de posicionamento/rotação em *Segmented Toolbars* unificadas e (5) cards de telemetria neutros com alertas térmicos estritamente semânticos.

**Tech Stack:** C# 13, .NET 9.0 Windows Desktop, WPF (Windows Presentation Foundation), SkiaSharp, LibreHardwareMonitor.

**Spec:** Baseado na auditoria realizada com a skill `design-taste-frontend` (`C:\Users\dasmi\.agents\skills\design-taste-frontend\references\app-screens.md`).

## Global Constraints

- **Regra de Ouro da Cor:** A cor vibrante pertence aos dados (display LCD de 320×240) e aos alertas críticos, nunca à moldura (*chrome*). O *chrome* da aplicação deve manter menos de 3% de pixels coloridos saturados.
- **Proibição de Emojis em Chrome:** Zero emojis em abas de navegação, cabeçalhos, títulos de seções e botões de ação. Tipografia e ícones vetoriais sutis assumem a função comunicativa.
- **Paleta de Superfície:** Fundo geral em preto puro/neutro profundo (`#0A0E17`), superfícies de painéis em `#0F172A` e bordas estruturais em 1px `#1E293B` a `#26334D`.
- **Escala Tipográfica Disciplinada:** Máximo de 4 tamanhos de fonte em toda a interface: 11px (labels/meta), 13px (corpo/inputs/botões), 15px (títulos de bloco/valores de telemetria) e 18px (cabeçalho da janela).
- **Sem Quebra de Funcionalidade:** Todos os manipuladores de evento (`Click`, `ValueChanged`, `MouseLeftButtonDown`, `MouseRightButtonDown`, etc.) devem permanecer exatamente conectados com seus métodos existentes no code-behind.

## Review Focus

1. **Integridade dos Controles de Nudge e Ângulo:** Garantir que a transformação dos botões em *Segmented Toolbar* mantenha as tags corretas (`X:-5`, `X:Center`, `0`, `45`, etc.) e o disparo do evento `RefreshPreviewImmediate()`.
2. **Preservação das Coordenadas do Canvas:** A mudança estética na moldura do watercooler não pode alterar as dimensões internas do `Viewbox` ou da imagem (`320×240`), para não afetar a precisão milimétrica do mapeamento do mouse.
3. **Legibilidade e Contraste WCAG 4.5:1:** Todos os textos secundários e metadados devem manter contraste seguro sobre os painéis escuros (mínimo de `#94A3B8` sobre `#0F172A`).
4. **Alinhamento e Fechamento da Grade:** Nenhum botão ou card deve ficar desalinhado ou terminar em linha desbalanceada (*ragged rows*).
5. **Comportamento Dinâmico de Cores nos Cards:** Os 4 cartões de telemetria devem exibir valores em branco neutro (`#F8FAFC`) e acionar cores de alerta (laranja/vermelho) apenas quando a CPU/GPU ultrapassar limites térmicos reais.

---

### Task 1: Refinamento do Cabeçalho e Purga de Emojis Globais

**Files:**
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:100-145`
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:245-305` (Aba 1)
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:450-565` (Aba 3)
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:565-645` (Aba 4)
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:645-690` (Aba 5)

**Interfaces:**
- Consumes: XAML layout existente e métodos de evento no code-behind (`BtnMinimizeToTray_Click`, `BtnPresetTheme_Click`, `BtnSaveTheme_Click`, `BtnBrowseMedia_Click`, etc.).
- Produces: Cabeçalho com visual de instrumento de engenharia e abas com tipografia técnica limpa.

- [x] **Step 1: Refatorar o Header da Janela em `MainWindow.xaml`**
  - Substituir o badge ciano/verde por badges neutros com borda de 1px `#1E293B`, fundo `#0B1320` e texto `#94A3B8`.
  - Inserir um indicador de pulso discreto (círculo de 6px) ao lado do status do driver (`#10B981` quando ativo).
  - Ajustar o título principal para caixa alta técnica: `THERMALRIGHT FROZEN WARFRAME • LCD STUDIO PRO` com subtítulo neutro `ENGINE DE TELEMETRIA & ESTÚDIO DE DISPLAY 320×240`.
  - Estilizar o botão `Minimizar p/ Bandeja` como botão de ação secundária neutra (`Background="#182032"`, `BorderBrush="#2D3B55"`).

- [x] **Step 2: Purgar Emojis dos Cabeçalhos das 5 Abas**
  - Aba 1: De `🎨 Temas & Carrossel` para `Temas & Presets`.
  - Aba 2: De `📐 Widgets & Sensores` para `Widgets & Layout`.
  - Aba 3: De `🖼️ Fundo, Vídeo & Máscaras` para `Mídia & Fundo`.
  - Aba 4: De `🌐 Captura & Nuvem` para `Captura & Nuvem`.
  - Aba 5: De `⚙️ Hardware & Sistema` para `Hardware & Driver`.

- [x] **Step 3: Purgar Emojis dos Botões e Títulos de Seção de Todas as Abas**
  - Aba 1: Remover emojis dos botões de preset (`Frozen Warframe Mecha Pro`, `Cyberpunk Night City`, `Minimalist Glass Dashboard`, etc.) e dos botões de arquivo (`Salvar Tema`, `Abrir Tema`, `Importar .tr`, `Exportar .tr`, `Carregar config1.dc`).
  - Aba 3: Remover emojis de `Recortar Vídeo (FFmpeg)`, `Exportar Theme.zt` e `Selecionar Máscara PNG`.
  - Aba 4: Remover emojis de `Espelhamento de Tela`, `Tela Principal`, `Centro da Tela`, `Baixar Vídeo (.mp4)` e `Baixar Tema (.tr)`.
  - Aba 5: Remover emojis de `Reiniciar Driver USB` e `Restaurar Tema Padrão`.

- [x] **Step 4: Verificar compilação e integridade de eventos**
  - Validar que todos os nomes de controles e atributos `Click` continuam idênticos.

---

### Task 2: Moldura do Preview Interativo Estilo Bloco Físico de Bomba

**Files:**
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:155-185`

**Interfaces:**
- Consumes: `Viewbox`, `LcdPreviewImage` e eventos do mouse (`LcdPreviewImage_MouseLeftButtonDown`, `MouseRightButtonDown`, `MouseMove`, `MouseLeftButtonUp`, `MouseRightButtonUp`, `MouseWheel`).
- Produces: Carcaça com acabamento chanfrado e aro de alumínio escovado escuro em torno do display LCD.

- [x] **Step 1: Redesenhar o Chassi da Bomba em `MainWindow.xaml`**
  - Substituir a borda retangular com contorno ciano de 2px (`BorderBrush="#00F0FF"`) por uma estrutura composta em camadas:
    1. Moldura externa em tom alumínio usinado escuro (`#161C2A`) com cantos arredondados de 14px e chanfro suave de 1.5px (`#2D3B55`).
    2. Anel intermediário em preto fosco texturizado (`#080C14`) com chanfro de 2px simulando a moldura interna do watercooler real (`#151E2E`).
    3. Área ativa da tela (`320×240`) com borda fina de 1px `#1C2638` e cantos de 3px, preservando o `LcdPreviewImage`.

- [x] **Step 2: Substituir o Texto de Dicas por Barra de Atalhos de Engenharia**
  - Remover o parágrafo informal com emoji `💡 Dica: Arraste c/ Botão Esquerdo...`.
  - Inserir uma régua de atalhos compacta e técnica no rodapé do preview:
    `[Arrasto Esq] Mover X/Y  •  [Arrasto Dir] Rotação 360°  •  [Scroll] Escala  •  [Shift+Scroll] Raio` em fonte de 10px `#64748B`.

- [x] **Step 3: Testar responsividade e cliques no canvas**
  - Confirmar que as coordenadas $X$ e $Y$ continuam operando de 0 a 320 e 0 a 240 sem distorções no `Viewbox`.

---

### Task 3: Padronização Industrial dos Cards de Telemetria (Fim do Arco-Íris)

**Files:**
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:200-245`
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml.cs:330-365`

**Interfaces:**
- Consumes: Métricas de hardware do `HardwareMetrics` via `RenderingLoopAsync`.
- Produces: 4 cartões de instrumentação com acabamento escuro fosco e iluminação semântica por temperatura.

- [x] **Step 1: Unificar o Design dos 4 Cards no XAML**
  - Padronizar todos os 4 cards (`Border`) com fundo escuro homogêneo `#0B101D`, borda neutra de 1px `#1E293B` e raio de 6px.
  - Remover as cores fixas saturadas nos títulos (eliminar `#00F0FF` da CPU, `#FF2E93` da GPU, `#A855F7` da RAM e `#10B981` da Rede).
  - Definir todos os rótulos de sensor em fonte de 9.5px, semi-bold, na cor cinza técnica `#94A3B8`.
  - Padronizar os valores principais (`TxtCpuLive`, `TxtGpuLive`, etc.) em 13px bold, branco puro (`#F8FAFC`).
  - Padronizar os subvalores (`TxtCpuSubLive`, `TxtGpuSubLive`, etc.) em 10px cinza neutro (`#64748B`).

- [x] **Step 2: Implementar Alertas Semânticos por Temperatura em `MainWindow.xaml.cs`**
  - No método de atualização da UI disparado pelo loop de renderização:
    - Se `metrics.CpuTemperature >= 80f`, destacar o valor em vermelho alerta (`#EF4444`); se `>= 70f`, em âmbar/laranja (`#F59E0B`); caso contrário, manter branco puro (`#F8FAFC`).
    - Aplicar a mesma lógica semântica para GPU (`metrics.GpuTemperature >= 82f` -> `#EF4444`, `>= 72f` -> `#F59E0B`).
    - Assim, a interface permanece sóbria durante operação normal e chama a atenção visual apenas quando houver motivo real de aquecimento.

---

### Task 4: Controles de Posicionamento e Rotação em *Segmented Toolbars*

**Files:**
- Modify: `src/WatercoolerLcd.App/MainWindow.xaml:330-450`

**Interfaces:**
- Consumes: `BtnNudgePos_Click`, `BtnQuickAngle_Click`, `BtnNudgeAngle_Click`, `BtnPresetScale_Click`, `TxtInputX`, `TxtInputY`, `TxtInputRot`, `SliderX`, `SliderY`, `SliderRot`, `SliderScale`.
- Produces: Barras de botões contíguas e organizadas (estilo barra de ferramentas de CAD/Figma/Blender).

- [x] **Step 1: Criar Estilo XAML para Botões Segmentados (`SegmentedButton`)**
  - Adicionar em `<Window.Resources>` o estilo `SegmentedToolButton` para botões agrupados em régua.

- [x] **Step 2: Agrupar os Botões de Nudge X e Nudge Y em Barras Segmentadas**
  - Substituir o `WrapPanel` solto por um `UniformGrid Columns="5"` compacto:
    `[-5px] | [-1px] | [Centro (160)] | [+1px] | [+5px]`.
  - Aplicar a mesma estrutura para o eixo Y (`Centro (120)`).

- [x] **Step 3: Agrupar os Botões de Rotação e Escala em Barras Segmentadas**
  - Agrupar os atalhos de ângulo em uma régua de 7 colunas:
    `[ 0° ] | [ 45° ] | [ 90° ] | [ 180° ] | [ 270° ] | [ -5° ] | [ +5° ]`.
  - Agrupar os presets de escala em uma régua de 6 colunas:
    `[ 0.5x ] | [ 0.75x ] | [ 1.00x ] | [ 1.25x ] | [ 1.50x ] | [ 2.00x ]`.

- [x] **Step 4: Refatorar os Botões de Ação da Lista de Camadas**
  - Na coluna de Camadas de Widgets:
    - Remover fundos saturados verde e vermelho.
    - Adotar fundo escuro industrial homogêneo (`#182032`) com borda fina de 1px.
    - No botão de excluir, aplicar texto discreto em vermelho (`#F87171`).

---

### Task 5: Auditoria Final com a Skill `design-taste-frontend`

**Files:**
- Test & Verification: `src/WatercoolerLcd.App/MainWindow.xaml`
- Document: `docs/superpowers/plans/2026-10-30-anti-slop-ui-redesign.md`

**Interfaces:**
- Consumes: Arquivos XAML e C# compilados da solução.
- Produces: Verificação de 100% de conformidade com os princípios da skill e ausência de regressões funcionais.

- [x] **Step 1: Verificação de Integridade de Eventos e Bindings**
- [x] **Step 2: Verificação do Checklist Anti-Slop da Skill**
  - [x] Zero emojis na interface (todos substituídos por rótulos tipográficos profissionais).
  - [x] Menos de 3% de cor saturada na moldura (cores reservadas para o display LCD e temperatura crítica).
  - [x] Ausência de arco-íris em cards de métricas vizinhos.
  - [x] Alinhamento e fechamento estrito de grade sem botões flutuantes desordenados.
  - [x] Carcaça do display evocando hardware real em vez de caixa genérica.

---

