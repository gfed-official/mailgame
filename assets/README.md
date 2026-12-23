# Assets (`assets/`)

Client-only 3D models, textures, and future audio for **Performative Mail** (doc 07 §2). Nothing in `assets/` is read by `src/Sim/` or `src/Server/`, nothing here affects the content hash or network protocol, and the dedicated server export excludes `assets/*`.

## Directory Layout

```text
assets/
  README.md             # This file
  LICENSES.md           # Licence ledger — every asset file must have a row
  check-licenses.sh     # Ledger validator (also invoked by tools/validate-content.sh)
  views.json            # Stable view-id -> imported asset manifest (read by AssetLibrary)
  models/               # Imported .glb 3D models and their Godot .import files
  textures/             # Imported .png/.webp textures and their Godot .import files
  audio/                # (Reserved) imported audio assets
```

Non-shipped reference or AI-helper files must **not** be placed in `models/`, `textures/`, or `audio/`. Keep references under `design/reference/` (or an ignored `assets/reference/` folder carrying `.gdignore`) and record them in `LICENSES.md` flagged as `helper` or `reference`.

## View-ID Mapping (`assets/views.json`)

The client loader (`src/Client/Presentation/AssetLibrary.cs`) reads `res://assets/views.json` once (lazily on first lookup or via `Preload()` at boot) and caches loaded Godot resources so steady-state frames do zero allocations.

Stable view IDs use `<category>.<name>` keys, for example:
- `"prop.mailbox"`
- `"weapon.letter_opener"`

Each entry under `"views"` maps a view ID either to a `res://assets/...` string or an object with an optional per-view triangle budget:

```json
{
  "version": 1,
  "budgets": {
    "prop.mailbox": 150
  },
  "views": {
    "weapon.letter_opener": {
      "path": "res://assets/models/letter_opener.glb",
      "maxTris": 300
    }
  },
  "textures": {
    "sample.grid": "res://assets/textures/pipeline_sample_grid.png"
  }
}
```

When a view ID is unmapped, missing, or fails to load, `AssetLibrary` never throws — it returns `null` (or runs the caller's procedural fallback) so existing procedural views continue working unchanged.

## Blender & Godot Import Workflow

1. Model in Blender using **meters**, **+Y up** on glTF export (`export_yup=True`), with the origin at the logical pivot (ground centre for props/buildings, grip for handheld tools/weapons).
2. Export binary glTF (`.glb`) into `assets/models/` and textures (`.png`) into `assets/textures/`.
3. Run Godot headless import so `.import` sidecars are generated:
   ```bash
   ~/.local/bin/godot --headless --path . --import
   ```
4. Commit both the asset file and its generated `*.import` sidecar (matching how `content/fonts/*.ttf.import` is tracked). Never commit `.godot/`.
5. Add a row to `assets/LICENSES.md` and run `bash tools/validate-content.sh`.

## Triangle Budgets & Pooling (ADR-0019)

Per ADR-0019 (`docs/architecture/adr-0019-godot-scene-architecture.md`):
- Views use fixed caps and pre-instantiated pools (no per-frame instantiation or allocation).
- `prop.mailbox` has a hard triangle budget of **≤ 150 tris** (`AssetLibrary.MailboxTriangleBudget = 150`), with the flap as a separate rotating child node when a mailbox scene is authored.
- `AssetLibrary` checks total triangle count once when a model is first loaded and emits a `GD.PushWarning` if a mesh exceeds its configured budget, without changing pooling behaviour.

## Licensing & AI Policy

- **Allowed licence for shipped assets:** CC0 only (`CC0`, `CC0-1.0`, or `CC0 1.0`). Self-made Blender models and scripts are dedicated as CC0 (`Author`: `Performative Mail project`).
- **AI tools are helpers only:** AI-generated outputs may never be shipped as game assets. If recorded as inspiration/reference, they must live outside shipped asset directories, must not be mapped in `views.json`, and must be flagged `helper` or `reference` in `assets/LICENSES.md`.
- Run `assets/check-licenses.sh` (or `bash tools/validate-content.sh`) to verify every asset file and ledger row.

## Pipeline Sample Assets

Two tiny self-made CC0 samples live in `assets/models/pipeline_sample_parcel.glb` (44 tris, modelled in Blender) and `assets/textures/pipeline_sample_grid.png` (64×64 PNG) solely to prove Godot `.glb`/`.png` import, `.import` generation, licence checking, and dedicated-server export exclusion. Neither sample is mapped to any game view in `assets/views.json`.
