# SDK-style plugin projects

We're moving plugin `.csproj` files from the legacy format (`ToolsVersion="14.0"`,
`packages.config`, `xcopy` post-build events) to SDK-style projects, one plugin at a
time. Every plugin not listed here still builds exactly as before. Converted so far:

- **Pilot:** org.secc.LinkList, org.secc.Search
- **SDK-style, but not on the shared targets:** org.secc.RegistrationCart. It predates them: it
  still takes Rock from the `RockRMS.*` packages and copies its own DLL (its
  `CopyPluginToRockWebBin` target, which also skips the copy when `CopyToRockWeb` is `false`).
  Don't use it as a model.
- **Batch 2 (ROCK-9527):** org.secc.AI, org.secc.ChangeManager, org.secc.ConnectionsDigest,
  org.secc.PersonMatch, org.secc.RecurringCommunications, org.secc.SmsCapture,
  org.secc.WorkflowLauncher

## How it works

Three files at the repo root do the shared work:

- **`Directory.Build.props`** finds RockWeb and sets `RockWebPath` / `RockBin`.
  First match wins:
  1. `/p:RockWebPath=...` passed explicitly (BuildPlugin.ps1, CLI, CI)
  2. `$(SolutionDir)RockWeb` when building from a solution in the Rock folder
  3. `..\RockWeb` (pipeline layout: RockPlugins checked out inside Rock)
  4. `..\Rock\RockWeb` (local layout: `Rock` and `RockPlugins` side by side)

  It also re-imports the parent `Directory.Build.props` (Rock's, which sets `PathMap`).
- **`Directory.Build.targets`** adds the Rock references, keeps `org_secc\**` out of
  compilation, and copies the plugin into RockWeb after each build.
- **`Directory.Build.rsp`** adds `-restore` to every `msbuild.exe`, `dotnet build` and
  `dotnet msbuild` command run on a project under the repo. SDK projects fail with
  `NETSDK1004` if they aren't restored. The pipeline restores on its own
  (`Tools/pipeline-build-plugins.ps1` builds one generated solution with `/restore`); this
  file covers every other command line. Visual Studio restores on its own and doesn't read this file.
  Restore doesn't restore `packages.config` packages (`RestorePackagesConfig` is off), so
  legacy projects still take theirs from the `packages` folder. Every command now restores,
  including `-t:Clean`; pass `-restore:false` to skip it (for example, with no NuGet feed access).

The props and targets files apply to every project under the repo, legacy ones included. So everything
that changes a build is gated on an SDK-style project opting in. Legacy projects
evaluate identically with or without these files.

### Rock comes from RockWeb\Bin, not NuGet

Plugins compile against the Rock DLLs we actually build and deploy (`RockWeb\Bin`, with
`Private=false`, so they are never copied or shipped). We don't use the `RockRMS.*`
NuGet packages. Spark doesn't publish one for every hotfix (there is none for 16.12),
and they would never include changes from our own Rock fork.

That means **secc/Rock must be built first**. If it isn't, the build stops with one
clear error telling you where it looked.

## Project settings

| Setting | Meaning |
|---|---|
| `<IsRockPlugin>true</IsRockPlugin>` | Plugin that deploys to RockWeb. Turns everything below on. |
| `<IsRockPluginTest>true</IsRockPluginTest>` | Test project: same Rock references, but copied locally (`Private=true`) so the test host can load them. Nothing deployed. |
| `<RockReference Include="Rock.Rest;Rock.Blocks" />` | Add any DLL from `RockWeb\Bin` on top of the defaults. |
| `<RockDefaultReferences>false</RockDefaultReferences>` | Skip the defaults and list every `RockReference` yourself. |
| `<RockWebContent Include="Themes\**" RockWebDir="Themes" />` | Extra files to copy into RockWeb (replaces the non-`org_secc` `xcopy` lines). |
| `<CopyToRockWeb>false</CopyToRockWeb>` | Build without deploying. |

Default references: `Rock`, `Rock.Common`, `Rock.Enums`, `Rock.Lava.Shared`,
`Rock.ViewModels`, `DotLiquid`, `EntityFramework`, `Newtonsoft.Json`.

On every build, the plugin DLL and PDB go to `RockWeb\Bin`, `org_secc\**` goes to
`RockWeb\Plugins\org_secc`, and `RockWebContent` items go to `RockWeb\<RockWebDir>`.

## Converting a plugin (checklist)

Start from `org.secc.Search/org.secc.Search.csproj`. Then:

1. **Compare the old `<Compile>` list to the `.cs` files on disk** (outside `org_secc`,
   `bin`, `obj`). SDK projects compile every `.cs` file. Anything on disk that the old
   project didn't list will start compiling: delete it, or add `<Compile Remove>`.
2. **`Properties\AssemblyInfo.cs`?** Set `<GenerateAssemblyInfo>false</GenerateAssemblyInfo>`
   (otherwise you get duplicate attribute errors). Set it too when the plugin has no
   `AssemblyInfo.cs` at all (org.secc.WorkflowLauncher), so the assembly keeps version
   0.0.0.0 instead of gaining generated attributes.
3. **Output folder.** The pipeline doesn't read `bin\` (the DLL reaches RockWeb through
   the copy target), but if a script of yours picks up `bin\Debug\` / `bin\Release\`, set
   `<AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>`.
4. **References.**
   - Anything Rock ships in `RockWeb\Bin` (Rock.*, DotLiquid, EF, Newtonsoft, Web API,
     HtmlAgilityPack, Quartz, …) → `RockReference`. That includes things the old project
     pulled from a `packages\` folder. They were often stale (EF 6.1.3 vs Rock's 6.4.4).
   - Only genuinely plugin-owned third-party libraries → `PackageReference`. Watch for
     packages that drag in an old `Newtonsoft.Json`. `Microsoft.AspNet.WebApi.Core`
     pulls 6.0.4 and wins over Rock's 13.0. Use `RockReference` for those instead.
   - Framework assemblies that aren't implicit in SDK net472 projects must be listed:
     `System.Web`, `System.Net.Http`, `System.ComponentModel.Composition`,
     `System.ComponentModel.DataAnnotations`, `Microsoft.CSharp`, …
   - Before adding a `PackageReference`, check whether the old post-build copied that DLL
     into RockWeb. If it didn't, and Rock itself ships that DLL (it is in Rock's own
     `packages.config`, not just in `RockWeb\Bin` because another plugin copies it there), the
     plugin was already running on Rock's copy, so it is a `RockReference`
     (org.secc.ChangeManager and `Hashids.net`).
   - Delete `packages.config` and `App.config`. A class library's config file is never
     read at runtime (RockWeb's `web.config` is), and the binding redirects in ours are stale.
   - Don't add `SparkDevNetwork.Rock.Build.Tasks`. Its copy step no-ops outside a
     rock-dev-tool layout, and its props blank out `RockWebPath`. `SparkDevNetwork.Rock.Analyzers`
     is fine.
5. **Post-build events.** Delete the `PostBuildEvent`. The `org_secc` and DLL/PDB copies
   are automatic. If the old project had no post-build copy at all (org.secc.AI), set
   `<CopyToRockWeb>false</CopyToRockWeb>` so the conversion doesn't start deploying it. Turn every other `xcopy` line into a `RockWebContent` item (or a small
   target for anything unusual, like Sass's LibSass runtimes).
6. **Verify.**
   - The build is clean and only the intended `.cs` files compile
     (`dotnet msbuild -getItem:Compile`).
   - The DLL's types, members and assembly references match the legacy build.
   - The right files land in RockWeb.
   - Tests still pass.
   - Smoke-test the plugin's blocks in Rock.

## In the pipeline

The "Build Plugins" step of the Azure DevOps "Rock v16" build only runs
`Tools/pipeline-build-plugins.ps1`, so the rules below change through pull requests:

- **Every `*.csproj` under `Plugins/` is built, at any depth.** A converted plugin can keep
  `Plugins/org.secc.Foo/org.secc.Foo.csproj` or nest it as
  `Plugins/org.secc.Foo/org.secc.Foo/org.secc.Foo.csproj` next to `org.secc.Foo.Tests` and
  an Obsidian project. Project names must be unique.
- **`*.Tests` projects are skipped.** The pipeline only runs `org.secc.Test`.
- **Obsidian front ends are built** wherever an `obsidian.config.json` sits: `npm ci`,
  `npm run build`, then `dist/` is copied to the RockWeb folder after `RockWeb/` in the
  config's `destination`. Node 22 is installed earlier in the pipeline.
- **The build fails if an `IsRockPlugin` project's DLL didn't land in `RockWeb\Bin`**, so a
  plugin can't silently ship its old DLL.
- **`BuildPlugin.ps1` scripts are not run.** Anything a plugin needs in RockWeb belongs in
  its project (`RockWebContent`) or its Obsidian config.

## Known gaps

- **Mixed project references.** A legacy project referencing an SDK-style one works at the
  MSBuild level: restoring or building the legacy project restores and builds the SDK-style
  reference (org.secc.PersonMatch, referenced by four legacy plugins and org.secc.Test). The
  SDK-style project ignores an empty `PostBuildEvent`, so a test project that builds it through
  a legacy plugin must pass `CopyToRockWeb=false` on that reference. Its Rock references are
  not copied to the output folder either, so a legacy test project that needs Rock at run time
  has to reference Rock itself (org.secc.Test does). Not yet exercised: an
  SDK-style plugin referencing a legacy one, or converting a project with many dependents
  (org.secc.DevLib).
- **Mac/Linux** can compile SDK-style plugins (the .NET SDK supplies the net472 reference
  assemblies), as long as a built RockWeb\Bin is available. Running the tests there needs
  Mono, and running Rock still needs Windows.

Last updated: 2026-12-24
