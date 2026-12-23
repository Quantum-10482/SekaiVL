# Third-party code

## vgmstream — clHCA decoder

- Files: `Assets/Scripts/Assembly-CSharp/ReSekai.Common/Native~/macOS/third_party/vgmstream/clhca.c`, `clhca.h`, `clhca_data.h`
  (unchanged; commit in `COMMIT` beside them). Used by the macOS sound library to decode HCA.
- Source: https://github.com/vgmstream/vgmstream
- Licence: ISC, text in `third_party/vgmstream/COPYING`:

```
Copyright (c) 2008-2025 Adam Gashlin, Fastelbja, Ronny Elfert, bnnm,
                        Christopher Snowhill, NicknineTheEagle, bxaimc,
                        Thealexbarney, CyberBotX, EdnessP, et al

Portions Copyright (c) 2004-2008, Marko Kreen
Portions Copyright 2001-2007  jagarl / Kazunori Ueno <jagarl@creator.club.ne.jp>
Portions Copyright (c) 1998, Justin Frankel/Nullsoft Inc.
Portions Copyright (C) 2006 Nullsoft, Inc.
Portions Copyright (c) 2005-2007 Paul Hsieh
Portions Copyright (C) 2000-2004 Leshade Entis, Entis-soft.
Portions Public Domain originating with Sun Microsystems

Permission to use, copy, modify, and distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
```

The ACB/AWB readers (`rs_utf.c`, `rs_acb.c`) are written for this project from the format as vgmstream's `cri_utf.c`,
`acb.c` and `awb.c` document it; the time stretch in `rs_voice.c` follows the method of SoundTouch's TDStretch (no
SoundTouch code is included).

## Purism Core — Live2D core library (macOS)

- File: `Assets/Scripts/Assembly-CSharp/ReSekai.Common/Native~/macOS/third_party/purismcore/PurismCoreBundle.h`
  (release asset `PurismCoreBundle-v1.1.0.h`, unchanged; version and checksum in `VERSION` beside it). Compiled into the
  macOS build of an app that shows Live2D models (SekaiST).
- Source: https://github.com/SakuraMotion/PurismCore
- Licence: MIT, text in `third_party/purismcore/LICENSE`:

```
MIT License

Copyright (c) 2026 Sakura Motion Project. <https://sakura2d.org/>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## xLua — Lua for the game's scripts (macOS)

- Files: `Assets/Scripts/Assembly-CSharp/ReSekai.Common/Native~/macOS/third_party/xlua/` (from xLua's `build/` folder,
  unchanged: `xlua.c`, `i64lib.c`, `memory_leak_checker.c`, Lua 5.3.5's `src`, LuaSocket; `luaconf.h` is `luaconf.h.in`
  with `LUA_IDSIZE` 120 as xLua's CMakeLists sets it; archive checksum in `VERSION` beside them). Compiled into
  `xlua.bundle` in the macOS build of an app that has the xLua library for the other platforms (SekaiMS).
- Source: https://github.com/Tencent/xLua
- Licence: MIT (xLua, Copyright (C) 2016 THL A29 Limited, a Tencent company), with Lua (MIT, Copyright (C) 1994-2016
  Lua.org, PUC-Rio) and LuaSocket (MIT, Copyright 1999-2013 Diego Nehab). The full text, with the notices of the
  parts, is `third_party/xlua/LICENSE.TXT`.

## Source Han Sans — interface font (Chinese)

- Files: `Assets/Scripts/Assembly-CSharp/ReSekai.Common/Resources/resekai/ReSekaiCJK-Medium.otf`, `ReSekaiCJK-Bold.otf`
  (Source Han Sans SC Medium and Bold 2.004, cut down with fontTools to the 12 339 characters of the Web build's
  `WebFonts/ReSekaiCJK-Regular.otf` and, as the licence requires of a modified version, renamed: "ReSekai CJK Medium",
  "ReSekai CJK Bold") and `WebFonts/ReSekaiCJK-Regular.otf` (the Regular weight, same characters, for the Web build).
  Text of the apps' own interface on every platform.
- Source: https://github.com/adobe-fonts/source-han-sans
- Licence: SIL Open Font License 1.1, Copyright 2014-2025 Adobe (http://www.adobe.com/), with Reserved Font Name
  'Source'. The full text is beside the fonts: `Resources/resekai/ReSekaiCJK-OFL.txt`, `WebFonts/LICENSE-SourceHanSans.txt`.

The other faces of the interface: JetBrains Mono and Space Grotesk (OFL 1.1, texts beside them in `Resources/resekai`), and
the game's own Rodin (`Assets/Resources/font`, part of the game's assets, not redistributed apart from them).
`Resources/resekai/rodin-coverage.bytes` is only a list of which characters that font has (one bit each), made from its
character map.
