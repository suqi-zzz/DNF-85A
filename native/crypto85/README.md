# Windows 85A native cipher adapter

The restored 140828 crypto classes and PI sender originate from the read-only reference tree `reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src/infra/security/`.

The small C ABI adapter exposes the original fourteen algorithms in their original packet-id modulo order, with the original key sizes and block padding. It builds an x64 Windows DLL with static C++ runtime dependencies; no Linux process or environment is used.

The main MSBuild project compiles and copies this DLL automatically. Run `build.bat` at the repository root with x64 MinGW-w64 GCC on `PATH`. To select a separate compiler installation, set the `NativeCompiler` environment variable or pass `-p:NativeCompiler=<path-to-g++.exe>` to `dotnet build` or `dotnet publish`.

To build only the DLL, run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Compiler <path-to-g++.exe> -OutputDirectory <directory>` from this folder.

Only the active adapted copies live here. The reference is unchanged. Fixes to a restored algorithm must be documented and checked against client traffic; passing a round-trip test alone does not establish protocol compatibility.
