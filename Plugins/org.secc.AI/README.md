# org.secc.AI

> Empty scaffold project — no functionality yet; reserved as the home for future AI-related Rock code.

## Overview

This is a freshly-scaffolded, **empty** plugin. It contains a single placeholder type
(`Class1`, with no members) and the default project metadata — nothing is wired into Rock.
It exists as a reserved namespace/assembly (`org.secc.AI`) for future AI-related work, but as
shipped it has no REST endpoints, Lava filters, blocks, jobs, field types, models, or migrations.

## Project Info

- **Project file:** `org.secc.AI.csproj` (SDK-style, `IsRockPlugin`; Rock assemblies from `RockWeb\Bin`, see [README-SdkStyle](../README-SdkStyle.md))
- **Root namespace:** `org.secc.AI`
- **Target framework:** .NET Framework 4.7.2
- **Deploys to:** nothing. The project sets `<CopyToRockWeb>false</CopyToRockWeb>`, so a Visual Studio, MSBuild or pipeline build does not copy the output to `RockWeb/bin/`. The one exception is `Tools/build-plugin.ps1 AI` without `-NoCopy`, which copies the DLL/PDB of any plugin you name

## Project Layout

```
Class1.cs               Empty placeholder class (no members)
/Properties/            AssemblyInfo.cs — default scaffolded assembly metadata
org.secc.AI.csproj      SDK-style library project; gets the default Rock references but uses none of them
```

## Components

None. The only compiled type is an empty `Class1`; there is no Rock-facing functionality to document.

The project gets the default Rock references (`Rock`, `Rock.Common`, `DotLiquid`, `EntityFramework`,
`Newtonsoft.Json`, ...) from the shared targets. Add others, such as `Rock.Rest`, with a
`RockReference` item.

## Dependencies & Integrations

- **Rock:** References `Rock.dll` (shared default) but does not call into it yet.
- **Third-party:** References DotLiquid, EntityFramework, and Newtonsoft.Json (unused as shipped).

## Observations

*Noticed while documenting — not a full audit.*

- **Improvement:** The plugin is an empty scaffold. `Class1.cs` should be replaced with real code or
  the project removed/renamed before relying on the `org.secc.AI` assembly in production.
- **Improvement:** `CopyToRockWeb` is `false` (the old project had no deploy step either), so even
  if code were added, the build output would not be deployed until that line is removed from
  the `.csproj`.
- **Improvement:** `AssemblyInfo.cs` carries empty `AssemblyCompany`/`AssemblyDescription` and a
  generic `"Copyright ©  2024"` rather than Southeast Christian Church attribution.

## Making Changes

- This is the place to add Southeast's AI integrations. Add new `.cs` files (SDK-style project: they
  compile automatically) or replace the placeholder `Class1.cs`.
- Before the assembly can load in Rock, remove `<CopyToRockWeb>false</CopyToRockWeb>`
  from the `.csproj`; the shared targets then copy the DLL to `RockWeb/bin/`.
- For component patterns (REST controllers, Lava filters, jobs), follow established examples such as
  [org.secc.QRManager](../org.secc.QRManager/README.md) and [org.secc.Jobs](../org.secc.Jobs/README.md).

Last updated: 2026-12-11
