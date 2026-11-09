# Windows 85A native cipher adapter

The restored 140828 crypto classes and PI sender originate from the read-only reference tree `reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src/infra/security/`.

The small C ABI adapter exposes the original fourteen algorithms in their original packet-id modulo order, with the original key sizes and block padding. It builds an x64 Windows DLL with static C++ runtime dependencies; no Linux process or environment is used.

Build with `./build.ps1 -Compiler <x64-mingw-g++.exe>`. The default compiler is the isolated toolchain under `_tmp/toolchain/`; its downloaded release metadata and SHA-256 remain there.

Only the active adapted copies live here. The reference is unchanged. Fixes to a restored algorithm must be documented and checked against client traffic; passing a round-trip test alone does not establish protocol compatibility.
