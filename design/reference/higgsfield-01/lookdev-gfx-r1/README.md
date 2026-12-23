# GFX-R1: Water Fresnel, Ripple Normals, and Material Roughness/Metalness Tiers

Story GFX-R1 implements realistic dielectric water (Fresnel sky reflections + multi-scale world-space ripple normals) and a single documented PBR roughness/metalness tier table across town, prop, weapon, vehicle, and construct materials, following Evan's photorealism direction (2026-12-23). Baseline is `origin/main` `48dc53ab` (GFX-L1 sky ambient merged).

No SSR, reflection probes, or contact shadows are included in this story (deferred to GFX-R2/R3 on Forward+).

## Renderer

The box has no GPU. All captures were rendered with `--rendering-driver opengl3` on Xvfb display `:211`, port `25051`:

```
OpenGL API 4.5 (Core Profile) Mesa 25.0.7-2+deb13u1 - Compatibility - Using Device: Mesa - llvmpipe (LLVM 19.1.7, 256 bits)
```

All before/after images live under `/workspace/repos/logs/gfx-r1/` (`before-*` and `after-*`). `--lookdev` (`full` and `dusk`) runs full Compatibility lighting with `ReflectedLightSource = Sky`; `--low`, `--belt-street-shot`, and `--weapons-shot` run Cheap mode on llvmpipe (`ReflectedLightSource = Disabled`), confirming material changes stay clean and readable without reflected light.

## Material Tier Table (`MeshKit.cs`)

All procedural surfaces and future imported assets (`MeshKit.MaterialTiers` / `MeshKit.ApplyPreset`) map onto four documented PBR tiers. Dielectrics stay at `Metallic = 0`; bare metals stay in `Metallic = 0.68–0.84` so they catch sky reflections in normal mode without turning into mirrors or crushing to black in Cheap mode.

| Tier | Preset | Roughness | Metallic | Specular | Surfaces |
|---|---|---:|---:|---:|---|
| **Matte** (0.80–0.95, M=0) | `MeshKit.Matte` | 0.88 | 0.00 | 0.35 | Cloth, leather, paper, cardboard, weathered wood, dry quay coping |
| **Matte** (0.80–0.95, M=0) | `MeshKit.MatteRough` | 0.94 | 0.00 | 0.25 | Concrete, stone, brick, rubber tyres/belts, tree bark, sand, dirt, fur |
| **Satin** (0.50–0.70, M=0) | `MeshKit.PaintedMetal` | 0.52 | 0.00 | 0.50 | Painted machine housings, vehicle enamel bodies, mailboxes, lamp posts, hazard trim |
| **Satin** (0.50–0.70, M=0) | `MeshKit.Satin` | 0.58 | 0.00 | 0.50 | Painted wood trim, picket fences, painted doors, boat hulls, signs, bone/horns |
| **Satin** (0.50–0.70, M=0) | `MeshKit.SatinSoft` | 0.68 | 0.00 | 0.45 | Finished/oiled wood (porch decks, benches, tool handles, stocks), skin, flower petals |
| **Glossy** (0.10–0.30, M=0) | `MeshKit.Glass` | 0.12 | 0.00 | 0.65 | Unlit house windows (`#162636`), vehicle/boat windscreens, transparent pipe glass, oil seeps |
| **Glossy** (0.10–0.30, M=0) | `MeshKit.Glossy` | 0.24 | 0.00 | 0.50 | Pipe capsules, berries, glossy eyes, alarm lamp glass |
| **Glossy** (0.10–0.30, M=0) | `MeshKit.WetStone` | 0.26 | 0.00 | 0.55 | Wet quay stone walls standing in the harbour basin waterline |
| **Metal** (0.25–0.40, M=0.6–0.8+) | `MeshKit.Iron` | 0.38 | 0.68 | 0.50 | Forged/cast iron: lantern caps, bench frames, bollards, hinges, spikes, dark bases, axe/pickaxe heads |
| **Metal** (0.25–0.40, M=0.6–0.8+) | `MeshKit.Steel` | 0.32 | 0.76 | 0.50 | Bare structural/machined steel: belts, sorters, turrets, chutes, bike rims/spokes, hubs, tool blades |
| **Metal** (0.25–0.40, M=0.6–0.8+) | `MeshKit.Brass` | 0.28 | 0.80 | 0.50 | Brass doorknobs, weapon guards/bands, alarm bells, chest locks, cap badges, goggles |
| **Metal** (silver lower) | `MeshKit.Silver` | 0.20 | 0.84 | 0.50 | Letter opener blade, honed axe/hammer striking edges, tank rivets |

Procedural spatial shaders in `Shaders.cs` align with the same tiers:
- **Ground (`GroundCode`):** grass/dirt/dry sand/rock matte (`ROUGHNESS = 0.94`, `SPECULAR = 0.22`), worn cobblestones and flagstones satin (`0.52–0.66`, `SPECULAR = 0.50`), damp shore edge near sea level glossy (`0.28`, `SPECULAR = 0.50`).
- **Clapboard (`ClapboardCode`):** matte painted timber (`ROUGHNESS = 0.84–0.92`, `SPECULAR = 0.30`).
- **Shingles (`ShingleCode`):** matte weathered shingles with per-tile variation (`ROUGHNESS = 0.80–0.88`, `SPECULAR = 0.35`).
- **Foliage (`FoliageCode`):** matte canopy (`ROUGHNESS = 0.84–0.93`, `SPECULAR = 0.18`).
- **Sky (`SkyCode`):** unchanged; clouds remain still so radiance filtering does not rerun per frame.

## Water Shader (`Shaders.cs` `WaterCode`)

- **Opaque dielectric:** `METALLIC = 0.0`, `SPECULAR = 0.5` (Godot applies Schlick Fresnel sky reflection automatically), no transparency.
- **Natural colouring:** `deep = vec3(0.015, 0.065, 0.155)`, `shallow = vec3(0.045, 0.175, 0.285)` modulated gently by swell and viewing angle.
- **Procedural ripple normal:** analytic world-space gradient (`vnoise_d`) combining three non-axis-aligned rotated wave scales moving in different directions (`m1`, `m2`, `m3`), transformed into view space for `NORMAL`, with distance attenuation (`fade_fine` 30–130 m, `fade_mid` 120–480 m, `fade_swell` 320–1100 m) to keep basin ripples crisp and prevent horizon shimmer.
- **Roughness modulation:** `ROUGHNESS` clamped to `0.02–0.09`, subtly roughened by wave chop and distant unresolved wave variance.

## Before / After Notes

- **Harbour day & dusk (`harbour.png`, `harbour_dusk.png`, `grass.png`, `above.png`):** Water moves from a flat metallic-tinted blue-grey plane to opaque coastal water with clear grazing sky Fresnel reflections and non-tiling ripples, while steep downward views (`above.png`) preserve natural water depth.
- **Street day, dusk & night (`street.png`, `street_dusk.png`, `night_street.png`, `house.png`, `office.png`):** Unlit windows read as dark reflective glass rather than flat blue panes; matte clapboard and per-tile matte shingles separate cleanly from satin trim, painted metal fixtures, worn satin cobbles, and bare steel/brass/iron accents.
- **Cheap / `--low`, weapons & belt shots:** Clean, error-free renders closely matching baseline (`low/harbour.png` RMSE 0.0031, `belt-street-crossing.png` RMSE 0.0074).
- **Invariants:** Protocol `m5.13` and content hash `a25eccb5` are unchanged.
