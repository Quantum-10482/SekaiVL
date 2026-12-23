// The macOS "Live2DCubismCore" library of the apps that show Live2D models: Purism Core (third_party/purismcore, MIT),
// an open implementation of the Cubism Core API, compiled from its single-file source. The project has the same library
// for Windows (Live2DCubismCore.dll) and Android as binaries only.
// 5.1 is the API the project's Cubism C# binds (Live2D.Cubism.Core.Unmanaged/CubismCoreDll.cs).
#define PSM_COMPAT_VERSION 0x05010000L
#define PSMDEF __attribute__((visibility("default")))
#define PURISM_CORE_IMPLEMENTATION
#include "third_party/purismcore/PurismCoreBundle.h"
