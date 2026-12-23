# GFX-S1 lookdev: sun shadow tuning

Story GFX-S1 (sun shadow tuning: splits, distance, softness, bias), branched from `origin/main` `48dc53ab`; `origin/main` `9827a8f4` (GFX-R1, PR #151) merged in before final verification, following Evan's 2026-12-23 photorealism art direction (crisp, realistic shadow edges with grounded contact; no cartoon blobs or peter-panning).

## Renderer

The box has no GPU. All captures (`before-*`, `after90-*`, `after-*` on `48dc53ab`; `beforem-*` on `9827a8f4` and `afterm-*` on the merged branch, kept out of the repo under `/workspace/repos/logs/gfx-s1/`) were rendered with `--rendering-driver opengl3` on Xvfb `:213`, port `25061`:

`OpenGL API 4.5 (Core Profile) Mesa 25.0.7-2+deb13u1 - Compatibility - Using Device: Mesa - llvmpipe (LLVM 19.1.7, 256 bits)`

All shots are Compatibility + llvmpipe software rendering. **Forward+ not checked** (directional PCSS penumbra requires Forward+ on a real GPU).

## Final sun shadow settings

- `project.godot` (`[rendering]`):
  - `lights_and_shadows/directional_shadow/soft_shadow_filter_quality = 3` (Soft Medium, up from default 2 Soft Low)
- `src/Client/Presentation/Atmosphere.cs` (`Atmosphere.Build`):
  - `DirectionalShadowMode = Parallel4Splits`
  - `DirectionalShadowBlendSplits = true`
  - `DirectionalShadowMaxDistance = 110f` (tested 90 m first; 90 m visibly cut off shadows across the town street, northern row of houses, Post Office, and harbour dock in `above.png`, and faded far-shoreline tree shadows in `harbour.png` and gate shadows in `street.png`)
  - `DirectionalShadowSplit1 = 0.15f` (splits 2, 3, fade start 0.8 and pancake 20 left at engine defaults)
  - `ShadowBlur = 1.5f` (crisp low end of the 1.5–2.0 AC range; Soft Medium eliminates Soft Low stair-stepping/dither without washing out edges)
  - `ShadowBias = 0.05f`, `ShadowNormalBias = 1.5f` (unchanged; no acne or peter-panning observed)
  - `LightAngularDistance = 0f` when `RenderingServer.GetCurrentRenderingMethod() == "gl_compatibility"`, `1.2f` otherwise (Forward+ PCSS preserved; skipped on Compatibility)
  - `ShadowEnabled = !cheap` (`--low` / Cheap unchanged)

## Lookdev observations (Compatibility + llvmpipe)

- **Day (`street`, `house`, `south`, `office`, `west`, `gate`, `grass`, `carriers`, `cast`, `--debug-world`)**: Fence pickets, porch railings, house roof/eave lines, boulders, belt ramps, and depot pillars have noticeably cleaner, smoother anti-aliased shadow edges than Soft Low while staying crisp and realistic. No shadow acne on walls, roofs, terrain, or factory meshes; no peter-panning (shadows attach cleanly to bases of pickets, posts, houses, ramp legs, and characters); no visible split 1 seam near the camera.
- **Distance (`above`, `harbour`, `street`)**: At 110 m, all town houses, the Post Office, street, harbour dock crates/trucks, and far headland trees retain shadows without cut-off.
- **Night (`night_street`, `night_gate`, `cast_night`)**: High moon casts subtle, grounded shadows with no acne, peter-panning, or split seams; houses, lamps, and mailbox labels stay readable.
- **`--low` / Cheap**: Unchanged (`before-low` vs `after-low` static-view RMSE `0.00019–0.00055`, animation drift only; shadows remain off).
- **Protocol & content hash**: `m5.13` and `a25eccb5` unchanged.
