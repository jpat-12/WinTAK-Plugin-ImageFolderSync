# CLAUDE.md: WinTAK-Plugin-ImageFolderSync

Facts the code can't show. Features, setup and packaging details: README.md.

## Framework
Plugin work follows the TAK-Template-AgentWorkspace framework: its root CLAUDE.md plus
`templates/claude/CLAUDE.wintak.md`. Run the template's secret-scan preflight and stage
files by name before every commit.

## Build environment
- WinTAK plugin, .NET Framework 4.8, x64 (`PlatformTarget`). One build per WinTAK version:
  `-p:WinTakSdkVersion=` (default 5.6.0.151) must match the installed WinTAK and sets the
  `TakSdkVersion` attribute, manifest and file name.
- WinTAK DLLs come from `WinTakDir`, or for the default version from `libs\` if present
  (gitignored; list in README). Never commit them.
- Python 3 on PATH: the Release build's `PackageWpk` target runs `build-wpk.py`.
- Build: `msbuild ImageFolderSync.sln /p:Configuration=Release "/p:Platform=Any CPU"`
  (writes `bin\Release\WinTAK-Plugin-ImageFolderSync-<WpkVersion>-5.6-civ-release.wpk`). Debug copies the DLL
  into the local WinTAK `Plugins` folder.
- Tests (Windows only, no WinTAK DLLs, not in the .sln): `dotnet test ImageFolderSync.Tests`
  (net8.0-windows; test JPEGs are generated in memory, no photos committed).

## Versioning
- `<WpkVersion>` in `ImageFolderSync.csproj` is the release version. Bump PATCH only
  unless Jon asks otherwise.

## Never run without Jon asking
- Anything that pushes, tags, or creates a GitHub release / uploads a `.wpk`.
- Never commit `libs\`, `bin\`/`obj\`, `.wpk` files, real photos, or signing certs.

## Done means
- Release build succeeds and produces the `.wpk`.
- `dotnet test ImageFolderSync.Tests` passes.
- Secret-scan preflight clean.
