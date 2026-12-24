# 🎮 BibliotecaTiltiGame

<p align="center">
  <img src="src/ui/icon.png" alt="BibliotecaTiltiGame Logo" width="120" />
</p>

<p align="center">
  <strong>Biblioteca de jogos, gerenciador de downloads, sistema completo de troféus/conquistas, conversores integrados e launcher de emuladores e jogos de PC para Windows — 100% código aberto.</strong>
</p>

---

## ✨ O que é o BibliotecaTiltiGame?

O **BibliotecaTiltiGame** é um software desktop nativo para Windows (usando **Microsoft Edge WebView2**, sem depender de navegador aberto) que transforma suas pastas de jogos e arquivos (`.torrent`, `.zip`, `.rar`, `.7z`, `.iso`, `.nsp`, `.xci`, `.nsz`, `.cso`, `.xex`, ROMs retrô) em uma **biblioteca visual completa estilo OpenEmu**, com caixinhas/cartuchos físicos, ícones 8-bit, downloads integrados, conversores automáticos e sistema próprio de troféus.

---

## 🖼️ Telas do Software (Versão Atual)

### 1. Página do Jogo (Detalhes, Papel de Parede, Logo e Download)
Ao clicar em qualquer jogo da biblioteca, o aplicativo exibe a capa em caixinha/cartucho do console correspondente, papel de parede de fundo, logo oficial, sinopse, tamanho necessário, alerta de espaço livre em disco e os botões para baixar, favoritar, abrir pasta ou personalizar capa/fundo.
![Página do Jogo](docs/screen-detail.jpg)

### 2. Jogos Baixados (Biblioteca Pronta + Scanner + Conversor NSZ → NSP)
Reúne todos os jogos já baixados pelo app, encontrados no computador pelo **Escanear PC (Achar Jogos)** ou adicionados manualmente. Possui filtros por console e formato (`TORRENT`, `ZIP`, `ROM / ISO`), além do botão **Converter NSZ → NSP** para preparar jogos de Nintendo Switch.
![Jogos Baixados](docs/screen-downloaded.jpg)

### 3. Sistema de Conquistas & Troféus (Visão Geral e Perfil Local)
Painel completo inspirado no TrophyNX com nome do usuário e pontuação em destaque na barra lateral, resumo de pontos, conquistas desbloqueadas por raridade (**Bronze, Prata, Ouro, Platina**), horas jogadas, **Últimas Conquistas**, **Quase Lá** e botão **Escanear Jogos & Saves do PC**.
![Sistema de Conquistas - Visão Geral](docs/screen-trophies.jpg)

### 4. Notificação Azul Estilo Xbox na Tela
Sempre que uma conquista é desbloqueada (seja abrindo o jogo pelo app ou diretamente pelo PC/emulador enquanto o app está na bandeja do Windows), um banner azul em formato pílula desliza no topo da tela com som de troféu, sem roubar o foco do jogo.
![Notificação Azul Estilo Xbox](docs/screen-toast.jpg)

### 5. Downloads & Central de Componentes Automáticos
Instala em 1 clique tudo que o sistema precisa de forma portátil dentro da pasta do programa: **Motor Interno (`aria2`)**, **Extrator Universal (`7-Zip`)**, **RetroArch**, **RPCS3** (PS3), **Xenia Canary** (Xbox 360), **PCSX2** (PS2), **DuckStation** (PS1) e **PPSSPP** (PSP), além da área de **BIOS, Firmware e Product Keys**.
![Central de Componentes e Downloads](docs/screen-downloads.jpg)

---

## ⚙️ Conversores e Ferramentas Integradas

O **BibliotecaTiltiGame** inclui ferramentas embutidas que funcionam silenciosamente para você apenas clicar e jogar:

- **Conversor NSZ → NSP (Nintendo Switch):** utiliza o `nsz.exe` portátil embutido (`bin\nsz_portable.zip`) para converter arquivos comprimidos `.nsz` e `.xcz` em `.nsp` / `.xci` compatíveis com os emuladores, além de sincronizar `prod.keys` e instalar Updates/DLCs automaticamente.
- **Conversor Automático de ISO Xbox 360 (LT2/LT3 → `default.xex`):** ao clicar para jogar uma ISO de Xbox 360 (XGD2/XGD3), o app detecta a partição XDVDFS, extrai o jogo automaticamente para uma pasta `_xex` e inicia o `default.xex` direto no **Xenia Canary**, evitando erros de cabeçalho XISO.
- **Extrator Universal (`7-Zip` + `.zip` nativo):** descompacta automaticamente jogos baixados em `.zip`, `.rar` e `.7z` logo após o download.
- **Motor Interno de Torrent (`aria2c`):** baixa arquivos `.torrent` direto dentro do aplicativo com velocidade em tempo real, pausa/retomada e lista de Seeders/Peers.
- **Scanner de Progresso & Saves no PC:** importa horas jogadas da Steam (`localconfig.vdf`), conquistas locais (`achievements.json` / `achievements.ini` de Goldberg, GSE, CODEX, RUNE, SmartSteamEmu) e listas de troféus do **RPCS3** (`TROPCONF.SFM`).
- **Monitoramento na Bandeja do Windows:** ao fechar a janela principal (`X`), o app continua minimizado na bandeja do sistema detectando jogos e emuladores abertos fora do launcher.

---

## 🔑 Passo a Passo: Como Pegar Todas as APIs (Gratuitas)

### 1. API Key do SteamGridDB *(Capas, Papéis de Parede, Logos e Capturas)*
1. Acesse **[steamgriddb.com](https://www.steamgriddb.com/)** (ou clique em **Abrir SteamGridDB ↗** dentro da aba **Downloads**).
2. Faça login com sua conta Steam.
3. Vá em **Preferences → API** e clique em **Generate API Key**.
4. Copie a chave e cole no campo **API Key do SteamGridDB** na aba **Downloads**.

### 2. API Key do RetroAchievements *(Conquistas Oficiais de Jogos Retrô)*
Compatível com consoles clássicos até a era PS2/PSP/GameCube (NES, SNES, N64, GB/GBC/GBA, NDS, Mega Drive, PS1, PS2, PSP, GameCube, Dreamcast).
1. Crie uma conta gratuita em **[retroachievements.org/createaccount.php](https://retroachievements.org/createaccount.php)** (ou clique em **Criar Conta RA ↗** em **Conquistas → Contas & Backup**).
2. Acesse **[retroachievements.org/controlpanel.php](https://retroachievements.org/controlpanel.php)** (ou clique em **Pegar API Key ↗**).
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
