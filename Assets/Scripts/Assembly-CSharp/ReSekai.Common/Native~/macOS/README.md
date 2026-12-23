# macOS build tools (ReSekai's own)

Two things the macOS build needs that the other platforms get elsewhere, both run by `ReSekaiMacBuild`:
the game shaders converted for Metal (`glsl2hlsl.py`, [Shaders](#shaders-glsl2hlslpy)) and the sound library
(`cri_ware_unity`, everything else in this file).

## cri_ware_unity

CRI ships no macOS library that plays the game's sound: ADX LE (the only macOS build there is) turns the game's HCA data into
noise. So on macOS the players load this library instead. It exports every name the game's CRI scripts import from
`cri_ware_unity` and does the CRI Atom calls the players make itself:

- **ACB/AWB** cue sheets read directly (`rs_utf.c`, `rs_acb.c`; table layout as documented by vgmstream).
- **HCA** decoded with vgmstream's clHCA (`third_party/vgmstream`, ISC licence, see `COPYING`; commit in `COMMIT`).
- **Mixer** (`rs_audio.c`): players, playbacks, start offset, pause/resume, Prepare, stop, fader cross-fades (`IsFading`), loops
  (`LimitLoopCount`), cue limits (how many of one cue sound at once: the hold sound 1, the tap sounds 2), volume, pitch, AISAC volume graphs (ACF global AISACs and ACB local AISACs), output analyzers (PCM capture for the recorder, RMS for lip sync, spectrum for the UI: even bands, see rs_audio.c),
  `MasterOut` bus volume, the whole-mix pause, and the time stretch voice pool (0.5×/0.75×/2× with the pitch kept).
- **Output**: CoreAudio at 48 kHz; with `RESEKAI_CRI_SILENT=1` no audio device at all, the mixer runs on a timer instead
  (tests, recording without sound).
- **Headphone spatial audio** (`rs_spatial.c`, players only, off unless switched on): after the mix, the left and right
  channels become two virtual speakers rendered by Apple's AUSpatialMixer (two mono point sources, headphone output type,
  no distance attenuation, -5 dB (about 4 dB quieter than the plain mix), peaks above -1 dBFS rounded off, 20 ms cross-fade on switching, optional AirPods head
  tracking). Exported as `resekai_spatial_enable` / `_place` / `_info` for `ReSekaiSpatialAudio` (not CRI names). Analyzers
  and captures come before it, so recordings stay plain stereo; never switched on, the output is untouched.
- Every other imported name is a stub that returns 0 and logs its name once.

No CRI code is used and nothing from CRI's SDK is needed to build or run it. The CueInfo default values were taken from
what CRI's plugin reports for a cue (measured).

### Build

`build.sh <output>`; `ReSekaiMacBuild` runs it after every macOS build and puts the result into
`<app>/Contents/PlugIns/cri_ware_unity.bundle`. Needs the Xcode command line tools (clang, python3).
`gen_native.py` writes the exported entry points from `imports.tsv` and the `RS_API rs_…` functions in `rs_audio.c`.
When the game's CRI scripts change, compare the built assemblies' imports with `imports.tsv`: `check_imports.py`
(usage in the file) lists new and dropped names.

### Environment

| variable | effect |
| --- | --- |
| `RESEKAI_CRI_SILENT=1` | no audio device; the mixer runs in real time on a timer |
| `RESEKAI_CRI_DEVICE_MUTE=1` | the audio device drives the mixer but receives silence (device path tested without sound) |
| `RESEKAI_CRI_SHIM_LOG=<file>` | log file (default stderr): cue sheets, starts and stops, stubs reached, output latency, slow device callbacks |
| `RESEKAI_CRI_SPATIAL_DUMP=<file>` | what the device would get after spatial audio (float32 L R); with the two above, tests it without sound |
| `RESEKAI_CRI_TRACE=<file>` | every entry point counts its calls (order of first call, count, native or stub) |
| `RESEKAI_CRI_DUMP=<file>` | writes the mix as float32 stereo at 48 kHz (for checking against a reference decode) |

### Behaviour and limits

- The audio-synced time (the one the players' clock reads) is the mixed position. The output device's latency is only
  logged: on Bluetooth outputs (100-250 ms) the sound is heard that much after the picture. Taking it off the clock would
  push the players' song restart (at 0.25 s off) and shift recordings by the same amount.
- Times and states follow what CRI's own plugin reports (measured with it): times include the start offset; a started
  playback is Prep until the mixer takes it; Removed playbacks report −1; a player whose playback ended by itself is
  PlayEnd and keeps its last time; `SetStartTime` only affects the next start; parameters are taken at `Start`
  (`Update`/`UpdateAll` re-apply the volume).
- Starting in the middle decodes from one block before the start. HCA's noise filling then uses a different random
  sequence than a decode from the very beginning: the noise-filled bands differ, the rest is identical.
- The time stretch joins sequences where they match best (the method of SoundTouch's TDStretch, written here). The heard
  position stays within about ±10 ms of the reported time on average, ±30 ms within a sequence.
- Not done: ACF buses other than `MasterOut`, categories, non-volume AISAC graphs, 3D positioning, cue/track volumes from the ACB, HCA-MX,
  ADX and other encodings, ciphered HCA. The handles for 3D objects exist but do nothing.

## Live2D core (rs_live2d.c)

SekaiST shows Live2D models through the Cubism Core API (`DllImport("Live2DCubismCore")`). The project has that library
for Windows and Android as binaries of Purism Core, an open implementation (MIT). For macOS `ReSekaiMacBuild` compiles
the same project's single-file source (`third_party/purismcore/PurismCoreBundle.h`, version and checksum in `VERSION`)
into `<app>/Contents/PlugIns/Live2DCubismCore.bundle` with `build_live2d.sh`, for any app that has the library for
another platform. The API level is 5.1, the one the project's Cubism C# binds; `rs_live2d.c` sets it.

After Purism Core or the project's Cubism C# updates: every `csm…` name the C# imports must be exported
(`nm -gU Live2DCubismCore.bundle`), and `csmGetVersion` must answer the level the C# was written for.

## Shaders (`glsl2hlsl.py`)

The project's game shaders exist only as GLSL (HLSLcc's GLES3 output, the files that start with 「从 GLES3 程序重建」);
Metal cannot use them. Before a macOS build `ReSekaiMacBuild` converts every `.shader` under `Assets` that has a
`GLSLPROGRAM` block to HLSL in place, Unity compiles that for Metal itself, and the originals are put back when the
build ends. Nothing is taken from another build of the game.

- The originals wait in `Library/ReSekaiGlslShaders` while a build runs. A build that was killed leaves the shaders
  converted; the next build of any platform through these build scripts puts them back first. Opening the editor or
  building from its menu does not: restore them with git in that case.
- Only `GLSLPROGRAM … ENDGLSL` changes; the ShaderLab around it stays byte-identical.
- No rule names a shader. A construct the converter does not know stops the build with the file and the line, so a
  shader that changed upstream is either converted correctly or reported, never silently wrong.
  `python3 glsl2hlsl.py --check <files>` does the same without writing anything.
- A file whose programs need the `GL_OES_EGL_image_external` extension (Android's external images, which exist in
  OpenGL ES only: CRI's Android movie shaders in SekaiST) is left as it is and listed in the build log. It has no
  program on Metal, as on any device without the extension.

What the conversion has to know beyond syntax (GL and Metal disagree on these, and HLSLcc resolved them for GL):

- A vertex stage that uses no matrix writes clip space by hand (full-screen passes). Its depth goes from GL's −w…w to
  Metal's reversed 0…w, and with `Cull Off` the y axis is turned over, which keeps texture coordinates and picture
  in step the way Unity's own Metal shaders do. Stages that use matrices get the right clip space from Unity's matrices.
- `_BlitTexture` in such a pass (the source of a blit, URP's name) is read through an inline linear clamp sampler, as
  URP's own shaders do. The GLSL carries no sampler states; with the texture's own state the game's post-processing
  wrapped at the picture's borders and fringed along edges (blur and aberration taps).
- `gl_FragCoord.w` is 1/w.

Limits:

- Inline sampler states (`sampler_LinearClamp`, `sampler_PointClamp`, …) are not in the GLSL. Apart from the rule
  above every texture is sampled with its own state, as in the Windows and Android builds; where the game asked for
  another filter, or for the blit source's own state (its plain copy shader does), the result differs slightly.
- Everything is computed in `float`; the game's iOS build uses `half` for `mediump`. Screenshots of the same frame differ
  from the iOS shaders' by about one level of 255 on average, with no visible structure; precision is the likely
  cause, it was not separated from the sampler difference above.
- Movies (CRI Mana) are not played: the sound library has no movie decoder, and `CriCore` turns Mana off on macOS.
- An app without CRI's libraries for the other platforms (SekaiCP) gets no sound library.
- Seven shaders in the project have an empty `SubShader` and print 「Parse error … unexpected '}'」 in every build
  log; they are not GLSL and are not touched.

After the game or the upstream project updates: run `--check` on the shaders, `check_imports.py` on the built
assemblies, build, and play a new MV. Shaders that arrive in the game's own asset bundles are the iOS ones and need
no conversion.

## xLua (SekaiMS)

`build_xlua.sh <output xlua.bundle>` builds Lua 5.3.5 + xLua's C side + LuaSocket from `third_party/xlua` (unchanged files
of xLua's `build/` folder; see `VERSION` there) the way xLua's CMakeLists does for macOS: `-DLUA_USE_MACOSX` for all,
`-DLUA_COMPAT_APIINTCASTS -DLUA_LIB` for the socket files. `ReSekaiMacBuild` runs it after a macOS build of an app that
has `xlua.*` under `Assets/Plugins` and puts the result in `Contents/PlugIns`. The C# side expects library version 105
(`xlua_get_lib_version`); all 114 of its imports are exported.

## Mac manners (`ReSekaiMac.cs`, not in this folder)

No native code: AppKit is reached through the Objective-C runtime from C#. First window sized for the display, a floor
for the interface scale (0.8 x the display's scale), the menus 显示 and 前往 with their shortcuts.
`RESEKAI_MAC_SCALE=2` takes the display for a Retina one (for checking sizes on another display).
An app kept on a removable volume and started from the Finder or a launcher is asked once by macOS whether it may read
that volume; until the answer it does not start (nothing of ours can change that; keep the apps on the internal disk).
