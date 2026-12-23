# GFX-L1 lookdev: sky ambient, before and after

Story GFX-L1 (sky ambient and base light tuning). Baseline is origin/main `235ff13f`. The after shots are from this branch, re-captured after merging origin/main `e41219cb` and after the photorealism tuning pass (Evan's art direction update, 2026-12-23: "i want more photorealism").

## Renderer

The box has no GPU. Every shot here was rendered with `--rendering-driver opengl3` on xvfb display :209, port 25041. The log line is `OpenGL API 4.5 (Core Profile) Mesa 25.0.7-2+deb13u1 - Compatibility - Using Device: Mesa - llvmpipe`. All shots are llvmpipe software rendering on the Compatibility renderer. None are GPU or Forward+ results.

`--lookdev` is not in the Cheap list, so the full and dusk shots use full lighting. The `low-*` shots were taken with `--low`, which is Cheap mode.

## Folders

- `before/`: origin/main. Day and night come from the 14-view tour. Dusk (`*_dusk`, night 0.55) comes from `--lookdev-views`. `low-*` is `--low`.
- `after/`: the same views with GFX-L1, plus `street_fog.png` and `night_fog.png` (Sea Fog, after only).
- `compare/`: before and after side by side.

The pairings with `../frame-003.jpg` and `../frame-012.jpg` are by subject: `street` matches frame-003, and `south` matches frame-012.

## Notes

- Day: the shadows on the street, lawns and carriers are deeper, and shaded walls and fences are darker and cooler. Sunlit faces stay warm.
- Night: `night_street` and `night_gate` look about the same as before. Mailbox numbers, houses and lamps stay readable.
- `cast_night`: the after shot frames the cast differently, because the lookdev tour now waits 12 frames instead of 6 when the time of day changes. The giant, the enemies and the carrier are still readable, but the two shots are not a pixel-matched pair.
- `LookDev.cs` settle change: the extra frames let the incremental sky radiance finish filtering after a snap to a new time of day.

## Photorealism pass

- The visible day sky moved from a saturated magenta-pink to a muted blue-violet zenith with a softer peach horizon toward the low sun. On `street.png` the sky top went from #9E74A6 to about #7C7292, close to frame-003 (#776A8F). Mean HSL saturation of `street.png` went from 0.406 to 0.342.
- Day fog changed from saturated salmon to a warm peach haze, so distance haze no longer pulls the sky back to magenta.
- The ambient fill is cooler slate-blue and comes from the sky. Day shadows stay deeper than the baseline, and sunlit faces stay warm.
- Dusk (night 0.55) is darker and bluer, closer to real twilight. Houses, lamps and mailbox numbers stay readable.
- Night is about the same brightness as the baseline (mean of `night_street.png`: 0.384 before, 0.387 after).
