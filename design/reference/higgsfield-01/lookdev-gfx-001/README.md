# GFX-001 Look Baseline Capture Notes

Baseline captures and reference side-by-sides for story **GFX-001** (look baseline and target sheet) in the graphics epic.
Direction chosen by Evan on **2026-12-23**: CC0 assets plus Blender modelling, with AI only as a helper.

See [GAP-LIST.md](GAP-LIST.md) for the ranked visual gap list against the reference frames in `design/reference/higgsfield-01/`.

## Capture setup

- **Commit:** `origin/main` `6a8e2588`, captured in a clean worktree.
- **Display & resolution:** xvfb display `:205`, `1280x720`.
- **Command (built-in lookdev tour):**
  ```sh
  DISPLAY=:205 timeout 900 ~/.local/bin/godot --path . --rendering-driver opengl3 --resolution 1280x720 -- --solo --lookdev=<dir> --port=25021
  ```
- **Log summary:** `[lookdev] 14 pictures, 589 ms a frame` (logged as `[lookdev] 14 pictures in /workspace/repos/logs/gfx-001/lookdev; 589 ms a frame`).

## Renderer caveat (llvmpipe, no GPU)

Exact renderer log line:

```text
OpenGL API 4.5 (Core Profile) Mesa 25.0.7-2+deb13u1 - Compatibility - Using Device: Mesa - llvmpipe (LLVM 19.1.7, 256 bits)
```

The capture box has **no GPU**. All 14 shots are `llvmpipe` software rendering on the **Compatibility (OpenGL3)** renderer — not Forward Plus and not a GPU. No shot in this folder claims GPU results.

## Cheap mode & `--low` control

None of the 14 baseline shots is in Cheap mode (`WorldView.Cheap == false`). `src/App/Boot.cs` sets `WorldView.Cheap` only when `--low` is passed, or for listed shot drivers / `--smoke` when the video adapter name contains `llvmpipe`; `--lookdev` is not in that list and `--low` was not passed.

As a control, the same tour was re-run with `--low` added (`street` and `carriers` only, `88 ms a frame`). In `controls/`:

- `controls/cmp-full-vs-low-street.jpg` (full lighting left, `--low` right)
- `controls/cmp-full-vs-low-carriers.jpg` (full lighting left, `--low` right)

The `--low` control loses the long cast shadows and the lamp glow. In contrast, the full-lighting `street.png` and `carriers.png` show long shadows cast from houses, fences, and carriers, plus glowing lamp heads.

## Baseline frames (14)

| Name | Day/Night | Cheap? | Renderer |
| --- | --- | --- | --- |
| `above.png` | day | no | llvmpipe, Compatibility |
| `carriers.png` | day | no | llvmpipe, Compatibility |
| `cast.png` | day | no | llvmpipe, Compatibility |
| `cast_night.png` | night | no | llvmpipe, Compatibility |
| `gate.png` | day | no | llvmpipe, Compatibility |
| `grass.png` | day | no | llvmpipe, Compatibility |
| `harbour.png` | day | no | llvmpipe, Compatibility |
| `house.png` | day | no | llvmpipe, Compatibility |
| `night_gate.png` | night | no | llvmpipe, Compatibility |
| `night_street.png` | night | no | llvmpipe, Compatibility |
| `office.png` | day | no | llvmpipe, Compatibility |
| `south.png` | day | no | llvmpipe, Compatibility |
| `street.png` | day | no | llvmpipe, Compatibility |
| `west.png` | day | no | llvmpipe, Compatibility |

## Side-by-side comparisons (7)

Pairings against the concept reference frames (`../frame-*.jpg`) are **by subject, not identical camera**:

- `sbs-street-vs-frame-003.jpg` — `street` vs `frame-003`
- `sbs-west-vs-frame-001.jpg` — `west` vs `frame-001`
- `sbs-south-vs-frame-012.jpg` — `south` vs `frame-012`
- `sbs-carriers-vs-frame-006.jpg` — `carriers` vs `frame-006` (first-person weapon in the reference; the lookdev tour has no first-person camera, so `carriers` shows third-person carriers holding the hammer and cannon)
- `sbs-cast-vs-frame-023.jpg` — `cast` vs `frame-023`
- `sbs-night_street-vs-frame-025.jpg` — `night_street` vs `frame-025`
- `sbs-harbour-vs-frame-018.jpg` — `harbour` vs `frame-018`

## Notes & logs

- **Floating labels:** Large floating 3D labels (`"1 Larch Lane"`, house numbers, `"POST OFFICE"`) cover parts of the scene in the lookdev frames. This is presentation overlay clutter, not art.
- **Capture logs:** Raw logs stay on the box at `/workspace/repos/logs/gfx-001/` (`lookdev.log`, `lookdev-low.log`, `build.log`).
