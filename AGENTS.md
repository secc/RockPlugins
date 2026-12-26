# RockPlugins agent instructions

This repository contains SECC's custom Rock RMS plugins (Rock 1.16, .NET Framework 4.7.2).
Read and follow [.github/copilot-instructions.md](.github/copilot-instructions.md) for coding
standards, copyright headers and README requirements.

`Plugins/README.md` indexes every plugin; each `Plugins/org.secc.*/README.md` describes that
plugin. Read the plugin's README before changing it. If the README and the code disagree, trust
the code and fix the README in the same change.

## Workspace layout

- This repo sits next to a Rock checkout at `../Rock` (secc/Rock, branch `hotfix-1.16.12`).
  `Tools/build-plugin.ps1` looks for Rock there (`-RockPath` overrides).
- Plugin projects are in `Rock.sln` only locally, added by `Tools/add-plugins-to-solution.ps1`.
  Don't commit that `Rock.sln` change to secc/Rock.
- `../Rock/RockWeb/Plugins/org_secc/*` are directory junctions (older setups: symlinks) to absolute
  paths in this checkout, made by `Tools/symlink-plugins.ps1` without admin rights. Moving
  or renaming this folder breaks them.
- Read Rock platform source from `../Rock` when you need an API or pattern. Don't edit it from
  here; core fixes go to secc/Rock as their own branch.
- Use Git worktrees of this repo for parallel work. Do not create a second clone.
- `RockWeb/` at this repo's root is untracked and large. Scope searches to `Plugins/` (or use
  `git grep`); a recursive grep from the root crawls it and times out.

## Building

Plugins reference Rock as a prebuilt DLL (`$(SolutionDir)RockWeb\Bin\Rock.dll`), so there is
no need to rebuild Rock to build a plugin. Every plugin references Rock from `RockWeb\Bin`,
including the SDK-style projects (see `Plugins/README-SdkStyle.md`). Don't add `RockRMS.*`
packages to any project: Spark doesn't publish a package for every Rock version or hotfix, and
plugins must compile against the Rock we deploy.

- Build with `Tools/build-plugin.ps1` (PowerShell). No arguments builds the plugins changed vs
  `origin/master`; or pass names (`Workflow`, `LinkList,Event`). It warns when `../Rock`
  source is newer than its DLLs in `RockWeb\Bin`, copies the plugin DLL/PDB into
  `RockWeb\Bin`, and runs the plugin's pre/post-build copy steps (third-party DLLs, scripts,
  assets) except the `org_secc` and `Themes` copies. Use `-NoCopy` for a compile check that
  copies nothing and doesn't recycle a running site.
- If the stale-Rock warning appears and the change matters, rebuild Rock once in Visual Studio.
- Plugins whose folder has no `.csproj` are `.ascx`/`.ascx.cs` blocks compiled by RockWeb at
  runtime. There is nothing to build; errors show up only when the page loads, so type-check
  carefully.
- Obsidian UI (a plugin's `*.Obsidian` folder): a solution build does not refresh the JS bundle.
  Run `npm run deploy` in the `.Obsidian` folder, then hard-refresh.
- Run MSBuild from PowerShell, not Git Bash: Bash mangles `/p:` arguments.

## Git and PRs

- PRs target `master`. Put the JIRA key in the branch name and commit subject:
  `ROCK-1234 Short imperative summary`.
- Working copies often hold untracked in-progress files under `Plugins/` and `RockWeb/` that
  aren't part of your change. Stage explicit paths; never `git add -A` or `git add .`. Check
  `git status --short` before committing.
- When a change affects what a plugin does or how it's configured, update its README and end it
  with `Last updated: YYYY-MM-DD`. Write reasons, gotchas and production configuration, not
  inventory that repeats the code.
- Repo files are CRLF in the working copy. `sed -i` from Git Bash strips the CRs; use
  `perl -pi -e` or an editor tool for in-place edits.
- When using GitHub CLI, write long PR bodies to a file and pass `--body-file`.

## Deployment facts

- The pipeline deploys the whole repo at once (every plugin DLL and runtime-compiled block).
  Don't flag deploy-order or version-skew risk between plugins in this repo.
- The pipeline does **not** deploy `Content/` or `Plugins/*/Themes/`. Those are copied by hand
  to the IIS file share, and the prod share is the source of truth. Never copy repo -> share
  blind: compare share, master and the merge base first, and copy back with LF line endings.
- Plugin migrations live in `Migrations/` inside each plugin's project folder and run on app
  start after deploy.

## Rock data and safety

- Never write to a Rock database directly. Data fixes are SQL scripts committed under
  `Tools/<ticket>/` for a person to review and run.
- Never commit credentials, connection strings or API keys.
- On workflow User Entry Forms, a field that isn't Visible must also be not Editable.
