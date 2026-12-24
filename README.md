# 🎮 BibliotecaTiltiGame

<p align="center">
  <img src="src/ui/icon.png" alt="BibliotecaTiltiGame Logo" width="120" />
</p>

<p align="center">
  <strong>Biblioteca de jogos, gerenciador de downloads e launcher integrado de emuladores e jogos de PC para Windows — 100% código aberto.</strong>
</p>

---

## ✨ O que é o BibliotecaTiltiGame?

O **BibliotecaTiltiGame** é um software open-source para Windows que transforma uma pasta simples com seus arquivos (`.torrent`, `.zip`, `.rar`, `.7z`, `.iso`, `.nsp`, `.xci`, `.nsz`, `.cso`, `.xex`, ROMs retrô) em uma **biblioteca visual estilo OpenEmu**, com capas automáticas, descrições, capturas de tela, downloads integrados e abertura direta nos emuladores.

Ele roda como um **aplicativo desktop nativo do Windows** usando **Microsoft Edge WebView2** (sem depender de navegador aberto como Chrome, Edge ou Opera).

---

## 🖼️ Capturas de Tela

### Biblioteca & Jogos Baixados (caixinhas/cartuchos físicos + barra lateral 8-bit)
![Biblioteca de Jogos](docs/preview-library.jpg)

### Central de Componentes & Downloads
![Central de Componentes e Downloads](docs/preview-downloads.png)

---

## 🚀 Principais Recursos

- **Organização automática por pastas:** cada subpasta (ex.: `Nintendo Switch`, `PlayStation 2`, `PlayStation 3`, `PSP`, `Xbox 360`, `GBA`, `Super Nintendo`) vira uma categoria com ícone 8-bit na barra lateral e caixinha/cartucho 3D correspondente.
- **Múltiplos formatos:** lê `.torrent`, `.zip`, `.rar`, `.7z`, `.iso`, `.nsp`, `.xci`, `.nsz`, `.xcz`, `.cso`, `.pbp`, `.xex`, `.3ds`, `.nds`, `.z64`, `.sfc`, `.gba`, `.nes`, entre outros.
- **Downloads integrados:**
  - **Motor Interno (`aria2c`)** com velocidade em tempo real, upload, pausa/retomada, ETA e lista detalhada de **Seeders / Peers** (estilo qBittorrent), ou integração com **qBittorrent**.
  - Extração automática de `.zip` (nativo) e `.rar`/`.7z` (via `7-Zip`).
- **SteamGridDB & Metadados:** busca automática de capas verticais, papéis de parede (hero), logos, descrições (PT-BR/EN) e galeria de capturas de tela com lightbox.
- **Jogos Baixados + Scanner de PC:** aba dedicada com filtro por console/formato, scanner automático de jogos de emulador no computador, adição manual e botões para remover da lista ou apagar do PC.
- **Meus Jogos (PC):** launcher integrado que detecta jogos da Steam, Epic, EA, Xbox, GOG, Ubisoft, Riot e executáveis/atalhos manuais.
- **Conversor NSZ → NSP silencioso:** inclui `nsz.exe` portátil em `bin\nsz_portable.zip` para converter arquivos `.nsz`/`.xcz` de Switch para `.nsp`/`.xci` em segundo plano, além de sincronização de `prod.keys`, Firmware e instalação automática de Updates/DLCs na NAND (Eglantine/Yuzu/Eden).
- **Emuladores integrados:** suporte e auto-detecção para **RetroArch** (12 núcleos retrô com download automático), **RPCS3** (PS3), **Xenia Canary** (Xbox 360), **PCSX2** (PS2), **DuckStation** (PS1), **PPSSPP** (PSP), **Eglantine / Ryujinx / Eden / Yuzu** (Switch), **Dolphin** (Wii/GameCube) e **Azahar / Lime3DS / Citra** (3DS), além de player embutido na mesma janela para consoles retrô leves com configuração de controle.
- **Extras:** modo Grade/Lista, favoritos, monitor de espaço livre em disco, detecção automática de novos arquivos (`FileSystemWatcher`) e Backup/Restauração (`.zip`).

---

## 🛠️ Tecnologias Utilizadas

- **Backend / Desktop Host:** C# (.NET Framework 4.x `csc.exe`) + WinForms + **Microsoft Edge WebView2**
- **Servidor Local:** `TcpListener` HTTP em `127.0.0.1` (sem necessidade de privilégios de administrador)
- **Frontend:** HTML5, CSS3, JavaScript puro (Vanilla JS)
- **Ferramentas integradas:**
  - [`aria2`](https://aria2.github.io/) — motor de downloads `.torrent` via JSON-RPC
  - [`7-Zip`](https://www.7-zip.org/) — extração de `.rar` e `.7z`
  - [`nsz`](https://github.com/nicoboss/nsz) — descompressão `.nsz`/`.xcz` → `.nsp`/`.xci`
  - [`EmulatorJS`](https://emulatorjs.org/) — player retrô embutido na janela
  - [`SteamGridDB API`](https://www.steamgriddb.com/) & Steam Store API — capas, logos, fundos, sinopses e capturas de tela

---

## 📦 Como Instalar e Usar

1. Baixe os arquivos na aba **[Releases](../../releases)**:
   - `Setup_BibliotecaTiltiGame.exe`
   - `emulators.7z` *(pacote com os emuladores prontos)*
   - `Jogos.7z.001` e `Jogos.7z.002` *(opcional — se disponíveis na Release, protegidos por senha)*
2. Coloque todos os arquivos baixados na mesma pasta e execute **`Setup_BibliotecaTiltiGame.exe`**.
3. O instalador extrai o software, o `WebView2` (se necessário) e os emuladores automaticamente.
4. Ao abrir o **BibliotecaTiltiGame**:
   - Selecione a pasta onde ficam seus jogos/torrents;
   - *(Opcional)* Na aba **Downloads**, cole sua API Key gratuita do SteamGridDB para baixar capas e informações automaticamente;
   - Clique em qualquer jogo para baixar ou jogar!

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
