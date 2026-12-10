# Releasing Performative Mail

This repo builds and publishes standalone **Windows x86_64** (installer + portable zip), **Linux x86_64** (AppImage + portable zip) and **macOS universal** (Apple Silicon + Intel, zip) clients via GitHub Actions (`.github/workflows/release.yml`).

> **Note:** This repository is **public**, so anyone with the link can download GitHub Releases. The Windows installer and game binaries are **unsigned** (no code signing is done), and the macOS app is only **ad-hoc signed** (no Apple Developer ID, not notarized).

## Easiest way for friends to download and play

Go to the repository's **Releases** page and grab the build for your OS (optionally verify downloads against `SHA256SUMS.txt`):

- **Windows (installer — recommended):**
  1. Download `PerformativeMail-<version>-windows-x86_64-setup.exe`.
  2. Double-click the installer. Because the installer and game are **unsigned** (no code-signing certificate), Windows Defender SmartScreen will say *"Windows protected your PC"* — click **More info -> Run anyway**.
  3. Follow the wizard (installs per-user into `%LOCALAPPDATA%\Programs\PerformativeMail` with no admin rights required, adds a Start Menu entry and an optional Desktop shortcut, and offers to launch the game when finished).
  4. Upgrades install cleanly right over an older version; uninstalling from Windows Settings or the Start Menu keeps your save/profile data intact under `%APPDATA%\Godot\app_userdata\Performative Mail\`.
- **Linux (AppImage — recommended):**
  1. Download `PerformativeMail-<version>-linux-x86_64.AppImage`.
  2. Make it executable: `chmod +x PerformativeMail-<version>-linux-x86_64.AppImage`.
  3. Double-click it or run `./PerformativeMail-<version>-linux-x86_64.AppImage` from a terminal. (If your system does not have FUSE, pass `--appimage-extract-and-run`.)
- **macOS (Apple Silicon and Intel):**
  1. Download `PerformativeMail-<version>-macos-universal.zip` and unzip it.
  2. Drag `Performative Mail.app` into **Applications**.
  3. First launch only: the app is not notarized, so macOS blocks a normal double-click. **Right-click -> Open -> Open**. On macOS 15 (Sequoia) and later, try to open it once, then go to **System Settings -> Privacy & Security**, scroll down and click **Open Anyway**. Or run `xattr -dr com.apple.quarantine "/Applications/Performative Mail.app"` in Terminal.
- **Portable `.zip` options (Windows and Linux):**
  - `PerformativeMail-<version>-windows-x86_64.zip` and `PerformativeMail-<version>-linux-x86_64.zip` remain available if you prefer not to install.
  - Extract the **entire** zip so the binary, `PerformativeMail.pck`, and `data_PerformativeMail_<linuxbsd|windows>_x86_64/` stay in the same folder (on Windows, do not launch from inside Explorer's zip preview; on Linux, run `chmod +x PerformativeMail.x86_64` if your extractor dropped permissions).

## Hosting vs joining

Launching the game with no arguments opens the **Main Menu**:

- **Host**: click **Play -> Host Arcade** to open a 1–8 player lobby on **UDP port 24565**. For friends outside your LAN, forward UDP 24565 on your router (or connect via Tailscale / ZeroTier). The Pause Menu (`Esc`) -> **Invite** view displays the join address.
- **Join**: click **Play -> Join** and enter the host's `ADDRESS` or `ADDRESS:PORT` (port defaults to `24565`).
- **Profile**: set your carrier name before joining.

Command-line shortcuts (user flags go after `--`, see `src/App/Boot.cs`; works identically with the `.AppImage`, installed `.exe`, or portable binaries):

```bash
./PerformativeMail.x86_64 -- --join=192.168.1.20           # join directly (or ADDRESS:PORT)
./PerformativeMail.x86_64 -- --port=24600                  # host on another UDP port
./PerformativeMail.x86_64 -- --solo                        # play solo without listening
./PerformativeMail.x86_64 -- --name=Ada --low              # set name, lower graphics for weak GPUs
```

On Windows, pass the same `-- ...` arguments to `PerformativeMail.exe`.

## Cut a release

Push a `v*` tag from `main`:

```bash
git tag v0.1.0
git push origin v0.1.0
```

You do **not** need to run `gh release create` manually — pushing the tag triggers the workflow and creates the release automatically.

- Tags containing a hyphen (for example `v0.2.0-rc1`) are published as GitHub **Pre-releases**.
- Re-running the workflow on an existing tag updates its assets in place (`--clobber`).

## What the workflow does

1. **`validate`**: runs `tools/ci.sh content` so broken content never ships.
2. **`build`** (`linux`, `windows` and `macos` matrix, all on `ubuntu-latest`):
   - Installs .NET 8 and restores cached Godot `4.7.2` (.NET) and per-platform export templates.
   - Linux leg caches pinned `appimagetool` `1.9.1` (`~/.cache/appimagetool`), exports the client once, and produces both the portable `.zip` and `.AppImage`.
   - Windows leg installs `nsis`, cross-exports the client once, and produces both the portable `.zip` and the NSIS `*-setup.exe` installer.
   - macOS leg cross-exports the universal (x86_64 + arm64) `.app` with Godot (publishing the .NET runtime for `osx-x64` and `osx-arm64`), sets the bundle version, **ad-hoc signs** every Mach-O in it with pinned `rcodesign` (apple-codesign 0.29.0, no Apple account needed) and zips it as `PerformativeMail-<version>-macos-universal.zip`. The export enables `textures/vram_compression/import_etc2_astc` only for that export (Godot requires it for arm64) and restores `project.godot` afterwards.
   - Uploads `release-linux`, `release-windows` and `release-macos` workflow artifacts (kept 14 days).
3. **`publish`** (runs **only** on `v*` tag pushes):
   - Downloads all five artifacts (Linux AppImage + zip, Windows Setup.exe + zip, macOS zip), generates `SHA256SUMS.txt`, and creates (or updates) the GitHub Release with auto-generated release notes.

## Test the pipeline without releasing

Go to **Actions -> Release -> Run workflow** in GitHub (optionally enter a custom `version` string; otherwise it uses `dev-<short-sha>`). Download the `release-linux` and `release-windows` artifacts from the completed run. Manual dispatches without `mac_tag` never create or modify a GitHub Release.

## Attach a macOS build to an existing release

To add (or refresh) the macOS download for a release that was cut before macOS support existed, run **Actions -> Release -> Run workflow** on `main` with **`mac_tag`** set to the tag (for example `v0.2.0`), or:

```bash
gh workflow run release.yml -R gfed-official/mailgame --ref main -f mac_tag=v0.2.0
```

Only the macOS leg runs. It builds the game from that **tag's** code (the tag is never moved) with the export tooling (`tools/export-release.sh`, `export_presets.cfg`) from the workflow's own commit, uploads `PerformativeMail-<tag>-macos-universal.zip` to that tag's release, and refreshes `SHA256SUMS.txt` (other lines kept, any old macOS line replaced).

## Local export & templates

Export locally from Linux (requires Godot `4.7.2` .NET, .NET 8 SDK; `nsis` for `windows-installer`/`all`; `curl` on first `appimage`/`all` run to cache `appimagetool` `1.9.1` into `~/.cache/appimagetool/`):

```bash
tools/export-release.sh linux              # Linux portable zip
tools/export-release.sh appimage           # Linux single-file AppImage
tools/export-release.sh windows            # Windows portable zip (cross-exported from Linux)
tools/export-release.sh windows-installer  # Windows NSIS Setup.exe (needs makensis / nsis)
tools/export-release.sh macos              # macOS universal .app zip, ad-hoc signed (needs rcodesign + macos.zip template)
tools/export-release.sh all v0.1.0         # zips + AppImage + Setup.exe + SHA256SUMS.txt
```

`macos` is not part of `all`; it needs `rcodesign` on `PATH`, in `~/.cache/rcodesign/`, or via `RCODESIGN=...`, and does not support `SKIP_EXPORT`. It cannot be launch-tested without a Mac: verify the zip layout, the universal binary (`file`), and the ad-hoc signatures (`rcodesign print-signature-info`).

Artifacts are written to `release-build/` (git-ignored). Version defaults to `git describe --tags --always --dirty` (or `dev`). Set `SKIP_EXPORT=1` when invoking `appimage` or `windows-installer` to repackage an already-exported `release-build/<platform>/` folder without re-running Godot.

If the matching export templates are not installed, the script exits `3` and prints what is missing. To install them manually:

1. Download `Godot_v4.7.2-stable_mono_export_templates.tpz` from:
   `https://github.com/godotengine/godot/releases/download/4.7.2-stable/Godot_v4.7.2-stable_mono_export_templates.tpz`
2. Extract the files needed for your target from `templates/` into `~/.local/share/godot/export_templates/4.7.2.stable.mono/`:
   - Linux: `linux_release.x86_64`, `linux_debug.x86_64`, `version.txt`
   - Windows: `windows_release_x86_64.exe`, `windows_debug_x86_64.exe`, `version.txt`
   - macOS: `macos.zip`, `version.txt`

## Export preset & packaging notes

- **Application icon**: `project.godot` sets `config/icon="res://icon.png"` (256 px). On Windows, `application/modify_resources=false` stays disabled because builds cross-export from Linux without `rcedit`/Wine; instead, `tools/release/installer.nsi` uses `tools/release/icon.ico` for the installer, uninstaller, Start Menu/Desktop shortcuts, and Add/Remove Programs icon. On Linux, `tools/release/appimage.sh` embeds `icon.png` into the AppDir root and `usr/share/icons/hicolor/256x256/apps/`.
- **Windows console wrapper (`debug/export_console_wrapper=0`, off)**:
  <!-- Justification for keeping the Windows console wrapper disabled on friends-only builds. -->
  Left off so friends get a single unambiguous `PerformativeMail.exe` instead of a second `.console.exe` that can confuse non-technical players or trigger a second unsigned SmartScreen prompt. Godot still writes logs to `%APPDATA%\Godot\app_userdata\Performative Mail\logs\`, and CLI flags (`-- --join=...`) still work. If live console stdout on Windows is ever needed, set `debug/export_console_wrapper=2` on `[preset.2.options]` in `export_presets.cfg` and include `windows_release_x86_64_console.exe` + `windows_debug_x86_64_console.exe` in `tools/export-release.sh` and `.github/workflows/release.yml`.
