# 🎮 Biblioteca Tilt Games

<p align="center">
  <img src="src/ui/icon.png" alt="Biblioteca Tilt Games Logo" width="132" />
</p>

<p align="center">
  <strong>Biblioteca de jogos, gerenciador de downloads com motor torrent integrado, central automática de emuladores/núcleos, conversores silenciosos e sistema completo de troféus/conquistas para Windows — 100% código aberto.</strong>
</p>

---

## ✨ O que é o Biblioteca Tilt Games?

O **Biblioteca Tilt Games** é um aplicativo desktop nativo para Windows (construído com **Microsoft Edge WebView2** em janela sem borda estilo **macOS / OpenEmu**, sem precisar abrir navegador) que reúne sua coleção de jogos de **PC** e **Consoles** em um único lugar:

- **Interface estilo macOS / OpenEmu:** barra superior grafite com botões de fechar, minimizar e maximizar/restaurar no padrão macOS, controle de zoom das capas, abas rápidas, alternância Grade/Lista, ordenação (`A–Z`, `Z–A`, `Tamanho`, `Recentes` por data de lançamento), tema claro/escuro e busca instantânea (`Ctrl + K`).
- **Ícones oficiais de consoles & caixinhas físicas:** cada console na barra lateral exibe o ícone clássico estilo OpenEmu, e cada jogo recebe a moldura/cartucho/caixa correspondente (SNES, N64, GBA, NDS, Nintendo 3DS, GameCube, Wii, Switch, Mega Drive, PS1, PS2, PS3, PSP, Xbox 360 e PC).
- **Motor interno de Torrent (`aria2c`) + Extrator (`7-Zip`):** baixa, extrai, limpa arquivos desnecessários e deixa apenas o arquivo pronto que o emulador lê.
- **Emuladores e Núcleos em 1 clique:** instala e configura automaticamente RetroArch (com núcleos por console), RPCS3, Xenia Canary, PCSX2, DuckStation e PPSSPP, além de detectar emuladores já instalados no seu PC (como Switch, Wii, 3DS, etc.).
- **Sistema próprio de Troféus & Conquistas:** funciona offline com contas locais e backup `.json`, integra-se opcionalmente com **RetroAchievements** e **Steam Web API**, monitora jogos abertos mesmo fora do launcher na bandeja do Windows e exibe notificação azul estilo Xbox no topo da tela.

---

## 🖼️ Conheça Cada Tela e Função

### 1. Janela Estilo macOS, Barra Superior e Biblioteca de Jogos
Janela nativa sem borda do Windows, com semáforos funcionais no canto superior esquerdo (fechar/bandeja, minimizar, maximizar), controle deslizante de tamanho das capas, abas de navegação, filtros e busca global.

![Barra Superior Estilo macOS](docs/screen-topbar.png)

![Biblioteca Visual Xbox 360](docs/screen-library.jpg)

### 2. Barra Lateral de Consoles (Ícones Estilo OpenEmu)
Reconhece automaticamente suas pastas de consoles e exibe a contagem de jogos e o ícone característico de cada plataforma (`GBA`, `Mega Drive - Genesis`, `Nintendo 3DS`, `Nintendo 64`, `Nintendo DS`, `Nintendo GameCube`, `Nintendo Switch`, `Nintendo Wii`, `PC`, `PlayStation 1`, `PlayStation 2`, `PlayStation 3`, `PSP`, `Super Nintendo`, `Xbox 360` e outros consoles retrô como 3DO, Amiga, Arcade, Atari, Dreamcast, Saturn, NeoGeo Pocket, etc.).

![Barra Lateral de Consoles](docs/screen-consoles.png)

### 3. Página do Jogo e Jogos Baixados
- **Página do Jogo:** mostra capa em caixinha do console, papel de parede de fundo, logo oficial, sinopse, data de lançamento, tamanho do download, espaço livre em disco e botões para **Baixar / Instalar**, **Jogar Agora**, **Favoritar**, **Abrir Pasta** ou personalizar **Capa / Fundo**.
- **Jogos Baixados:** centraliza todos os jogos já prontos para jogar, com botão **Escanear PC (Achar Jogos)** (inclusive em múltiplos HDs/pastas), adição manual, remoção/exclusão e botão **Converter NSZ → NSP** para jogos de Switch.

![Página do Jogo](docs/screen-detail.jpg)

![Jogos Baixados](docs/screen-downloaded.jpg)

### 4. Aba Downloads — Central de Componentes Automáticos e Motor de Torrent
Tudo que o aplicativo precisa pode ser baixado e instalado automaticamente em modo portátil em **Downloads → Central de Componentes Automáticos**:

![Central de Componentes e Downloads](docs/screen-downloads-components.jpg)

Cada componente explica para que serve e pode ser instalado em 1 clique (ou todos de uma vez):
- **Motor Interno de Torrent (`aria2`):** baixa `.torrent` diretamente dentro do aplicativo, com velocidade em tempo real (`↓` / `↑`), tempo restante, pausa/retomada e tabela detalhada de **Seeders** e **Peers** conectados.
- **Extrator Universal (`7-Zip`):** extrai automaticamente `.7z` e `.rar` após o download (`.zip` já é nativo), removendo arquivos de lixo (`.pad`, `.html`, `.txt`, `.nfo`, `.aria2`, `.torrent`) e deixando apenas o arquivo que o emulador lê (`.iso`, `.rvz`, `.gcm`, `.cso`, `.chd`, `.3ds`, `.nds`, `.z64`, etc.).
- **RetroArch (Emulador Universal):** instalado em modo portátil junto com seção dedicada para baixar com 1 clique os **Núcleos do RetroArch** (`GameCube / Wii`, `PSP`, `3DS`, `NDS`, `PS2`, `PS1`, `GBA`, `Mega Drive`, `N64`, `SNES`, `NES`, `GB/GBC`).
- **Emuladores HD Portáteis:** **RPCS3** (PS3), **Xenia Canary** (Xbox 360), **PCSX2** (PS2), **DuckStation** (PS1) e **PPSSPP** (PSP).

### 5. BIOS, Firmware, Product Keys e Detecção de Emuladores no PC
Seções expansíveis (minimizáveis) na aba **Downloads** para manter a tela organizada:
- **BIOS, Firmware e Product Keys:** envio guiado por console — pasta de BIOS do **PS2** (configurada automaticamente no `PCSX2.ini` e RetroArch), BIOS do **PS1** (sincronizada para DuckStation e RetroArch), Firmware `.PUP` do **PS3**, além de `prod.keys`/`title.keys` e **Firmware `.zip` do Nintendo Switch** (instalados automaticamente tanto no `%AppData%` quanto na pasta portátil do emulador de Switch ao importar ou clicar em Jogar).
- **Emuladores Detectados no seu PC:** verifica automaticamente os emuladores instalados e permite clicar em **Selecionar `.exe`** para apontar qualquer emulador externo (ex.: Eglantine, Eden, Ryujinx, Yuzu, Dolphin, Azahar, Cemu).

![Núcleos RetroArch, BIOS e Emuladores Detectados](docs/screen-downloads-emulators.jpg)

### 6. Sistema Completo de Troféus & Conquistas
Inspirado no TrophyNX, funciona **100% offline** para qualquer jogo do PC ou emulador, sem precisar de servidor externo:
- **Contas Locais & Backup:** crie várias contas locais (com nome e senha simples), alterne entre jogadores no mesmo PC e exporte/importe todo o seu progresso em arquivo `.json`.
- **Visão Geral e Página de Cada Jogo:** acompanhe total de pontos, raridades (**Bronze, Prata, Ouro, Platina**), horas jogadas, quantidade de aberturas, barra de progresso por conquista e sincronização individual ou em massa.
- **Notificação Azul Estilo Xbox:** ao desbloquear uma conquista (abrindo o jogo pelo app ou diretamente pelo PC/emulador enquanto o app está na bandeja), um banner azul desliza no topo da tela com som de troféu, sem tirar o foco do jogo.

![Visão Geral de Conquistas](docs/screen-trophies.jpg)

![Contas Locais, Backup e APIs](docs/screen-trophies-accounts.jpg)

![Detalhes de Conquistas do Jogo](docs/screen-trophies-game.jpg)

![Notificação Azul Estilo Xbox](docs/screen-toast.png)

---

## ⚙️ Conversores e Automações Integradas

O **Biblioteca Tilt Games** executa nos bastidores tudo o que o usuário precisaria fazer manualmente:

1. **Conversor NSZ / XCZ → NSP (Nintendo Switch):** usa o `nsz.exe` portátil embutido (`bin\nsz_portable.zip`) para converter jogos comprimidos em `.nsp` compatíveis, sincroniza `prod.keys`/`title.keys`, extrai o firmware para a NAND e instala Updates/DLCs automaticamente antes de abrir o emulador.
2. **Conversor Automático de ISO Xbox 360 (LT2/LT3 → `default.xex`):** detecta partições XDVDFS em ISOs de Xbox 360, extrai para `_xex` e inicia o `default.xex` direto no **Xenia Canary**.
3. **Limpeza Pós-Download Universal:** ao concluir downloads de GameCube, Wii, PS1, PS2, PSP, 3DS, NDS, N64, SNES, NES, GBA e Mega Drive, descompacta os arquivos, remove pastas/arquivos residuais e move a ROM/ISO pronta para a pasta do console (preservando pares `.cue` + `.bin` juntos no PS1).
4. **Scanner de Jogos & Saves no PC:** detecta jogos instalados em múltiplos HDs/SSDs, lê horas jogadas da Steam (`localconfig.vdf`), conquistas locais (`achievements.json` / `achievements.ini`) e troféus do **RPCS3** (`TROPCONF.SFM`).
5. **Monitoramento em Segundo Plano na Bandeja:** ao clicar no botão vermelho fechar (`×`), o aplicativo fica minimizado na bandeja do Windows monitorando jogos e emuladores em execução.

---

## 🔑 Passo a Passo: Como Pegar Todas as APIs (Gratuitas)

### 1. API Key do SteamGridDB *(Capas, Papéis de Parede e Logos)*
1. Acesse **[steamgriddb.com](https://www.steamgriddb.com/)** (ou clique em **Abrir SteamGridDB ↗** na aba **Downloads**).
2. Faça login com sua conta Steam.
3. Vá em **Preferences → API** e clique em **Generate API Key**.
4. Cole a chave no campo **API Key do SteamGridDB** na aba **Downloads**.

### 2. API Key do RetroAchievements *(Conquistas Oficiais de Jogos Retrô)*
1. Crie uma conta gratuita em **[retroachievements.org/createaccount.php](https://retroachievements.org/createaccount.php)** (ou clique em **Criar Conta RA ↗** em **Conquistas → Contas & Backup**).
2. Acesse **[retroachievements.org/controlpanel.php](https://retroachievements.org/controlpanel.php)** (ou clique em **Pegar API Key ↗**).
3. Preencha **Usuário RetroAchievements** + **Web API Key** e clique em **Salvar Chave RA**.

### 3. Steam Web API Key + SteamID64 *(Conquistas Oficiais de Jogos de PC)*
1. **Steam Web API Key:**
   - Acesse **[steamcommunity.com/dev/apikey](https://steamcommunity.com/dev/apikey)** (ou clique em **Pegar Steam API Key ↗** em **Conquistas → Contas & Backup**).
   - Em **Nome de domínio (Domain Name)**, digite `Biblioteca Tilt Games` (ou `localhost`), aceite os termos e clique em **Registrar**.
   - Copie a chave de 32 caracteres gerada. *(Obs.: a Steam exige que a conta não seja limitada — mínimo de US\$ 5 gastos na loja Steam).*
2. **SteamID64 *(opcional — para marcar conquistas já desbloqueadas na sua conta)*:**
   - Acesse **[store.steampowered.com/account/](https://store.steampowered.com/account/)** (ou clique em **Ver SteamID64 ↗**).
   - Copie o número de 17 dígitos (`76561198...`) exibido abaixo do seu nome.
3. Clique em **Salvar e Sincronizar Todos os Jogos**.

---

## 📦 Como Instalar e Usar

1. Baixe os arquivos na aba **[Releases](../../releases)**:
   - **`Setup_BibliotecaTiltGames.exe`** *(instalador completo do Windows)* ou **`BibliotecaTiltGames.zip`** *(versão portátil)*
   - **`emulators.7z`** *(opcional — pacote pré-pronto com os emuladores)*
   - **`Jogos.7z.001`** *(opcional — protegido por senha; o instalador possui opção para instalar sem ele)*
2. Coloque os arquivos baixados na mesma pasta e execute **`Setup_BibliotecaTiltGames.exe`**.
3. Ao abrir o **Biblioteca Tilt Games**, selecione a pasta onde ficam seus jogos/torrents e clique em qualquer jogo para baixar ou jogar.

---

## 🔨 Como Compilar a partir do Código-Fonte

Requisitos: Windows 10/11 com .NET Framework 4.x (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) e `Microsoft.Web.WebView2` em `deps\webview2\`.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

## 📄 Licença

Este projeto é distribuído sob a licença **MIT** — veja o arquivo [LICENSE](LICENSE) para mais detalhes.

> **Aviso:** Este software não inclui nem distribui jogos, ROMs, ISOs, BIOS ou `prod.keys` protegidos por direitos autorais. O usuário é responsável pelos arquivos que utiliza em sua biblioteca pessoal.
