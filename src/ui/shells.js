(function (global) {
  function detectConsoleType(categoryName, fileFormat, platform) {
    const raw = ((categoryName || "") + " " + (platform || "")).toLowerCase();
    const fmt = (fileFormat || "").toLowerCase();

    if (/\bswitch\b|\bnsw\b|nintendo\s*switch/.test(raw) || ["nsp", "xci", "nsz", "xcz"].includes(fmt)) return "switch";
    if (/ps\s*5|playstation\s*5/.test(raw)) return "ps5";
    if (/ps\s*4|playstation\s*4|shadps4/.test(raw)) return "ps4";
    if (/ps\s*3|playstation\s*3|rpcs3/.test(raw)) return "ps3";
    if (/ps\s*2|playstation\s*2|pcsx2/.test(raw)) return "ps2";
    if (/psp|playstation\s*portable|ppsspp/.test(raw) || ["cso", "pbp"].includes(fmt)) return "psp";
    if (/ps\s*1|psx|playstation\s*1|\bplaystation\b/.test(raw)) return "ps1";
    if (/xbox\s*360|\bx360\b|xenia/.test(raw) || fmt === "xex") return "xbox360";
    if (/\bxbox\b/.test(raw)) return "xbox";
    if (/n\s*64|nintendo\s*64/.test(raw) || ["z64", "n64", "v64"].includes(fmt)) return "n64";
    if (/snes|super\s*nintendo|super\s*famicom/.test(raw) || ["sfc", "smc"].includes(fmt)) return "snes";
    if (/famicom\s*disk|\bfds\b|famicom/.test(raw) || fmt === "fds") return "famicom";
    if (/\bnes\b|nintendinho/.test(raw) || fmt === "nes") return "nes";
    if (/\bgba\b|game\s*boy\s*advance|gameboy\s*advance/.test(raw) || fmt === "gba") return "gba";
    if (/\bgbc\b|\bgb\b|game\s*boy|gameboy/.test(raw) || ["gb", "gbc"].includes(fmt)) return "gb";
    if (/3ds|citra|azahar/.test(raw) || ["3ds", "cia", "cci"].includes(fmt)) return "3ds";
    if (/nds|nintendo\s*ds|melonds|desmume/.test(raw) || fmt === "nds") return "nds";
    if (/pok[eé]mon\s*mini/.test(raw) || fmt === "min") return "pokemonmini";
    if (/virtual\s*boy/.test(raw) || fmt === "vb") return "virtualboy";
    if (/game\s*cube|\bgc\b/.test(raw) || fmt === "gcm") return "gamecube";
    if (/wii|dolphin/.test(raw) || ["rvz", "wbfs", "wad"].includes(fmt)) return "wii";
    if (/sega\s*32x|\b32x\b/.test(raw) || fmt === "32x") return "32x";
    if (/sega\s*cd|mega\s*cd/.test(raw)) return "segacd";
    if (/saturn/.test(raw)) return "saturn";
    if (/dreamcast/.test(raw) || ["cdi", "gdi"].includes(fmt)) return "dreamcast";
    if (/game\s*gear/.test(raw) || fmt === "gg") return "gamegear";
    if (/master\s*system|\bsms\b/.test(raw) || fmt === "sms") return "sms";
    if (/sg-?1000/.test(raw)) return "sg1000";
    if (/mega\s*drive|genesis|sega/.test(raw) || ["gen", "md", "smd"].includes(fmt)) return "genesis";
    if (/atari\s*2600/.test(raw) || fmt === "a26") return "atari2600";
    if (/atari\s*5200/.test(raw) || fmt === "a52") return "atari5200";
    if (/atari\s*7800/.test(raw) || fmt === "a78") return "atari7800";
    if (/atari\s*8-?bit/.test(raw)) return "atari8bit";
    if (/jaguar/.test(raw) || fmt === "j64") return "jaguar";
    if (/lynx/.test(raw) || fmt === "lnx") return "lynx";
    if (/atari/.test(raw)) return "atari2600";
    if (/\b3do\b/.test(raw)) return "3do";
    if (/amiga/.test(raw) || fmt === "adf") return "amiga";
    if (/arcade|mame|fbneo|neo\s*geo\s*aes|neogeo\s*mvs/.test(raw)) return "arcade";
    if (/coleco/.test(raw) || fmt === "col") return "colecovision";
    if (/commodore\s*64|\bc64\b/.test(raw) || ["d64", "t64", "prg"].includes(fmt)) return "c64";
    if (/\bdos\b|ms-?dos/.test(raw)) return "dos";
    if (/intellivision/.test(raw) || fmt === "int") return "intellivision";
    if (/\bmsx\b/.test(raw)) return "msx";
    if (/neo\s*geo\s*pocket|neogeo\s*pocket|\bngp\b/.test(raw) || ["ngp", "ngc"].includes(fmt)) return "neogeopocket";
    if (/odyssey/.test(raw)) return "odyssey2";
    if (/pc-?fx/.test(raw)) return "pcfx";
    if (/pc\s*engine\s*cd/.test(raw)) return "pcenginecd";
    if (/pc\s*engine/.test(raw) || fmt === "pce") return "pcengine";
    if (/turbografx-?cd/.test(raw)) return "tgcd";
    if (/turbografx/.test(raw)) return "tg16";
    if (/supervision/.test(raw)) return "supervision";
    if (/vectrex/.test(raw) || fmt === "vec") return "vectrex";
    if (/\bvmu\b/.test(raw)) return "vmu";
    if (/wonderswan/.test(raw) || ["ws", "wsc"].includes(fmt)) return "wonderswan";
    if (/\bpc\b|windows|computador|steam|epic|\bea\b|gog|ubisoft|riot|manual/.test(raw) || ["exe", "msi"].includes(fmt)) return "pc";

    return "generic";
  }

  function buildPixelSvg(rows, palette) {
    let rects = "";
    for (let y = 0; y < rows.length; y++) {
      const row = rows[y];
      let x = 0;
      while (x < row.length) {
        const ch = row[x];
        if (ch === "." || !palette[ch]) {
          x++;
          continue;
        }
        let w = 1;
        while (x + w < row.length && row[x + w] === ch) w++;
        rects += `<rect x="${x}" y="${y}" width="${w}" height="1" fill="${palette[ch]}"/>`;
        x += w;
      }
    }
    return `<svg viewBox="0 0 16 16" shape-rendering="crispEdges" class="mini-hw-icon">${rects}</svg>`;
  }

  const PIXEL_ICONS = {
    switch: {
      palette: { K: "#12151c", C: "#00c3e3", R: "#ff4554", D: "#262b36", S: "#476085", W: "#dfe6f2" },
      rows: [
        "................",
        "................",
        "................",
        "..CCKKKKKKKKRR..",
        ".CCCKDDDDDDKRRR.",
        ".CKCKSSSSSSKRKR.",
        ".CCCKSSSSSSKRRR.",
        ".CCCKSSSSSSKRKR.",
        ".CKCKSSSSSSKRRR.",
        ".CCCKDDDDDDKRRR.",
        "..CCKKKKKKKKRR..",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    nes: {
      palette: { K: "#1d2026", L: "#d6dae2", M: "#9da3af", D: "#5a606d", R: "#e53935" },
      rows: [
        "................",
        "................",
        "................",
        ".KKKKKKKKKKKKKK.",
        ".KLLLLLLLLLKKLK.",
        ".KLLLLLLLLLKKLK.",
        ".KLLLLLLLLLKKLK.",
        ".KLLLLLLLLLKKLK.",
        ".KDDDDDDDDDKKDK.",
        ".KDRDDMMMMDKKDK.",
        ".KDDDDDDDDDKKDK.",
        ".KKKKKKKKKKKKKK.",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    snes: {
      palette: { K: "#23262e", L: "#d4d8e0", M: "#989eab", P: "#6c5ce7", D: "#4a4f5c" },
      rows: [
        "................",
        "................",
        "..KKKKKKKKKKKK..",
        ".KLLLLLLLLLLLLK.",
        ".KLMMMMMMMMMMLK.",
        ".KLMMPPMMPPMMLK.",
        ".KLMMMMMMMMMMLK.",
        ".KLLLLLLLLLLLLK.",
        ".KLLDDDDDDDDLLK.",
        ".KLDDLLDDLLDDLK.",
        ".KLLDDDDDDDDLLK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    n64: {
      palette: { K: "#181a20", D: "#3b404d", M: "#596070", R: "#ff3b30" },
      rows: [
        "................",
        "................",
        "....KKKKKKKK....",
        "..KKDDDDDDDDKK..",
        ".KDDKKKKKKKKDDK.",
        ".KDDKMMMMMMKDDK.",
        ".KDDDDDDDDDDDDK.",
        ".KDDDDDRRDDDDDK.",
        ".KDDMMMMMMMMDDK.",
        ".KDDKDDDDDDKDDK.",
        ".KKK..KKKK..KKK.",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    gb: {
      palette: { K: "#201e1a", L: "#cbc6b6", S: "#7a8f49", B: "#2e323b", M: "#c0296c" },
      rows: [
        "....KKKKKKKK....",
        "...KLLLLLLLLK...",
        "...KLBBBBBBBK...",
        "...KLBSSSSSBK...",
        "...KLBSSSSSBK...",
        "...KLBSSSSSBK...",
        "...KLBBBBBBBK...",
        "...KLLLLLLLLK...",
        "...KLLKLLLLLK...",
        "...KLKKKLLMLK...",
        "...KLLKLLMLKK...",
        "...KLLLLLLLLK...",
        "...KLLBBBBLLK...",
        "....KKKKKKKK....",
        "................",
        "................"
      ]
    },
    gba: {
      palette: { K: "#1c1836", P: "#5d4ec7", L: "#8879eb", S: "#496999", D: "#2a3347", W: "#d9dff0" },
      rows: [
        "................",
        "................",
        "................",
        "..KKKKKKKKKKKK..",
        ".KPPKKKKKKKKPPK.",
        ".KPWKDDDDDDKWPK.",
        "KPPWKDSSSSDKWPPK",
        "KPWWKDSSSSDKWLPK",
        "KPPWKDSSSSDKWPPK",
        ".KPPKDDDDDDKPPK.",
        ".KPPKKKKKKKKPPK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    nds: {
      palette: { K: "#22262e", L: "#dce1ea", M: "#aeb6c4", S: "#4b74b3", D: "#2f4a73" },
      rows: [
        "................",
        "...KKKKKKKKKK...",
        "..KLLLLLLLLLLK..",
        "..KLLSSSSSSLLK..",
        "..KLLSSSSSSLLK..",
        "..KLLLLLLLLLLK..",
        "..KMMMMMMMMMMK..",
        "..KLLLLLLLLLLK..",
        "..KLKSSSSSSLLK..",
        "..KLKDDDDDDMLK..",
        "..KLLLLLLLLLLK..",
        "...KKKKKKKKKK...",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    ps1: {
      palette: { K: "#23262e", L: "#c4c9d4", M: "#9aa0ad", D: "#69707d", G: "#34c759" },
      rows: [
        "................",
        "................",
        "................",
        ".KKKKKKKKKKKKKK.",
        ".KLLLLMMMMLLLLK.",
        ".KLLLMMMMMMLLLK.",
        ".KLLMMMMMMMMLLK.",
        ".KLLLMMMMMMLLLK.",
        ".KLLLLMMMMLLLLK.",
        ".KDGLLLLLLLLDDK.",
        ".KDDLLLLLLLLDDK.",
        ".KKKKKKKKKKKKKK.",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    ps2: {
      palette: { K: "#12141a", D: "#272b36", M: "#3d4454", B: "#0a84ff" },
      rows: [
        "................",
        "...KKKKKKKKKK...",
        "..KDDDDDDDDDDK..",
        "..KMMMMMMMMMMK..",
        "..KBBBBBBBBBBK..",
        "..KDDDDDDDDDDK..",
        "..KDDDDDDDDDDK..",
        "..KDDDDDDDDDDK..",
        "..KDDDDDDMMMMK..",
        "..KDDDDDDDDDDK..",
        "..KDDDDDDDDDDK..",
        "...KKKKKKKKKK...",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    ps3: {
      palette: { K: "#111318", D: "#232730", S: "#bcc3d0", G: "#30d158" },
      rows: [
        "................",
        "................",
        "...KKKKKKKKKK...",
        "..KDDDDDDDDDDK..",
        ".KDDDDDDDDDDDDK.",
        ".KSSSSSSSSSSSSK.",
        ".KDDDDDDDDDDDDK.",
        ".KDDDDDDDDDDDDK.",
        ".KDDDDDDDDDDGDK.",
        ".KDDDDDDDDDDDDK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    ps4: {
      palette: { K: "#12151c", D: "#252a36", M: "#3a4152", B: "#0a84ff" },
      rows: [
        "................",
        "................",
        "...KKKKKKKKKKK..",
        "..KDDDDDDDDDDK..",
        "..KMMMMMMMMMMK..",
        ".KBBBBBBBBBBBK..",
        ".KDDDDDDDDDDDK..",
        ".KDDDDDDDDDDDK..",
        "KDDDDDDDDDDDK...",
        "KDDDDDDDDDDDK...",
        "KKKKKKKKKKKK....",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    ps5: {
      palette: { K: "#151820", W: "#eef2f9", M: "#c5cde0", B: "#0a84ff" },
      rows: [
        "....KK....KK....",
        "....KWK..KWK....",
        "....KWKBBKWK....",
        "....KWKKKKWK....",
        "....KWKKKKWK....",
        "....KWKKKKWK....",
        "....KWKKKKWK....",
        "....KWKKKKWK....",
        "....KWKKKKWK....",
        "....KMKKKKMK....",
        "...KKMKKKKMKK...",
        "...KKKKKKKKKK...",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    psp: {
      palette: { K: "#14161c", D: "#2a2f3a", S: "#4973b5", W: "#9aa3b5" },
      rows: [
        "................",
        "................",
        "................",
        "..KKKKKKKKKKKK..",
        ".KDDKKKKKKKKDDK.",
        "KDDWKSSSSSSKWDDK",
        "KDWWKSSSSSSKWWPK",
        "KDDWKSSSSSSKWDDK",
        ".KDDKKKKKKKKDDK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    xbox360: {
      palette: { K: "#232830", W: "#e4e9f0", M: "#b6c0ce", G: "#64d224" },
      rows: [
        "....KKKKKKKK....",
        "...KWWWWWWWWK...",
        "...KWWGGGGWWK...",
        "...KWGKKKKGWK...",
        "...KWGKKKKGWK...",
        "...KWWGGGGWWK...",
        "...KWWWWWWWWK...",
        "...KWWMMMMWWK...",
        "...KWWGGGGWWK...",
        "...KWWWWWWWWK...",
        "...KMMMMMMMMK...",
        "....KKKKKKKK....",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    xbox: {
      palette: { K: "#14181e", D: "#262d36", G: "#5ed128" },
      rows: [
        "....KKKKKKKK....",
        "...KDDDDDDDDK...",
        "...KDDGGGGDDK...",
        "...KDGKKKKGDK...",
        "...KDGKKKKGDK...",
        "...KDDGGGGDDK...",
        "...KDDDDDDDDK...",
        "...KDDDDDDDDK...",
        "...KDDGGGGDDK...",
        "...KDDDDDDDDK...",
        "...KDDDDDDDDK...",
        "....KKKKKKKK....",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    genesis: {
      palette: { K: "#16181f", D: "#2d323e", M: "#5c6478", W: "#cfd6e4", R: "#ff453a" },
      rows: [
        "................",
        "................",
        "..KKKKKKKKKKKK..",
        ".KDDDDMMMMDDDDK.",
        ".KDDDMMMMMMDDDK.",
        ".KDDMMKKKKMMMDK.",
        ".KDDDMMMMMMDDDK.",
        ".KDDDRDDDDDDDDK.",
        ".KDDWWWDDDDDDDK.",
        ".KDDDDDDDDDDDDK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    gamecube: {
      palette: { K: "#191828", P: "#6c5ce7", L: "#a29bfe", D: "#4834d4", W: "#dfe6e9" },
      rows: [
        "................",
        "..KKKKKKKKKKKK..",
        ".KPPPPPPPPPPPPK.",
        ".KPLLLLLLLLLLPK.",
        ".KPLDDDDDDDDLPK.",
        ".KPLDWWWWWWDDPK.",
        ".KPLDWWWWWWDDPK.",
        ".KPLDDDDDDDDLPK.",
        ".KPPPPPPPPPPPPK.",
        ".KDDDDDDDDDDDDK.",
        ".KDDDDWWWWDDDDK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    wii: {
      palette: { K: "#2b303a", W: "#f2f5fa", M: "#c8d0de", C: "#00b4ff" },
      rows: [
        ".....KKKKKK.....",
        "....KWWWWWWK....",
        "....KWWWWCWK....",
        "....KWWWWCWK....",
        "....KWWWWCWK....",
        "....KWKWWCWK....",
        "....KWWWWCWK....",
        "....KWWWWWWK....",
        "....KWWWWWWK....",
        "....KMMMMMMK....",
        "...KKKKKKKKKK...",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    atari: {
      palette: { K: "#18191d", D: "#30343c", O: "#a86228", L: "#d4883e" },
      rows: [
        "................",
        "................",
        "..KKKKKKKKKKKK..",
        ".KDDDDDDDDDDDDK.",
        ".KDKDKDKDKDKDDK.",
        ".KDDDDDDDDDDDDK.",
        ".KOOOOOOOOOOOOK.",
        ".KLLLLLLLLLLLLK.",
        ".KOOOOOOOOOOOOK.",
        ".KKKKKKKKKKKKKK.",
        "................",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    },
    pc: {
      palette: { K: "#1c222e", M: "#c9d2e3", D: "#6b768c", B: "#1e88ff", C: "#54c7ff", W: "#eef3fc" },
      rows: [
        "................",
        "..KKKKKKKKKKKK..",
        ".KMMMMMMMMMMMMK.",
        ".KMKKKKKKKKKKMK.",
        ".KMKBBBBCCCCKMK.",
        ".KMKBBBBBBBBKMK.",
        ".KMKCCCCCCCCKMK.",
        ".KMKKKKKKKKKKMK.",
        ".KMMMMMMMMMMMMK.",
        "..KKKKKDDKKKKK..",
        "......KDDK......",
        "...KKKMMMMKKK...",
        "..KWWWWWWWWWWK..",
        "..KKKKKKKKKKKK..",
        "................",
        "................"
      ]
    },
    generic: {
      palette: { K: "#1b1f28", M: "#98a1b3", D: "#4c5363", L: "#cfd5e2", A: "#2f7ae5" },
      rows: [
        "................",
        "....KKKKKKKK....",
        "...KDDDDDDDDK...",
        "...KDMLLLLMDK...",
        "...KDMMMMMMDK...",
        "..KKKKKKKKKKKK..",
        ".KLLLLLLLLLLLLK.",
        ".KLAAALLLLAAALK.",
        ".KLLLLLLLLLLLLK.",
        ".KDDDDDDDDDDDDK.",
        "..KKKKKKKKKKKK..",
        "................",
        "................",
        "................",
        "................",
        "................"
      ]
    }
  };

  const OPENEMU_CONSOLE_ICONS = new Set([
    "32x", "3do", "3ds", "amiga", "arcade", "atari2600", "atari5200", "atari7800", "atari8bit",
    "c64", "colecovision", "dos", "dreamcast", "famicom", "gamecube", "gamegear", "gb", "gba",
    "genesis", "intellivision", "jaguar", "lynx", "msx", "n64", "nds", "neogeopocket", "nes",
    "odyssey2", "pcengine", "pcenginecd", "pcfx", "pokemonmini", "ps1", "ps2", "psp", "saturn",
    "segacd", "sg1000", "sms", "snes", "supervision", "tg16", "tgcd", "vectrex", "virtualboy",
    "vmu", "wii", "wonderswan"
  ]);

  function renderConsoleMiniIcon(consoleType) {
    if (OPENEMU_CONSOLE_ICONS.has(consoleType)) {
      return `<img src="/console-icons/${consoleType}.png" alt="" class="console-openemu-icon" />`;
    }
    if (consoleType === "atari") {
      return `<img src="/console-icons/atari2600.png" alt="" class="console-openemu-icon" />`;
    }
    if (consoleType === "pc") {
      return `<img src="/console-icons/nav_pc.png" alt="" class="console-openemu-icon" />`;
    }
    const spec = PIXEL_ICONS[consoleType] || PIXEL_ICONS.generic;
    return buildPixelSvg(spec.rows, spec.palette);
  }

  const PS_COLOR_SVG = `<svg viewBox="0 0 32 24" class="ps-mini-logo"><path fill="#df2b26" d="M12.2 2v19.2l4.4 1.4V6.4c0-1.4.6-2 1.6-1.7 1 .3 1.4 1.2 1.4 2.5v5.5c2.7 1.3 4.8 0 4.8-3.4 0-3.5-1.3-5.2-5-6.4C17.2 2.2 14.3 1.8 12.2 2z"/><path fill="#0070cc" d="M11.6 15.6l-7.2 2.6c-1.8.7-2.2 1.8-.8 2.5 1.4.7 3.8.7 5.6 0l2.4-.9v-4.2z"/><path fill="#f2af00" d="M20.2 14.5l-3.4 1.2v4.3l7.9-2.8c1.7-.6 2-1.7.6-2.4-1.3-.6-3.4-.8-5.1-.3z"/></svg>`;
  const PS_WHITE_SVG = `<svg viewBox="0 0 32 24" class="ps-mini-logo"><path fill="#fff" d="M12.2 2v19.2l4.4 1.4V6.4c0-1.4.6-2 1.6-1.7 1 .3 1.4 1.2 1.4 2.5v5.5c2.7 1.3 4.8 0 4.8-3.4 0-3.5-1.3-5.2-5-6.4C17.2 2.2 14.3 1.8 12.2 2z"/><path fill="#fff" d="M11.6 15.6l-7.2 2.6c-1.8.7-2.2 1.8-.8 2.5 1.4.7 3.8.7 5.6 0l2.4-.9v-4.2z"/><path fill="#fff" d="M20.2 14.5l-3.4 1.2v4.3l7.9-2.8c1.7-.6 2-1.7.6-2.4-1.3-.6-3.4-.8-5.1-.3z"/></svg>`;
  const SWITCH_SVG = `<svg viewBox="0 0 24 24" class="sw-mini-logo"><path fill="#fff" d="M10.5 3H7.2C4.9 3 3 4.9 3 7.2v9.6C3 19.1 4.9 21 7.2 21h3.3V3zm-3.2 7.2c-1 0-1.8-.8-1.8-1.8s.8-1.8 1.8-1.8 1.8.8 1.8 1.8-.8 1.8-1.8 1.8zM16.8 3h-3.6v18h3.6c2.3 0 4.2-1.9 4.2-4.2V7.2C21 4.9 19.1 3 16.8 3zm-.3 11.4c-1 0-1.8-.8-1.8-1.8s.8-1.8 1.8-1.8 1.8.8 1.8 1.8-.8 1.8-1.8 1.8z"/></svg>`;
  const XBOX_ORB_SVG = `<svg viewBox="0 0 24 24" class="xb-mini-logo"><circle cx="12" cy="12" r="10" fill="#d9dee4"/><path fill="#5eb618" d="M5.2 6.8c2.2-2.2 5.3-3.1 6.8-3.1s4.6.9 6.8 3.1c-2.5.4-5 2-6.8 3.9-1.8-1.9-4.3-3.5-6.8-3.9zM6 17.5c1.8-3 4.2-5.4 6-6.9 1.8 1.5 4.2 3.9 6 6.9-1.1 1.1-3.3 2.5-6 2.5s-4.9-1.4-6-2.5z"/></svg>`;
  const WIN_ORB_SVG = `<svg viewBox="0 0 24 24" class="win-mini-logo"><circle cx="12" cy="12" r="10" fill="#e6f2ff"/><path fill="#f25022" d="M6.2 7.2h5.2v4.3H6.2z"/><path fill="#7fba00" d="M12.4 7.2h5.4v4.3h-5.4z"/><path fill="#00a4ef" d="M6.2 12.4h5.2v4.4H6.2z"/><path fill="#ffb900" d="M12.4 12.4h5.4v4.4h-5.4z"/></svg>`;

  function escapeHtml(str) {
    return String(str == null ? "" : str)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function sanitizeUrl(url, allowDataImage) {
    const raw = String(url || "").trim();
    if (!raw) return "";
    if (/[\r\n"'<>`]/.test(raw)) return "";
    if (raw.startsWith("/") && !raw.startsWith("//")) return raw;
    const lower = raw.toLowerCase();
    if (lower.startsWith("https://") || lower.startsWith("http://")) return raw;
    if (allowDataImage && /^data:image\/(png|jpeg|jpg|webp|gif);base64,/i.test(raw)) return raw;
    return "";
  }

  function safeCssUrl(url) {
    const clean = sanitizeUrl(url, true);
    return clean ? `url('${clean.replace(/'/g, "%27")}')` : "none";
  }

  function buildArtInner(coverUrl, title, initials) {
    const safeCover = sanitizeUrl(coverUrl, true);
    if (safeCover) {
      return `<img class="shell-art-img" src="${escapeHtml(safeCover)}" alt="${escapeHtml(title)}" loading="lazy" decoding="async" />`;
    }
    return `<div class="shell-art-placeholder">
      <div class="shell-monogram">${escapeHtml(initials)}</div>
      <span>${escapeHtml(title)}</span>
    </div>`;
  }

  function renderConsoleShell(opts) {
    const consoleType = opts.consoleType || "generic";
    const coverUrl = opts.coverUrl || "";
    const title = opts.title || "";
    const initials = opts.initials || "JG";
    const art = buildArtInner(coverUrl, title, initials);

    switch (consoleType) {
      case "ps2":
        return `
          <div class="cshell cshell-ps2">
            <div class="cshell-ps2-header">
              <span class="cshell-ps2-brand">PlayStation<sub>2</sub></span>
              ${PS_COLOR_SVG}
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "ps3":
        return `
          <div class="cshell cshell-ps3">
            <div class="cshell-ps3-lip"><span>Blu-ray Disc</span></div>
            <div class="cshell-ps3-header">
              <span class="cshell-ps3-brand">${PS_WHITE_SVG} <b>PS3</b></span>
              <span class="cshell-ps3-net">PlayStation</span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "ps4":
        return `
          <div class="cshell cshell-ps4">
            <div class="cshell-ps4-header">
              <span class="cshell-ps4-brand">${PS_WHITE_SVG} <b>PS4</b></span>
              <span class="cshell-ps4-tag">Only On PlayStation</span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "ps5":
        return `
          <div class="cshell cshell-ps5">
            <div class="cshell-ps5-header">
              <span class="cshell-ps5-brand">${PS_WHITE_SVG} <b>PS5</b></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "ps1":
        return `
          <div class="cshell cshell-ps1">
            <div class="cshell-ps1-spine">
              ${PS_COLOR_SVG}
              <span class="cshell-ps1-text">PlayStation</span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "psp":
        return `
          <div class="cshell cshell-psp">
            <div class="cshell-psp-header">
              <span class="cshell-psp-brand">${PS_WHITE_SVG} <b>PSP</b></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "switch":
        return `
          <div class="cshell cshell-switch">
            <div class="cshell-switch-notch"></div>
            <div class="cshell-switch-sticker">
              <div class="cshell-switch-top">
                ${SWITCH_SVG}
                <div class="cshell-switch-word">
                  <small>NINTENDO</small>
                  <strong>SWITCH</strong>
                </div>
              </div>
              <div class="cshell-art-slot">${art}</div>
              <div class="cshell-switch-code">HAC-USA</div>
            </div>
            <div class="cshell-cart-tri"></div>
          </div>`;

      case "n64":
      case "snes": {
        const isN64 = consoleType === "n64";
        return `
          <div class="cshell cshell-retro-cart ${isN64 ? "is-n64" : "is-snes"}">
            <div class="cshell-retro-ribs left"><span></span><span></span><span></span><span></span></div>
            <div class="cshell-retro-ribs right"><span></span><span></span><span></span><span></span></div>
            <div class="cshell-retro-sticker">
              <div class="cshell-retro-strip">${isN64 ? "NINTENDO 64" : "SUPER NINTENDO"}</div>
              <div class="cshell-art-slot">${art}</div>
            </div>
            <div class="cshell-retro-grip"></div>
          </div>`;
      }

      case "gba":
        return `
          <div class="cshell cshell-gba">
            <div class="cshell-gba-lip">GAME BOY ADVANCE</div>
            <div class="cshell-gba-sticker">
              <div class="cshell-art-slot">${art}</div>
            </div>
            <div class="cshell-cart-tri"></div>
          </div>`;

      case "gb":
        return `
          <div class="cshell cshell-gb">
            <div class="cshell-gb-top">
              <div class="cshell-gb-oval">Nintendo <b>GAME BOY</b></div>
            </div>
            <div class="cshell-gb-sticker">
              <div class="cshell-art-slot">${art}</div>
            </div>
            <div class="cshell-cart-tri"></div>
          </div>`;

      case "3ds":
        return `
          <div class="cshell cshell-3ds">
            <div class="cshell-3ds-header">
              <span class="cshell-3ds-nintendo">NINTENDO</span>
              <span class="cshell-3ds-logo"><b>3</b><span class="cshell-3ds-ds">DS</span></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "nds":
        return `
          <div class="cshell cshell-nds">
            <div class="cshell-nds-sticker">
              <div class="cshell-nds-top">NINTENDO <b>DS</b></div>
              <div class="cshell-art-slot">${art}</div>
            </div>
          </div>`;

      case "xbox360":
      case "xbox": {
        const is360 = consoleType === "xbox360";
        return `
          <div class="cshell cshell-xbox ${is360 ? "is-360" : ""}">
            <div class="cshell-xbox-header">
              <span class="cshell-xbox-brand">${XBOX_ORB_SVG} <b>${is360 ? "XBOX 360" : "XBOX"}</b></span>
              <span class="cshell-xbox-swoosh"></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;
      }

      case "pc":
        return `
          <div class="cshell cshell-pc">
            <div class="cshell-pc-header">
              <span class="cshell-pc-brand">${WIN_ORB_SVG} <span>Games<small>for Windows</small></span></span>
              <span class="cshell-pc-dvd">PC</span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "wii":
        return `
          <div class="cshell cshell-wii">
            <div class="cshell-wii-header">
              <span class="cshell-wii-brand">Wii</span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "gamecube":
        return `
          <div class="cshell cshell-gamecube">
            <div class="cshell-gc-header">
              <span class="cshell-gc-cube"></span>
              <span class="cshell-gc-brand"><small>NINTENDO</small><b>GAMECUBE</b></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      case "genesis":
        return `
          <div class="cshell cshell-genesis">
            <div class="cshell-genesis-header">
              <span class="cshell-genesis-badge"><small>SEGA</small><b>GENESIS</b></span>
            </div>
            <div class="cshell-art-slot">${art}</div>
          </div>`;

      default:
        return `
          <div class="cshell cshell-generic">
            <div class="cshell-art-slot">${art}</div>
          </div>`;
    }
  }

  global.TiltyShells = {
    detectConsoleType: detectConsoleType,
    renderConsoleShell: renderConsoleShell,
    renderConsoleMiniIcon: renderConsoleMiniIcon,
    escapeHtml: escapeHtml,
    sanitizeUrl: sanitizeUrl,
    safeCssUrl: safeCssUrl
  };
})(window);
