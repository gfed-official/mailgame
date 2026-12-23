# GFX-001 Visual Gap List

Baseline captured at `origin/main` `6a8e2588` (`llvmpipe`, Compatibility, full lighting) compared against the concept reference frames in `design/reference/higgsfield-01/`.
Direction (Evan, 2026-12-23): CC0 assets plus Blender modelling, AI only as a helper.

## Ranked gaps (biggest to smallest)

| Rank | Area | What the baseline shows | What the reference shows | Gap size | Later story |
| ---: | --- | --- | --- | --- | --- |
| 1 | **Surfaces** | Flat painted clapboard walls with faint lines, flat brown roofs with faint shingle lines, flat green grass with a faint streak pattern, brown paths with pale pebble blobs, plain trim (`street.png`, `house.png`, `grass.png`). | Dark textured shingle roofs, textured wood siding, grass with blade texture and shading, textured dirt paths with edge detail, richer window/porch trim (`frame-001`, `frame-003`, `frame-012`). | Largest | GFX-003 |
| 2 | **Foliage** | Trees are lumpy sphere/blob canopies on plain cylinders; bushes are smooth blobs; a few simple stick flowers (`south.png`, `grass.png`, `harbour.png`, `above.png`). | Leafy trees with visible leaf clusters, branching trunks, and varied silhouettes including tall cypress-like trees; layered bushes and flower clusters (`frame-001`, `frame-003`, `frame-012`). | Very large | GFX-004 |
| 3 | **Props** | Few props: picket fences, mailboxes, plain red lamp posts, benches near the Post Office and gate, a couple of smooth boulders, a few flowers; lawns are large empty areas (`street.png`, `grass.png`, `house.png`). | Richer dressing: wooden benches, varied bushes and flowers, picket fences, porch lights, and lantern-style lamp posts (`frame-001`, `frame-003`, `frame-006`, `frame-012`). | Large | GFX-004 |
| 4 | **Characters** | Carriers are capsule bodies with dot eyes, simple caps, and satchels (`carriers.png`); enemies (horned giant, swarmlings, others in `cast.png`, `cast_night.png`) are simple rounded shapes. Readable but toy-like. | Stylized townsfolk dressed with clothing detail (`frame-001`, `frame-003`, `frame-012`); enemy references are limited to a stylized charging figure (`frame-001`) and a distant horned-giant silhouette (`frame-025`). | Medium-large | GFX-006 |
| 5 | **Machines** | `harbour.png` and `above.png` show small docks, boats, trucks, and buildings as plain blocks. **Limited coverage:** belts, depots, ports, and pipes are not in the lookdev tour (the graphics epic notes they are grey/orange primitives). | Detailed coastal piers, boats, delivery vans, stacked crates, sorting structures, and elevated conveyor belts (`frame-018`, `frame-023`). | Medium-large *(limited coverage)* | GFX-007 |
| 6 | **Weapons** | Held hammer and cannon (`carriers.png`) are simple chunky primitives. **Limited coverage:** the lookdev tour has no first-person view, so first-person weapon judgement is limited. | Simple chunky first-person hammer with bevelled head and red bands (`frame-001`, `frame-025`) and a first-person parcel cannon with bevelled casing (`frame-006`). | Medium *(limited coverage)* | GFX-005 |

## Notes

- **Lighting and sky (`GFX-008`):** Already close to the reference — warm pink-to-purple sunset gradient, bloom on the sun and lamp heads, long cast shadows, and a starry blue night sky with lit lamps (`street.png`, `night_street.png`, `night_gate.png`). `GFX-008` is polish, not a rebuild.
- **Label clutter:** Large floating 3D labels (`"1 Larch Lane"`, house numbers, `"POST OFFICE"`) cover parts of the lookdev frames. This is presentation overlay clutter, not an art gap.
- **llvmpipe caveat:** All 14 shots are Mesa `llvmpipe` CPU software rendering on Compatibility (OpenGL3), not Forward Plus and not a GPU; shading, anti-aliasing, and bloom here are a software baseline, not GPU results.
