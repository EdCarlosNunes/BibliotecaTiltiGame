# 🎮 BibliotecaTiltiGame

<p align="center">
  <img src="src/ui/icon.png" alt="BibliotecaTiltiGame Logo" width="120" />
</p>

<p align="center">
  <strong>Biblioteca de jogos, gerenciador de downloads, sistema completo de troféus/conquistas e launcher integrado de emuladores e jogos de PC para Windows — 100% código aberto.</strong>
</p>

---

## ✨ O que é o BibliotecaTiltiGame?

O **BibliotecaTiltiGame** é um software open-source para Windows que transforma uma pasta simples com seus arquivos (`.torrent`, `.zip`, `.rar`, `.7z`, `.iso`, `.nsp`, `.xci`, `.nsz`, `.cso`, `.xex`, ROMs retrô) em uma **biblioteca visual estilo OpenEmu**, com capas automáticas, descrições, capturas de tela, downloads integrados, **sistema de troféus com notificação estilo Xbox** e abertura direta nos emuladores.

Ele roda como um **aplicativo desktop nativo do Windows** usando **Microsoft Edge WebView2** (sem depender de navegador aberto como Chrome, Edge ou Opera).

---

## 🖼️ Capturas de Tela

### Biblioteca & Jogos Baixados (caixinhas/cartuchos físicos + barra lateral 8-bit)
![Biblioteca de Jogos](docs/preview-library.jpg)

### Sistema de Conquistas & Troféus (Visão Geral + Perfil Local)
![Sistema de Conquistas - Visão Geral](docs/preview-trophies-overview.jpg)

### Biblioteca de Conquistas por Plataforma (Switch, Xbox 360, PC, PS2, PSP, GBA)
![Biblioteca de Conquistas](docs/preview-trophies-library.jpg)

### Central de Componentes & Downloads
![Central de Componentes e Downloads](docs/preview-downloads.png)

---

## 🏆 Sistema de Troféus & Conquistas

O **BibliotecaTiltiGame** possui um sistema de conquistas integrado que funciona **para qualquer jogo no PC** (jogos oficiais da Steam/Epic/EA, jogos DRM-free/sem loja e jogos de emuladores antigos ou atuais):

- **Contas Locais e Offline:** crie uma ou mais contas locais (nome + senha simples) salvas diretamente na pasta `TrophiesData/` dentro do diretório do programa, sem depender de nuvem. Você pode **trocar de conta** e **exportar/importar backup `.json`** dos seus troféus e horas jogadas para levar para outro PC.
- **Notificação Azul Estilo Xbox na Tela:** sempre que um troféu é desbloqueado, um banner em pílula azul desliza no topo da tela com som de conquista, sem roubar o foco nem minimizar o jogo.
- **Monitoramento na Bandeja do Windows:** ao fechar a janela principal (`X`), o aplicativo continua minimizado na bandeja do Windows (perto do relógio) detectando jogos de PC e emuladores abertos mesmo fora do launcher.
- **20 Conquistas Universais por Jogo (Offline):** todo jogo já vem com 20 marcos automáticos baseados em aberturas (`1x`, `3x`, `5x`, `10x`, `15x`, `30x`), tempo de campanha (`5 min` até `100h`), porcentagem de conclusão (`50%`, `80%`) e **Platina (+250 pts)** liberada ao completar todas as conquistas do jogo.
- **Varredura de Progresso Existente no PC:** o botão **"Escanear Jogos & Saves do PC"** importa automaticamente horas jogadas da Steam (`localconfig.vdf`), conquistas locais (`achievements.json` / `achievements.ini` de Goldberg, GSE, CODEX, RUNE, SmartSteamEmu) e conjuntos de troféus do **RPCS3** (`TROPCONF.SFM`).
- **Integração Opcional com RetroAchievements e Steam Web API:** sincronize todos os seus jogos de uma só vez pelo botão **"Salvar e Sincronizar Todos os Jogos"** em **Conquistas → Contas & Backup**.

---

## 🔑 Passo a Passo: Como Pegar Todas as APIs (Gratuitas)

### 1. API Key do SteamGridDB *(Capas, Papéis de Parede, Logos e Capturas)*
1. Acesse **[steamgriddb.com](https://www.steamgriddb.com/)** (ou clique em **Abrir SteamGridDB ↗** dentro da aba **Downloads**).
2. Faça login com sua conta Steam.
3. Vá em **Preferences → API** e clique em **Generate API Key**.
4. Copie a chave gerada e cole no campo **API Key do SteamGridDB** na aba **Downloads** do app.

### 2. API Key do RetroAchievements *(Conquistas Oficiais de Jogos Retrô)*
Funciona para consoles clássicos até a era PS2/PSP/GameCube (NES, SNES, N64, GB/GBC/GBA, NDS, Mega Drive, PS1, PS2, PSP, GameCube, Dreamcast).
1. Crie uma conta gratuita em **[retroachievements.org/createaccount.php](https://retroachievements.org/createaccount.php)** (ou clique em **Criar Conta RA ↗** em **Conquistas → Contas & Backup**).
2. Depois de logado, acesse **[retroachievements.org/controlpanel.php](https://retroachievements.org/controlpanel.php)** (ou clique em **Pegar API Key ↗**).
3. Copie sua **Web API Key** e preencha **Usuário RetroAchievements** + **Web API Key**.

### 3. Steam Web API Key + SteamID64 *(Conquistas Oficiais de Jogos Atuais de PC)*
1. **Steam Web API Key:**
   - Acesse **[steamcommunity.com/dev/apikey](https://steamcommunity.com/dev/apikey)** (ou clique em **Pegar Steam API Key ↗** em **Conquistas → Contas & Backup**).
   - Faça login na sua conta Steam.
   - Em **Nome de domínio (Domain Name)**, digite `BibliotecaTiltiGame` (ou `localhost`), aceite os termos e clique em **Registrar**.
   - Copie a chave de 32 caracteres gerada. *(Obs.: a Steam exige que a conta não seja limitada, ou seja, já tenha feito pelo menos US\$ 5 em compras na loja Steam).*
2. **SteamID64 *(opcional — para marcar conquistas já desbloqueadas na sua conta)*:**
   - Acesse **[store.steampowered.com/account/](https://store.steampowered.com/account/)** (ou clique em **Ver SteamID64 ↗**).
   - Copie o número de 17 dígitos (`76561198...`) exibido logo abaixo do seu nome de usuário.
3. Clique em **Salvar e Sincronizar Todos os Jogos** para baixar as listas e ícones oficiais de todos os jogos compatíveis.

---

## 🚀 Principais Recursos

- **Organização automática por pastas:** cada subpasta (ex.: `Nintendo Switch`, `PlayStation 2`, `PlayStation 3`, `PSP`, `Xbox 360`, `GBA`, `Super Nintendo`) vira uma categoria com ícone 8-bit na barra lateral e caixinha/cartucho 3D correspondente.
- **Múltiplos formatos:** lê `.torrent`, `.zip`, `.rar`, `.7z`, `.iso`, `.nsp`, `.xci`, `.nsz`, `.xcz`, `.cso`, `.pbp`, `.xex`, `.3ds`, `.nds`, `.z64`, `.sfc`, `.gba`, `.nes`, entre outros.
- **Downloads integrados:**
  - **Motor Interno (`aria2c`)** com velocidade em tempo real, upload, pausa/retomada, ETA e lista detalhada de **Seeders / Peers** (estilo qBittorrent), ou integração com **qBittorrent**.
  - Extração automática de `.zip` (nativo) e `.rar`/`.7z` (via `7-Zip`).
- **Conversor NSZ → NSP silencioso (Switch):** inclui `nsz.exe` portátil em `bin\nsz_portable.zip` para converter arquivos `.nsz`/`.xcz` de Switch para `.nsp`/`.xci` em segundo plano, além de sincronização de `prod.keys`, Firmware e instalação automática de Updates/DLCs na NAND (Eglantine/Yuzu/Eden).
- **Conversor automático Xbox 360 (LT2/LT3 → `default.xex`):** detecta e extrai automaticamente ISOs de Xbox 360 (XGD2/XGD3) para pasta `default.xex` ao abrir no Xenia Canary.
- **Emuladores integrados:** suporte e auto-detecção para **RetroArch**, **RPCS3** (PS3), **Xenia Canary** (Xbox 360), **PCSX2** (PS2), **DuckStation** (PS1), **PPSSPP** (PSP), **Eglantine / Ryujinx / Eden / Yuzu** (Switch), **Dolphin** (Wii/GameCube) e **Azahar / Lime3DS / Citra** (3DS).
- **Extras:** modo Claro e Escuro, barra superior responsiva, modo Grade/Lista, favoritos, monitor de espaço livre em disco e Backup/Restauração (`.zip`).

---

## 🛠️ Tecnologias Utilizadas

- **Backend / Desktop Host:** C# (.NET Framework 4.x `csc.exe`) + WinForms + **Microsoft Edge WebView2**
- **Servidor Local:** `TcpListener` HTTP em `127.0.0.1` (sem necessidade de privilégios de administrador)
- **Frontend:** HTML5, CSS3, JavaScript puro (Vanilla JS)
- **Ferramentas integradas:** `aria2`, `7-Zip`, `nsz`, `EmulatorJS`, `SteamGridDB API`, `RetroAchievements API`, `Steam Web API`

---

## 📦 Como Instalar e Usar

1. Baixe os arquivos na aba **[Releases](../../releases)**:
   - `Setup_BibliotecaTiltiGame.exe` *(ou `BibliotecaTiltiGame.zip` portátil)*
   - `emulators.7z` *(pacote com os emuladores prontos)*
   - `Jogos.7z.001` e `Jogos.7z.002` *(opcional — protegidos por senha, com opção de instalar sem eles)*
2. Coloque todos os arquivos baixados na mesma pasta e execute **`Setup_BibliotecaTiltiGame.exe`**.
3. Ao abrir o **BibliotecaTiltiGame**, selecione a pasta onde ficam seus jogos/torrents, configure suas APIs opcionais e clique em qualquer jogo para baixar ou jogar!

---

## 🔨 Como Compilar a partir do Código-Fonte

Requisitos: Windows 10/11 (com .NET Framework 4.x em `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) e pacote `Microsoft.Web.WebView2` em `deps\webview2\`.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

## 📄 Licença

Este projeto é distribuído sob a licença **MIT** — veja o arquivo [LICENSE](LICENSE) para mais detalhes.

> **Aviso:** Este software não inclui nem distribui jogos, ROMs, ISOs, BIOS ou `prod.keys` protegidos por direitos autorais. O usuário é responsável pelos arquivos que utiliza em sua biblioteca pessoal.
