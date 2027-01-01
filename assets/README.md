# Assets (`assets/`)

Client-only 3D models, textures, and audio for **Performative Mail** (doc 07 §2). Nothing in `assets/` is read by `src/Sim/` or `src/Server/`, nothing here affects the content hash or network protocol, and the dedicated server export excludes `assets/*`.

## Directory Layout

```text
assets/
  README.md             # This file
  LICENSES.md           # Licence ledger — every asset file must have a row
  check-licenses.sh     # Ledger validator (also invoked by tools/validate-content.sh)
  views.json            # Stable view-id -> imported asset manifest (read by AssetLibrary)
  models/               # Imported .glb 3D models and their Godot .import files
  textures/             # Imported .jpg/.png/.webp PBR textures and their Godot .import files
  audio/                # Songs (.ogg) and effects (.wav) and their Godot .import files; made by tools/audio; to change one, follow tools/audio/README.md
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

## Packed PBR Texture Layouts (`assets/textures/`)

Shared PBR textures loaded by `PbrMaterials` / `Shaders` use VRAM compression (`compress/mode=2`) with mipmaps enabled (`mipmaps/generate=true`):

- **Terrain layers (`grass`, `dirt`, `paths`, `rock`, `sand`, `forest_floor`) — 2-texture detail layout:** Keeps the ground shader at 14 `sampler2D` uniforms (within the 16-sampler Compatibility baseline, without texture arrays). All six terrain source sets total 12.67 MiB on disk (6.02 MiB / 6,307,283 bytes for the three new `rock`/`sand`/`forest_floor` sets, within the 8 MiB budget; imported GPU textures: 12.00 MiB all terrain, 6.00 MiB new).
  - `<layer>_albedo.jpg`: 1024×1024 sRGB JPEG albedo.
  - `<layer>_detail.webp`: 1024×1024 linear RGBA WebP (`compress/normal_map=0`, `process/fix_alpha_border=false`), encoded with ImageMagick as lossy WebP (lossy VP8 RGB at quality 100, `webp:exact=true`, `webp:alpha-quality=100`, keeping the alpha/AO channel bit-for-bit exact), packing OpenGL normal X in `R`, normal Y in `G` (`nz` reconstructed in shader), roughness in `B`, and ambient occlusion in `A`.
- **Non-terrain PBR sets (buildings, props, machines) — 3-texture ORM scaffold (`PbrOrmSet`):** sRGB albedo, OpenGL (+Y) normal (`compress/normal_map=1`), and linear ORM (`R = AO`, `G = roughness`, `B = metallic`). Existing building/dock sets (`walls`, `roofs`, `trim`, `docks`) keep their 4-map JPEGs until migrated.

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

- **Shipped third-party and self-made assets (`Helper? = no`):** CC0 only (`CC0`, `CC0-1.0`, or `CC0 1.0`). Self-made Blender models and scripts are dedicated as CC0 (`Author`: `Performative Mail project`). Attribution and copyleft licences (`CC-BY`, `CC-BY-SA`, `CC-BY-NC`, `GPL`, etc.) are never allowed on shipped assets.
- **Shipped AI-derived assets cleaned up in Blender (`Helper? = no`, exception):** A mesh started from an AI base mesh / AI helper and cleaned up in Blender may ship carrying `MIT` (or `CC0` / `CC0-1.0` / `CC0 1.0`) when the ledger row names the recognised AI generator (e.g. `TRELLIS.2`) in `Kind`, `Source URL`, `Author`, or `Edits`, records that generator's licence in `Licence`, and records real Blender clean-up evidence in `Edits` or `Kind` — at least one non-negated, non-raw clause mentioning `Blender` together with a real clean-up action (e.g. `cleaned up in Blender`, `retopo and UVs in Blender`, `Blender cleanup`, `remodelled in Blender`; bare `Blender` such as `opened in Blender to inspect`, `retopo`/`UVs` without `Blender`, negated/pending/skipped clauses, and raw/auto-generator clauses are rejected, while a separate clause such as `retopo and UVs in Blender, no texture edits` still passes). Raw AI outputs may not ship.
- **Non-shipped helpers & references (`Helper?` contains `helper` or `reference`):** Record the real licence (e.g. `MIT` for `TRELLIS.2`, `CC-BY-4.0` for a reference; no empty cells or placeholders like `-`, `n/a`, `unknown`, `none`, `tbd`). They must live outside shipped asset directories and must not be mapped in `assets/views.json`.
- **No Quaternius in shipped assets:** Shipped rows (and files in shipped folders or `assets/views.json`) mentioning `Quaternius` fail even under `CC0`. Non-shipped `helper`/`reference` rows may mention it.
- See `assets/LICENSES.md` for full ledger rules, and run `assets/check-licenses.sh` (or `bash tools/validate-content.sh`) to verify every asset file and ledger row.

## Pipeline Sample Assets

Two tiny self-made CC0 samples live in `assets/models/pipeline_sample_parcel.glb` (44 tris, modelled in Blender) and `assets/textures/pipeline_sample_grid.png` (64×64 PNG) solely to prove Godot `.glb`/`.png` import, `.import` generation, licence checking, and dedicated-server export exclusion. Neither sample is mapped to any game view in `assets/views.json`.
