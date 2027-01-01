using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Meta;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Surfaces for the town and island: photoreal PBR ground (leafy grass, packed dirt, cobbles,
    /// flagstones, cliff rock, coastal sand, and forest floor), painted clapboard siding, slate roof
    /// shingles, weathered timber trim/posts, weathered harbour dock planks, stone masonry, plus
    /// procedural foliage, sea and sunset sky.
    /// </summary>
    public static class Shaders
    {
        private const string Noise = @"
float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}
float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x), mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}
float fbm2(vec2 p) {
    return 0.667 * vnoise(p) + 0.333 * vnoise(p * 2.03 + 17.0);
}
float fbm(vec2 p) {
    float a = 0.5, s = 0.0;
    for (int i = 0; i < 4; i++) { s += a * vnoise(p); p = p * 2.03 + 17.0; a *= 0.5; }
    return s;
}
";

        private const string PbrHelpers = @"
vec3 unpack_nm(vec3 s) {
    vec2 xy = s.xy * 2.0 - 1.0;
    float z = sqrt(max(0.02, 1.0 - dot(xy, xy)));
    return normalize(vec3(xy, z));
}
vec3 unpack_nm_str(vec3 s, float strength) {
    vec2 xy = s.xy * 2.0 - 1.0;
    float z = sqrt(max(0.04, 1.0 - min(dot(xy, xy), 0.96)));
    return normalize(vec3(xy * strength, z));
}
// Unpacks a linear RGBA terrain/detail map where R=normal.x, G=normal.y, B=roughness, A=AO.
vec3 unpack_detail_nm(vec2 rg) {
    vec2 nxy = rg * 2.0 - 1.0;
    float nz = sqrt(max(1.0 - dot(nxy, nxy), 0.001));
    return normalize(vec3(nxy, nz));
}
vec3 unpack_detail_nm_str(vec2 rg, float strength) {
    vec2 nxy = rg * 2.0 - 1.0;
    float nz = sqrt(max(1.0 - min(dot(nxy, nxy), 0.999), 0.001));
    return normalize(vec3(nxy * strength, nz));
}
// Projects a world-space perturbed normal onto an orthonormal basis around N_g and returns
// the encoded tangent-space normal for NORMAL_MAP plus world-space T_g and B_g.
vec3 encode_world_normal(vec3 n_w, vec3 n_g, out vec3 t_g, out vec3 b_g) {
    vec3 ref = abs(n_g.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(0.0, 0.0, -1.0);
    t_g = normalize(cross(ref, n_g));
    b_g = normalize(cross(n_g, t_g));
    vec3 nm = vec3(dot(n_w, t_g), dot(n_w, b_g), max(dot(n_w, n_g), 0.05));
    nm = normalize(nm);
    return vec3(nm.xy * 0.5 + 0.5, 1.0);
}
";

        private const string GroundCode = @"
shader_type spatial;
uniform float pbr_enabled = 1.0;
uniform float pbr_high_detail = 1.0;
uniform sampler2D ground_map : filter_linear, repeat_disable;
uniform vec2 map_origin = vec2(0.0, 0.0);
uniform vec2 map_size = vec2(92.0, 52.0);
uniform sampler2D grass_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D grass_detail : filter_linear_mipmap, repeat_enable;
uniform sampler2D dirt_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D dirt_detail : filter_linear_mipmap, repeat_enable;
uniform sampler2D path_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D path_detail : filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D rock_detail : filter_linear_mipmap, repeat_enable;
uniform sampler2D sand_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D sand_detail : filter_linear_mipmap, repeat_enable;
uniform sampler2D forest_floor_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D forest_floor_detail : filter_linear_mipmap, repeat_enable;
uniform vec3 rock : source_color = vec3(0.40, 0.38, 0.44);
uniform vec3 sand : source_color = vec3(0.78, 0.62, 0.42);
uniform vec3 beach_sand : source_color = vec3(0.88, 0.79, 0.60);
uniform vec3 forest_floor : source_color = vec3(0.14, 0.22, 0.09);
uniform float sea_level = -3.5;
// A generated island's biomes, a texel a tile: r beach, g forest, b rocky; the town's rect keeps its own ground.
uniform sampler2D biome_map : filter_linear, repeat_disable;
uniform bool has_biomes = false;
uniform vec2 biome_origin = vec2(0.0, 0.0);
uniform vec2 biome_size = vec2(1.0, 1.0);
uniform vec2 town_size = vec2(1.0, 1.0);
varying vec3 wp;
varying vec3 wn;
" + Noise + PbrHelpers + @"
// Orthogonal 36.87 deg rotation for anti-tiling second samples.
const mat2 ROT2 = mat2(vec2(0.8, -0.6), vec2(0.6, 0.8));

vec3 flat_nm_world(vec3 nm, vec3 ng) {
    // Ground UV = (wp.x, wp.z): +U = +X, -V = -Z, +N = +Y.
    return normalize(vec3(ng.x + nm.x, ng.y * nm.z, ng.z - nm.y));
}
vec3 rot_nm_world(vec3 nm, vec3 ng) {
    // Rotated UV = ROT2 * wp.xz: +U2 = (0.8, 0, 0.6), -V2 = (0.6, 0, -0.8).
    vec2 horiz = vec2(0.8 * nm.x + 0.6 * nm.y, 0.6 * nm.x - 0.8 * nm.y);
    return normalize(vec3(ng.x + horiz.x, ng.y * nm.z, ng.z + horiz.y));
}

void vertex() {
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}
void fragment() {
    vec3 ng = normalize(wn);
    vec2 uv = (wp.xz - map_origin) / map_size;
    vec4 ma = texture(ground_map, uv);
    ma *= step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
    vec3 m = ma.rgb;

    float n = fbm2(wp.xz * 0.7);
    float macro = fbm2(wp.xz * 0.055 + 13.0);
    float mid_var = fbm2(wp.xz * 0.16 + 41.0);

    // Pre-compute masks so we skip unused texture fetches cleanly.
    float lawn_mask = smoothstep(0.32, 0.68, m.g + (n - 0.5) * 0.30);
    float yard_mask = smoothstep(0.38, 0.60, m.b + (n - 0.5) * 0.25);
    float path_mask = smoothstep(0.38, 0.56, m.r + (n - 0.5) * 0.38);
    float core_raw = smoothstep(0.54, 0.84, m.r + (fbm2(wp.xz * 0.32 + 70.0) - 0.5) * 0.42);
    float shore = smoothstep(0.35, 0.65, ma.a + (n - 0.5) * 0.35);
    // Match sim IsCliff (IslandTerrain.CliffSlopeCm = 140 cm over 2 m -> tan = 0.70, ~35 deg, ng.y = 0.8192).
    // Positive-only noise breaks up cliff rims strictly on the steep side so walkable slopes (<= 35 deg) get zero rock.
    float steep = 1.0 - smoothstep(0.72, 0.8192, ng.y + n * 0.03);

    // Coastal proximity & biome masks: beach/wet-sand bands are gated by coastal proximity and beach
    // tiles rather than raw world elevation alone so low inland ground near y = 0 never turns to beach.
    float in_town = step(0.0, wp.x) * step(wp.x, town_size.x) * step(0.0, wp.z) * step(wp.z, town_size.y);
    float wild = 1.0 - in_town;
    float town_edge = smoothstep(-2.0, 0.0, wp.x) * (1.0 - smoothstep(town_size.x, town_size.x + 2.0, wp.x))
                    * smoothstep(-2.0, 0.0, wp.z) * (1.0 - smoothstep(town_size.y, town_size.y + 2.0, wp.z));
    float wild_soft = 1.0 - town_edge;
    vec4 bm = vec4(0.0);
    float coast_prox = 0.0;
    if (has_biomes) {
        bm = texture(biome_map, (wp.xz - biome_origin) / biome_size);
        shore = max(shore, smoothstep(0.3, 0.7, bm.r + (n - 0.5) * 0.3) * wild);
        coast_prox = bm.a;
    }
    float coast_gate = has_biomes ? smoothstep(0.05, 0.45, coast_prox) * wild : wild;
    float elev_beach = (1.0 - smoothstep(sea_level - 0.1, sea_level + 1.3, wp.y)) * coast_gate;
    float beach = max(elev_beach, shore) * (1.0 - path_mask);
    float elev_wet = (1.0 - smoothstep(sea_level - 0.05, sea_level + 0.55, wp.y)) * coast_gate;
    float edge_wet = has_biomes ? smoothstep(0.55, 0.92, coast_prox) * 0.65 : 0.0;
    float wet_shore = max(elev_wet, edge_wet) * beach;
    // Non-cliff Biome.Rocky highland ground (bm.b) blends patchy upland dirt over grass rather than cliff rock,
    // so trees and boulders on gentle highland ridges never stand on rock texture.
    float rocky_upland = has_biomes
        ? smoothstep(0.35, 0.75, bm.b + (n - 0.5) * 0.3) * mix(0.24, 0.58, macro) * wild_soft * (1.0 - path_mask) * (1.0 - yard_mask) * (1.0 - beach)
        : 0.0;

    if (pbr_enabled < 0.5) {
        vec3 base_col = mix(
            vec3(0.24, 0.42, 0.16) * mix(0.90, 1.08, macro),
            vec3(0.28, 0.52, 0.20) * mix(0.92, 1.06, macro),
            lawn_mask);
        float base_r = 0.90;
        float base_s = 0.22;
        if (yard_mask > 0.005) {
            base_col = mix(base_col, vec3(0.56, 0.55, 0.58) * mix(0.94, 1.06, mid_var), yard_mask);
            base_r = mix(base_r, 0.72, yard_mask);
            base_s = mix(base_s, 0.35, yard_mask);
        }
        if (path_mask > 0.005) {
            base_col = mix(base_col, vec3(0.54, 0.43, 0.31) * mix(0.92, 1.08, n), path_mask);
            base_r = mix(base_r, 0.90, path_mask);
            base_s = mix(base_s, 0.24, path_mask);
        }
        if (core_raw > 0.005) {
            float c_m = smoothstep(0.20, 0.65, core_raw);
            base_col = mix(base_col, vec3(0.49, 0.47, 0.46) * mix(0.92, 1.08, mid_var), c_m);
            base_r = mix(base_r, 0.74, c_m);
            base_s = mix(base_s, 0.36, c_m);
        }
        if (has_biomes) {
            float f_m = smoothstep(0.3, 0.7, bm.g + (n - 0.5) * 0.3) * 0.72 * wild;
            base_col = mix(base_col, forest_floor * (0.85 + 0.3 * n), f_m);
            if (rocky_upland > 0.005) {
                base_col = mix(base_col, vec3(0.42, 0.35, 0.25) * (0.90 + 0.20 * n), rocky_upland);
                base_r = mix(base_r, 0.92, rocky_upland);
            }
        }
        if (beach > 0.005) {
            base_col = mix(base_col, mix(sand, beach_sand, shore) * (0.92 + 0.16 * n), beach);
            base_r = mix(base_r, 0.92, beach);
        }
        if (steep > 0.005) {
            base_col = mix(base_col, rock * (0.85 + 0.3 * n), steep);
            base_r = mix(base_r, 0.92, steep);
        }
        ALBEDO = base_col * mix(1.0, 0.72, wet_shore);
        ROUGHNESS = mix(base_r, 0.30, wet_shore);
        SPECULAR = mix(base_s, 0.45, wet_shore);
    } else {
    bool high_detail = pbr_high_detail > 0.5;
    // 1. Grass / town lawn: leafy_grass (dual-rotated anti-tiling on Forward+ High/Ultra; single tap on Medium/Compatibility).
    vec3 g_alb = vec3(0.2);
    vec3 col = vec3(0.2);
    vec3 nw = ng;
    float rough = 0.88;
    float spec = 0.24;
    float ao = 0.85;
    if (path_mask < 0.995 && yard_mask < 0.995 || has_biomes) {
        vec2 guv1 = wp.xz / 2.6;
        vec3 g_nw;
        float g_r;
        float g_ao;
        if (!high_detail) {
            g_alb = texture(grass_albedo, guv1).rgb;
            vec4 gd1 = texture(grass_detail, guv1);
            g_nw = flat_nm_world(unpack_detail_nm(gd1.rg), ng);
            g_r = gd1.b;
            g_ao = gd1.a;
        } else {
            vec2 guv2 = (ROT2 * wp.xz) / 4.3 + vec2(1.73, 2.91);
            float gb = smoothstep(0.28, 0.72, mid_var);
            if (gb < 0.02) {
                g_alb = texture(grass_albedo, guv1).rgb;
                vec4 gd1 = texture(grass_detail, guv1);
                g_nw = flat_nm_world(unpack_detail_nm(gd1.rg), ng);
                g_r = gd1.b;
                g_ao = gd1.a;
            } else if (gb > 0.98) {
                g_alb = texture(grass_albedo, guv2).rgb;
                vec4 gd2 = texture(grass_detail, guv2);
                g_nw = rot_nm_world(unpack_detail_nm(gd2.rg), ng);
                g_r = gd2.b;
                g_ao = gd2.a;
            } else {
                g_alb = mix(texture(grass_albedo, guv1).rgb, texture(grass_albedo, guv2).rgb, gb);
                vec4 gd1 = texture(grass_detail, guv1);
                vec4 gd2 = texture(grass_detail, guv2);
                g_nw = normalize(mix(
                    flat_nm_world(unpack_detail_nm(gd1.rg), ng),
                    rot_nm_world(unpack_detail_nm(gd2.rg), ng), gb));
                g_r = mix(gd1.b, gd2.b, gb);
                g_ao = mix(gd1.a, gd2.a, gb);
            }
        }

        // Keep full leafy grass photo texture; gentle green balance distinguishes tended town lawns from wild hills.
        vec3 wild_tint = mix(vec3(0.76, 0.94, 0.68), vec3(0.96, 1.04, 0.82), macro);
        vec3 lawn_tint = mix(vec3(0.66, 0.98, 0.60), vec3(0.80, 1.06, 0.72), macro);
        col = g_alb * mix(wild_tint, lawn_tint, lawn_mask);
        nw = g_nw;
        rough = clamp(mix(0.80, 0.96, (g_r - 0.55) / 0.24), 0.78, 0.96);
        ao = g_ao;
    }

    // 2. Post Office yard: larger flagstone-scale cobblestone paving (rotated 90 deg, distinct from street).
    if (yard_mask > 0.005) {
        vec2 fuv = vec2(-wp.z, wp.x) / 3.6 + vec2(0.37, 0.61);
        vec3 f_alb = texture(path_albedo, fuv).rgb * mix(0.90, 1.08, mid_var) * vec3(1.02, 1.00, 1.04);
        vec4 fd = texture(path_detail, fuv);
        vec3 f_nm = unpack_detail_nm(fd.rg);
        // fuv = (-z, x): +U = (0,0,-1), -V = (-1,0,0) -> X = -f_nm.y, Z = -f_nm.x
        vec3 f_nw = normalize(vec3(ng.x - f_nm.y, ng.y * f_nm.z, ng.z - f_nm.x));
        float f_r = clamp(mix(0.50, 0.92, fd.b), 0.48, 0.94);
        float f_ao = fd.a;
        col = mix(col, f_alb, yard_mask);
        nw = normalize(mix(nw, f_nw, yard_mask));
        rough = mix(rough, f_r, yard_mask);
        spec = mix(spec, 0.44, yard_mask);
        ao = mix(ao, f_ao, yard_mask);
    }

    // 3. Packed dirt path and non-cliff rocky-biome upland soil (dual-rotated dirt_floor on Forward+ High/Ultra; single tap on Medium/Compatibility).
    float dirt_mask = max(path_mask, rocky_upland);
    if (dirt_mask > 0.005) {
        vec2 duv1 = wp.xz / 2.6;
        vec3 d_alb;
        vec3 d_nw;
        float d_r;
        float d_ao;
        if (!high_detail) {
            d_alb = texture(dirt_albedo, duv1).rgb;
            vec4 dd1 = texture(dirt_detail, duv1);
            d_nw = flat_nm_world(unpack_detail_nm(dd1.rg), ng);
            d_r = dd1.b;
            d_ao = dd1.a;
        } else {
            vec2 duv2 = (ROT2 * wp.xz) / 4.2 + vec2(3.17, 0.83);
            float db = smoothstep(0.30, 0.70, fbm2(wp.xz * 0.17 + 23.0));
            if (db < 0.02) {
                d_alb = texture(dirt_albedo, duv1).rgb;
                vec4 dd1 = texture(dirt_detail, duv1);
                d_nw = flat_nm_world(unpack_detail_nm(dd1.rg), ng);
                d_r = dd1.b;
                d_ao = dd1.a;
            } else if (db > 0.98) {
                d_alb = texture(dirt_albedo, duv2).rgb;
                vec4 dd2 = texture(dirt_detail, duv2);
                d_nw = rot_nm_world(unpack_detail_nm(dd2.rg), ng);
                d_r = dd2.b;
                d_ao = dd2.a;
            } else {
                d_alb = mix(texture(dirt_albedo, duv1).rgb, texture(dirt_albedo, duv2).rgb, db);
                vec4 dd1 = texture(dirt_detail, duv1);
                vec4 dd2 = texture(dirt_detail, duv2);
                d_nw = normalize(mix(
                    flat_nm_world(unpack_detail_nm(dd1.rg), ng),
                    rot_nm_world(unpack_detail_nm(dd2.rg), ng), db));
                d_r = mix(dd1.b, dd2.b, db);
                d_ao = mix(dd1.a, dd2.a, db);
            }
        }
        // Ground the warm sandy dirt into packed island earth with natural damp/dry macro patches.
        d_alb *= mix(vec3(0.58, 0.52, 0.48), vec3(0.80, 0.74, 0.68), fbm2(wp.xz * 0.28 + 3.0));
        col = mix(col, d_alb, dirt_mask);
        nw = normalize(mix(nw, d_nw, dirt_mask));
        rough = mix(rough, clamp(d_r, 0.84, 0.97), dirt_mask);
        spec = mix(spec, 0.25, dirt_mask);
        ao = mix(ao, d_ao, dirt_mask);
    }

    // 4. Cobblestone core down the middle of the path, height-blended with dirt via cobble AO.
    if (core_raw > 0.005) {
        vec2 cuv = wp.xz / 2.4;
        vec3 c_alb = texture(path_albedo, cuv).rgb * mix(0.84, 1.10, fbm2(wp.xz * 0.22 + 51.0));
        vec4 cd = texture(path_detail, cuv);
        vec3 c_nw = flat_nm_world(unpack_detail_nm(cd.rg), ng);
        float c_r = cd.b;
        float c_ao = cd.a;
        // Raised stone crowns emerge through dirt at the path edges before the mortar joints do.
        float cobble_mask = smoothstep(0.16, 0.68, core_raw * 1.15 + (c_ao - 0.55) * 0.62) * smoothstep(0.18, 0.45, core_raw);
        col = mix(col, c_alb, cobble_mask);
        nw = normalize(mix(nw, c_nw, cobble_mask));
        rough = mix(rough, clamp(mix(0.42, 0.94, c_r), 0.42, 0.95), cobble_mask);
        spec = mix(spec, mix(0.50, 0.30, c_r), cobble_mask);
        ao = mix(ao, c_ao, cobble_mask);
    }

    // 5a. Forest floor leaf litter (bm.g * wild), blending smoothly with grass and town border.
    if (has_biomes) {
        float f_m = smoothstep(0.28, 0.72, bm.g + (n - 0.5) * 0.32) * 0.90 * wild_soft * (1.0 - path_mask) * (1.0 - yard_mask);
        if (f_m > 0.005) {
            vec2 ffuv1 = wp.xz / 2.3;
            vec3 ff_alb;
            vec3 ff_nw;
            float ff_r;
            float ff_ao;
            if (!high_detail) {
                ff_alb = texture(forest_floor_albedo, ffuv1).rgb;
                vec4 ffd1 = texture(forest_floor_detail, ffuv1);
                ff_nw = flat_nm_world(unpack_detail_nm(ffd1.rg), ng);
                ff_r = ffd1.b;
                ff_ao = ffd1.a;
            } else {
                vec2 ffuv2 = (ROT2 * wp.xz) / 3.7 + vec2(2.41, 1.37);
                float ffb = smoothstep(0.28, 0.72, mid_var);
                if (ffb < 0.02) {
                    ff_alb = texture(forest_floor_albedo, ffuv1).rgb;
                    vec4 ffd1 = texture(forest_floor_detail, ffuv1);
                    ff_nw = flat_nm_world(unpack_detail_nm(ffd1.rg), ng);
                    ff_r = ffd1.b;
                    ff_ao = ffd1.a;
                } else if (ffb > 0.98) {
                    ff_alb = texture(forest_floor_albedo, ffuv2).rgb;
                    vec4 ffd2 = texture(forest_floor_detail, ffuv2);
                    ff_nw = rot_nm_world(unpack_detail_nm(ffd2.rg), ng);
                    ff_r = ffd2.b;
                    ff_ao = ffd2.a;
                } else {
                    ff_alb = mix(texture(forest_floor_albedo, ffuv1).rgb, texture(forest_floor_albedo, ffuv2).rgb, ffb);
                    vec4 ffd1 = texture(forest_floor_detail, ffuv1);
                    vec4 ffd2 = texture(forest_floor_detail, ffuv2);
                    ff_nw = normalize(mix(
                        flat_nm_world(unpack_detail_nm(ffd1.rg), ng),
                        rot_nm_world(unpack_detail_nm(ffd2.rg), ng), ffb));
                    ff_r = mix(ffd1.b, ffd2.b, ffb);
                    ff_ao = mix(ffd1.a, ffd2.a, ffb);
                }
            }
            ff_alb *= mix(vec3(0.74, 0.78, 0.72), vec3(0.96, 0.98, 0.90), macro);
            col = mix(col, ff_alb, f_m);
            nw = normalize(mix(nw, ff_nw, f_m));
            rough = mix(rough, clamp(ff_r, 0.76, 0.98), f_m);
            spec = mix(spec, 0.22, f_m);
            ao = mix(ao, mix(0.45, 1.0, ff_ao), f_m);
        }
    }

    // 5b. Coastal sand beaches with gentle ripple/macro variation; wet_shore darkens and turns glossy below.
    if (beach > 0.005) {
        vec2 suv1 = wp.xz / 3.2;
        vec3 s_alb;
        vec3 s_nw;
        float s_r;
        float s_ao;
        if (!high_detail) {
            s_alb = texture(sand_albedo, suv1).rgb;
            vec4 sd1 = texture(sand_detail, suv1);
            s_nw = flat_nm_world(unpack_detail_nm(sd1.rg), ng);
            s_r = sd1.b;
            s_ao = sd1.a;
        } else {
            vec2 suv2 = (ROT2 * wp.xz) / 5.1 + vec2(1.19, 3.47);
            float sb = smoothstep(0.28, 0.72, mid_var);
            if (sb < 0.02) {
                s_alb = texture(sand_albedo, suv1).rgb;
                vec4 sd1 = texture(sand_detail, suv1);
                s_nw = flat_nm_world(unpack_detail_nm(sd1.rg), ng);
                s_r = sd1.b;
                s_ao = sd1.a;
            } else if (sb > 0.98) {
                s_alb = texture(sand_albedo, suv2).rgb;
                vec4 sd2 = texture(sand_detail, suv2);
                s_nw = rot_nm_world(unpack_detail_nm(sd2.rg), ng);
                s_r = sd2.b;
                s_ao = sd2.a;
            } else {
                s_alb = mix(texture(sand_albedo, suv1).rgb, texture(sand_albedo, suv2).rgb, sb);
                vec4 sd1 = texture(sand_detail, suv1);
                vec4 sd2 = texture(sand_detail, suv2);
                s_nw = normalize(mix(
                    flat_nm_world(unpack_detail_nm(sd1.rg), ng),
                    rot_nm_world(unpack_detail_nm(sd2.rg), ng), sb));
                s_r = mix(sd1.b, sd2.b, sb);
                s_ao = mix(sd1.a, sd2.a, sb);
            }
        }
        float ripple = 0.95 + 0.05 * sin(wp.x * 4.5 + wp.z * 2.0 + vnoise(wp.xz * 1.4) * 3.5) * shore;
        vec3 sand_col = s_alb * mix(vec3(1.16, 1.12, 1.00), vec3(1.30, 1.24, 1.08), shore) * mix(0.92, 1.08, macro) * ripple;
        col = mix(col, sand_col, beach);
        nw = normalize(mix(nw, s_nw, beach * 0.85));
        rough = mix(rough, clamp(s_r, 0.82, 0.98), beach);
        spec = mix(spec, 0.28, beach);
        ao = mix(ao, s_ao, beach);
    }

    // 5c. Real cliff faces only (steep > 35 deg, matching sim IsCliff): full triplanar rock on Forward+
    // High/Ultra, dominant-axis single-tap rock on Medium/Compatibility so vertical faces never stretch.
    float rock_mask = steep;
    if (rock_mask > 0.005) {
        float rock_tile = 4.4;
        float sx = ng.x >= 0.0 ? 1.0 : -1.0;
        float sy = ng.y >= 0.0 ? 1.0 : -1.0;
        float sz = ng.z >= 0.0 ? 1.0 : -1.0;
        vec3 r_alb = vec3(0.0);
        vec3 r_nw = vec3(0.0);
        float r_r = 0.0;
        float r_ao = 0.0;
        if (high_detail) {
            vec3 tw = pow(abs(ng), vec3(4.0));
            tw = vec3(tw.x > 0.01 ? tw.x : 0.0, tw.y > 0.01 ? tw.y : 0.0, tw.z > 0.01 ? tw.z : 0.0);
            tw /= max(tw.x + tw.y + tw.z, 1e-4);
            if (tw.x > 0.0) {
                vec2 uv_x = vec2(-wp.z * sx, -wp.y) / rock_tile;
                vec4 d = texture(rock_detail, uv_x);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb += texture(rock_albedo, uv_x).rgb * tw.x;
                r_nw += normalize(vec3(ng.x * nm.z, ng.y + nm.y, ng.z - nm.x * sx)) * tw.x;
                r_r += d.b * tw.x;
                r_ao += d.a * tw.x;
            }
            if (tw.y > 0.0) {
                vec2 uv_y = vec2(wp.x * sy, wp.z) / rock_tile;
                vec4 d = texture(rock_detail, uv_y);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb += texture(rock_albedo, uv_y).rgb * tw.y;
                r_nw += normalize(vec3(ng.x + nm.x * sy, ng.y * nm.z, ng.z - nm.y)) * tw.y;
                r_r += d.b * tw.y;
                r_ao += d.a * tw.y;
            }
            if (tw.z > 0.0) {
                vec2 uv_z = vec2(wp.x * sz, -wp.y) / rock_tile;
                vec4 d = texture(rock_detail, uv_z);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb += texture(rock_albedo, uv_z).rgb * tw.z;
                r_nw += normalize(vec3(ng.x + nm.x * sz, ng.y + nm.y, ng.z * nm.z)) * tw.z;
                r_r += d.b * tw.z;
                r_ao += d.a * tw.z;
            }
            r_nw = normalize(r_nw);
        } else {
            vec3 ang = abs(ng);
            if (ang.x >= ang.y && ang.x >= ang.z) {
                vec2 uv_x = vec2(-wp.z * sx, -wp.y) / rock_tile;
                vec4 d = texture(rock_detail, uv_x);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb = texture(rock_albedo, uv_x).rgb;
                r_nw = normalize(vec3(ng.x * nm.z, ng.y + nm.y, ng.z - nm.x * sx));
                r_r = d.b;
                r_ao = d.a;
            } else if (ang.z >= ang.y) {
                vec2 uv_z = vec2(wp.x * sz, -wp.y) / rock_tile;
                vec4 d = texture(rock_detail, uv_z);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb = texture(rock_albedo, uv_z).rgb;
                r_nw = normalize(vec3(ng.x + nm.x * sz, ng.y + nm.y, ng.z * nm.z));
                r_r = d.b;
                r_ao = d.a;
            } else {
                vec2 uv_y = vec2(wp.x * sy, wp.z) / rock_tile;
                vec4 d = texture(rock_detail, uv_y);
                vec3 nm = unpack_detail_nm(d.rg);
                r_alb = texture(rock_albedo, uv_y).rgb;
                r_nw = normalize(vec3(ng.x + nm.x * sy, ng.y * nm.z, ng.z - nm.y));
                r_r = d.b;
                r_ao = d.a;
            }
        }
        // Gently cool cliff_side's warm sandstone toward weathered coastal cliff rock while preserving strata detail.
        float r_lum = dot(r_alb, vec3(0.2126, 0.7152, 0.0722));
        vec3 rock_col = mix(r_alb, vec3(r_lum) * vec3(0.90, 0.90, 0.95), 0.48);
        rock_col *= mix(0.84, 1.16, fbm2(wp.xz * 0.16 + wp.y * 0.24));
        col = mix(col, rock_col, rock_mask);
        nw = normalize(mix(nw, r_nw, rock_mask));
        rough = mix(rough, clamp(r_r, 0.72, 0.98), rock_mask);
        spec = mix(spec, 0.32, rock_mask);
        ao = mix(ao, r_ao, rock_mask);
    }

    col *= mix(1.0, 0.66, wet_shore);

    ALBEDO = col;
    ROUGHNESS = mix(rough, 0.22, wet_shore);
    SPECULAR = mix(spec, 0.56, wet_shore);
    AO = ao;
    AO_LIGHT_AFFECT = 0.45;

    vec3 tg, bg;
    NORMAL_MAP = encode_world_normal(nw, ng, tg, bg);
    TANGENT = normalize((VIEW_MATRIX * vec4(tg, 0.0)).xyz);
    BINORMAL = normalize((VIEW_MATRIX * vec4(bg, 0.0)).xyz);
    NORMAL_MAP_DEPTH = 1.15;
    }
}
";

        private const string ClapboardCode = @"
shader_type spatial;
uniform float pbr_enabled = 1.0;
uniform vec3 colour : source_color = vec3(0.8, 0.3, 0.35);
uniform vec3 walls_mean : source_color = vec3(0.704, 0.652, 0.617);
uniform vec3 trim_mean : source_color = vec3(0.376, 0.295, 0.225);
uniform float board = 0.22;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D roughness_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D ao_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D grain_albedo : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D grain_normal : hint_normal, filter_linear_mipmap, repeat_enable;
varying vec3 op;
varying vec3 on;
varying vec3 wp;
varying vec3 wn;
varying vec2 house_off;
" + Noise + PbrHelpers + @"
void vertex() {
    vec3 sc = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    op = VERTEX * sc;
    on = normalize(NORMAL);
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    // Per-building horizontal offset so identical cottages do not share identical weathering marks.
    vec2 origin = MODEL_MATRIX[3].xz;
    house_off = vec2(hash21(floor(origin * 0.5)), hash21(floor(origin * 0.5) + 19.3));
}
void fragment() {
    if (pbr_enabled < 0.5) {
        float c_lum = dot(colour, vec3(0.2126, 0.7152, 0.0722));
        float bright_pull = mix(0.95, 0.84, smoothstep(0.60, 0.90, c_lum));
        ALBEDO = colour * bright_pull;
        ROUGHNESS = 0.80;
        SPECULAR = 0.28;
    } else {
    vec3 n_obj = normalize(on);
    // Phase-align white_planks_clean (21 vertical planks, first seam at u=0.002) rotated 90 deg with
    // weathered_brown_planks (13 horizontal planks, first seam at v=0.039) at the exact same board height.
    // Because 21 and 13 are coprime, wood grain and weathering never visibly repeat across a wall.
    float tile_w = 21.0 * board;
    float tile_t = 13.0 * board;
    vec3 t_obj;
    vec2 uv_w, uv_t;
    if (abs(n_obj.y) < 0.85) {
        vec3 n_h = normalize(vec3(n_obj.x, 0.0, n_obj.z));
        // Right along wall when viewed from outside (+B = -V_w = +U_t), +T = -Y = +U_w = +V_t.
        vec3 right_o = normalize(cross(vec3(0.0, 1.0, 0.0), n_h));
        t_obj = vec3(0.0, -1.0, 0.0);
        float horiz = -dot(op, right_o);
        uv_w = vec2(-wp.y / tile_w + 0.002, horiz / tile_w + house_off.x * 1.7);
        uv_t = vec2(-horiz / tile_t + house_off.y * 2.3, -wp.y / tile_t + 0.039);
    } else {
        float sy = n_obj.y >= 0.0 ? 1.0 : -1.0;
        t_obj = vec3(1.0, 0.0, 0.0);
        uv_w = vec2(op.x / tile_w + house_off.y, op.z * sy / tile_w);
        uv_t = vec2(-op.z * sy / tile_t + house_off.x, op.x / tile_t);
    }

    vec3 w_alb = texture(albedo_tex, uv_w).rgb;
    vec3 t_alb = texture(grain_albedo, uv_t).rgb;
    vec3 nm_w = unpack_nm_str(texture(normal_tex, uv_w).rgb, 1.35);
    vec3 nm_t = unpack_nm_str(texture(grain_normal, uv_t).rgb, 0.85);
    // Align grain_normal (+U_t = +B, -V_t = -T) into the (+T, +B) tangent frame.
    vec3 nm = normalize(vec3(nm_w.x - nm_t.y, nm_w.y + nm_t.x, nm_w.z * nm_t.z));
    float r = texture(roughness_tex, uv_w).r;
    float w_ao = texture(ao_tex, uv_w).r;

    // Normalize both textures by source_color uniforms so division stays centered at 1.0 in BOTH
    // Compatibility (sRGB) and Forward+ (linear), preserving vivid house colours plus bold wood grain/seams.
    vec3 w_det = clamp(w_alb / walls_mean, 0.0, 1.35);
    vec3 t_norm = clamp(t_alb / trim_mean, 0.15, 1.65);
    float t_rel = dot(t_norm, vec3(0.2126, 0.7152, 0.0722));
    float grain_mod = clamp(0.18 + 0.82 * t_rel, 0.40, 1.22);
    float seam_shade = mix(0.45, 1.0, w_ao);
    // Gently pull down very light cream walls (e.g. Post Office) so planks and grain stay crisp in direct sun.
    float c_lum = dot(colour, vec3(0.2126, 0.7152, 0.0722));
    float bright_pull = mix(0.95, 0.80, smoothstep(0.60, 0.90, c_lum));
    float weather = 0.90 + 0.18 * fbm2(vec2(wp.x + wp.z, wp.y * 1.4) * 0.45);
    float base_damp = mix(0.84, 1.0, smoothstep(0.25, 0.95, wp.y));

    ALBEDO = colour * w_det * grain_mod * seam_shade * weather * base_damp * bright_pull;
    ROUGHNESS = clamp(mix(0.60, 0.94, (r - 0.36) / 0.56) + (0.95 - grain_mod) * 0.18, 0.56, 0.96);
    SPECULAR = 0.34;
    AO = min(w_ao, mix(0.62, 1.0, clamp(t_rel, 0.0, 1.0)));
    AO_LIGHT_AFFECT = 0.70;

    // Build orthonormal world-space TBN (+T = +U_w, +B = -V_w = cross(N, T)) and transform to view space.
    vec3 n_w = normalize(wn);
    vec3 t_w = MODEL_NORMAL_MATRIX * t_obj;
    t_w = t_w - n_w * dot(t_w, n_w);
    t_w = length(t_w) > 1e-4 ? normalize(t_w) : normalize(cross(abs(n_w.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(0.0, 0.0, -1.0), n_w));
    vec3 b_w = normalize(cross(n_w, t_w));
    TANGENT = normalize((VIEW_MATRIX * vec4(t_w, 0.0)).xyz);
    BINORMAL = normalize((VIEW_MATRIX * vec4(b_w, 0.0)).xyz);
    NORMAL_MAP = vec3(nm.xy * 0.5 + 0.5, 1.0);
    NORMAL_MAP_DEPTH = 1.0;
    }
}
";

        private const string ShingleCode = @"
shader_type spatial;
uniform float pbr_enabled = 1.0;
uniform vec3 colour : source_color = vec3(0.2, 0.19, 0.27);
uniform vec3 roofs_mean : source_color = vec3(0.565, 0.525, 0.460);
uniform float tile = 5.6;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D roughness_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D ao_tex : filter_linear_mipmap, repeat_enable;
varying vec3 op;
varying vec3 on;
varying vec3 wp;
varying vec3 wn;
varying float slope_sign;
varying float is_flat_mesh;
varying vec2 roof_off;
" + Noise + PbrHelpers + @"
void vertex() {
    vec3 sc = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    op = VERTEX * sc;
    on = normalize(NORMAL);
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    // Roof slabs run along local Z (ridge) and local X (slope). Orient +V strictly downhill on every slope.
    float x_up = (MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).y;
    slope_sign = x_up > 0.02 ? -1.0 : 1.0;
    is_flat_mesh = abs(x_up) < 0.02 ? 1.0 : 0.0;
    vec2 origin = MODEL_MATRIX[3].xz;
    roof_off = vec2(hash21(floor(origin * 0.5) + 3.1), hash21(floor(origin * 0.5) + 27.7));
}
void fragment() {
    if (pbr_enabled < 0.5) {
        ALBEDO = colour;
        ROUGHNESS = 0.76;
        SPECULAR = 0.32;
    } else {
    vec3 n_obj = normalize(on);
    vec3 t_obj;
    vec2 uv;
    if (is_flat_mesh > 0.5 && n_obj.y > 0.25 && n_obj.y < 0.94 && length(n_obj.xz) > 0.25) {
        // Sloped pyramid/cone roof (e.g. watchtowers): orient courses horizontally on each face, overlapping downhill.
        vec3 out_h = normalize(vec3(op.x >= 0.0 ? 1.0 : -1.0, 0.0, op.z >= 0.0 ? 1.0 : -1.0));
        t_obj = normalize(cross(vec3(0.0, 1.0, 0.0), out_h));
        float horiz = dot(op, t_obj);
        float down = dot(op, out_h) * 0.85 - op.y * 0.55;
        uv = vec2(horiz / tile + roof_off.x, down / tile + roof_off.y);
    } else if (abs(n_obj.y) >= 0.45) {
        // Top/bottom of pitched slab: courses run along Z (+U), overlapping downhill along +V.
        float sy = n_obj.y >= 0.0 ? 1.0 : -1.0;
        t_obj = vec3(0.0, 0.0, -slope_sign * sy);
        uv = vec2(-op.z * slope_sign * sy / tile + roof_off.x * 2.0, op.x * slope_sign / tile + roof_off.y * 0.5);
    } else if (abs(n_obj.z) > abs(n_obj.x)) {
        float sz = n_obj.z >= 0.0 ? 1.0 : -1.0;
        t_obj = vec3(sz, 0.0, 0.0);
        uv = vec2(op.x * sz / tile, -op.y / tile);
    } else {
        float sx = n_obj.x >= 0.0 ? 1.0 : -1.0;
        t_obj = vec3(0.0, 0.0, -sx);
        uv = vec2(-op.z * sx / tile, -op.y / tile);
    }

    vec3 tex_alb = texture(albedo_tex, uv).rgb;
    vec3 nm = unpack_nm_str(texture(normal_tex, uv).rgb, 1.15);
    float r = texture(roughness_tex, uv).r;
    float ao = texture(ao_tex, uv).r;

    // Normalize roof_slates_02 via source_color roofs_mean so both Compatibility (sRGB) and Forward+ (linear)
    // keep rich deep barn-red / charcoal-slate / plum-slate roof colours with full weathered tile detail.
    vec3 slate_det = clamp(tex_alb / roofs_mean, 0.0, 1.55);
    float weather = 0.88 + 0.24 * fbm2(wp.xz * 0.35 + 7.0);

    ALBEDO = mix(tex_alb * 0.66, colour * slate_det * 1.25, 0.72) * weather;
    ROUGHNESS = clamp(r, 0.52, 0.96);
    SPECULAR = 0.38;
    AO = ao;
    AO_LIGHT_AFFECT = 0.65;

    // Build orthonormal world-space TBN (+T = +U, +B = -V = cross(N, T)) and transform to view space.
    vec3 n_w = normalize(wn);
    vec3 t_w = MODEL_NORMAL_MATRIX * t_obj;
    t_w = t_w - n_w * dot(t_w, n_w);
    t_w = length(t_w) > 1e-4 ? normalize(t_w) : normalize(cross(abs(n_w.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(0.0, 0.0, -1.0), n_w));
    vec3 b_w = normalize(cross(n_w, t_w));
    TANGENT = normalize((VIEW_MATRIX * vec4(t_w, 0.0)).xyz);
    BINORMAL = normalize((VIEW_MATRIX * vec4(b_w, 0.0)).xyz);
    NORMAL_MAP = vec3(nm.xy * 0.5 + 0.5, 1.0);
    NORMAL_MAP_DEPTH = 1.0;
    }
}
";

        private const string TriplanarPbrCode = @"
shader_type spatial;
uniform float pbr_enabled = 1.0;
uniform vec3 tint : source_color = vec3(1.0, 1.0, 1.0);
uniform vec3 fallback_albedo : source_color = vec3(1.0, 1.0, 1.0);
uniform float tile = 2.0;
uniform bool vertical_grain = false;
uniform bool along_z = false;
uniform float rough_min = 0.50;
uniform float rough_max = 0.95;
uniform float spec_val = 0.38;
uniform float normal_depth = 1.4;
uniform float ao_affect = 0.50;
uniform float desaturate = 0.0;
uniform vec3 norm_div : source_color = vec3(1.0, 1.0, 1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_enable;
uniform sampler2D roughness_tex : filter_linear_mipmap, repeat_enable;
uniform sampler2D ao_tex : filter_linear_mipmap, repeat_enable;
varying vec3 op;
varying vec3 on;
varying vec3 wp;
varying vec3 wn;
varying vec2 inst_off;
" + Noise + PbrHelpers + @"
void vertex() {
    vec3 sc = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    op = VERTEX * sc;
    on = normalize(NORMAL);
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    vec3 o = MODEL_MATRIX[3].xyz;
    inst_off = vec2(hash21(o.xz * 0.73 + o.y * 1.13), hash21(o.zx * 0.91 + 17.3));
}
void fragment() {
    if (pbr_enabled < 0.5) {
        ALBEDO = tint * fallback_albedo;
        ROUGHNESS = mix(rough_min, rough_max, 0.55);
        SPECULAR = spec_val;
    } else {
    vec3 n_o = normalize(on);
    vec3 w = pow(abs(n_o), vec3(12.0));
    w = vec3(w.x > 0.04 ? w.x : 0.0, w.y > 0.04 ? w.y : 0.0, w.z > 0.04 ? w.z : 0.0);
    float w_sum = w.x + w.y + w.z;
    if (w_sum < 1e-4) { w = pow(abs(n_o), vec3(4.0)); w_sum = max(w.x + w.y + w.z, 1e-4); }
    w /= w_sum;

    float sx = n_o.x >= 0.0 ? 1.0 : -1.0;
    float sy = n_o.y >= 0.0 ? 1.0 : -1.0;
    float sz = n_o.z >= 0.0 ? 1.0 : -1.0;

    vec3 alb = vec3(0.0);
    vec3 n_acc = vec3(0.0);
    float r_acc = 0.0;
    float ao_acc = 0.0;

    if (w.x > 0.0) {
        vec2 uv_x = vertical_grain
            ? vec2(-op.y / tile + inst_off.x, op.z * sx / tile + inst_off.y)
            : vec2(-op.z * sx / tile + inst_off.x, -op.y / tile + inst_off.y);
        alb += texture(albedo_tex, uv_x).rgb * w.x;
        r_acc += texture(roughness_tex, uv_x).r * w.x;
        ao_acc += texture(ao_tex, uv_x).r * w.x;
        vec3 nm = unpack_nm_str(texture(normal_tex, uv_x).rgb, normal_depth);
        // When vertical_grain rotates UV 90 deg: +U = -Y, -V = -Z*sx -> swap & sign xy.
        vec3 nx_o = vertical_grain
            ? vec3(n_o.x * nm.z, n_o.y - nm.x, n_o.z - nm.y * sx)
            : vec3(n_o.x * nm.z, n_o.y + nm.y, n_o.z - nm.x * sx);
        n_acc += nx_o * w.x;
    }
    if (w.y > 0.0) {
        vec2 uv_y = along_z
            ? vec2(op.z / tile + inst_off.x, -op.x * sy / tile + inst_off.y)
            : vec2(op.x * sy / tile + inst_off.x, op.z / tile + inst_off.y);
        alb += texture(albedo_tex, uv_y).rgb * w.y;
        r_acc += texture(roughness_tex, uv_y).r * w.y;
        ao_acc += texture(ao_tex, uv_y).r * w.y;
        vec3 nm = unpack_nm_str(texture(normal_tex, uv_y).rgb, normal_depth);
        vec3 ny_o = along_z
            ? vec3(n_o.x + nm.y * sy, n_o.y * nm.z, n_o.z + nm.x)
            : vec3(n_o.x + nm.x * sy, n_o.y * nm.z, n_o.z - nm.y);
        n_acc += ny_o * w.y;
    }
    if (w.z > 0.0) {
        vec2 uv_z = vertical_grain
            ? vec2(-op.y / tile + inst_off.y, -op.x * sz / tile + inst_off.x)
            : vec2(op.x * sz / tile + inst_off.x, -op.y / tile + inst_off.y);
        alb += texture(albedo_tex, uv_z).rgb * w.z;
        r_acc += texture(roughness_tex, uv_z).r * w.z;
        ao_acc += texture(ao_tex, uv_z).r * w.z;
        vec3 nm = unpack_nm_str(texture(normal_tex, uv_z).rgb, normal_depth);
        vec3 nz_o = vertical_grain
            ? vec3(n_o.x + nm.y * sz, n_o.y - nm.x, n_o.z * nm.z)
            : vec3(n_o.x + nm.x * sz, n_o.y + nm.y, n_o.z * nm.z);
        n_acc += nz_o * w.z;
    }

    alb = clamp(alb / norm_div, 0.0, 1.45);
    if (desaturate > 0.001) {
        float lum = dot(alb, vec3(0.2126, 0.7152, 0.0722));
        alb = mix(alb, vec3(lum), desaturate);
    }
    float weather = 0.88 + 0.24 * fbm2(wp.xz * 0.28 + wp.y * 0.35);

    ALBEDO = alb * tint * weather;
    ROUGHNESS = clamp(mix(rough_min, rough_max, r_acc), rough_min, rough_max);
    SPECULAR = spec_val;
    AO = ao_acc;
    AO_LIGHT_AFFECT = ao_affect;

    vec3 n_w = normalize(MODEL_NORMAL_MATRIX * normalize(n_acc));
    vec3 ng_w = normalize(wn);
    vec3 tg, bg;
    NORMAL_MAP = encode_world_normal(n_w, ng_w, tg, bg);
    TANGENT = normalize((VIEW_MATRIX * vec4(tg, 0.0)).xyz);
    BINORMAL = normalize((VIEW_MATRIX * vec4(bg, 0.0)).xyz);
    NORMAL_MAP_DEPTH = 1.0;
    }
}
";

        private const string TriplanarDetailPbrCode = @"
shader_type spatial;
uniform float pbr_enabled = 1.0;
uniform vec3 tint : source_color = vec3(1.0, 1.0, 1.0);
uniform vec3 fallback_albedo : source_color = vec3(1.0, 1.0, 1.0);
uniform float tile = 2.0;
uniform bool vertical_grain = false;
uniform bool along_z = false;
uniform float rough_min = 0.50;
uniform float rough_max = 0.95;
uniform float spec_val = 0.38;
uniform float normal_depth = 1.4;
uniform float ao_affect = 0.50;
uniform float desaturate = 0.0;
uniform vec3 norm_div : source_color = vec3(1.0, 1.0, 1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D detail_tex : filter_linear_mipmap, repeat_enable;
varying vec3 op;
varying vec3 on;
varying vec3 wp;
varying vec3 wn;
varying vec2 inst_off;
" + Noise + PbrHelpers + @"
void vertex() {
    vec3 sc = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    op = VERTEX * sc;
    on = normalize(NORMAL);
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    vec3 o = MODEL_MATRIX[3].xyz;
    inst_off = vec2(hash21(o.xz * 0.73 + o.y * 1.13), hash21(o.zx * 0.91 + 17.3));
}
void fragment() {
    if (pbr_enabled < 0.5) {
        ALBEDO = tint * fallback_albedo;
        ROUGHNESS = mix(rough_min, rough_max, 0.55);
        SPECULAR = spec_val;
    } else {
    vec3 n_o = normalize(on);
    vec3 w = pow(abs(n_o), vec3(12.0));
    w = vec3(w.x > 0.04 ? w.x : 0.0, w.y > 0.04 ? w.y : 0.0, w.z > 0.04 ? w.z : 0.0);
    float w_sum = w.x + w.y + w.z;
    if (w_sum < 1e-4) { w = pow(abs(n_o), vec3(4.0)); w_sum = max(w.x + w.y + w.z, 1e-4); }
    w /= w_sum;

    float sx = n_o.x >= 0.0 ? 1.0 : -1.0;
    float sy = n_o.y >= 0.0 ? 1.0 : -1.0;
    float sz = n_o.z >= 0.0 ? 1.0 : -1.0;

    vec3 alb = vec3(0.0);
    vec3 n_acc = vec3(0.0);
    float r_acc = 0.0;
    float ao_acc = 0.0;

    if (w.x > 0.0) {
        vec2 uv_x = vertical_grain
            ? vec2(-op.y / tile + inst_off.x, op.z * sx / tile + inst_off.y)
            : vec2(-op.z * sx / tile + inst_off.x, -op.y / tile + inst_off.y);
        vec4 det = texture(detail_tex, uv_x);
        alb += texture(albedo_tex, uv_x).rgb * w.x;
        r_acc += det.b * w.x;
        ao_acc += det.a * w.x;
        vec3 nm = unpack_detail_nm_str(det.rg, normal_depth);
        vec3 nx_o = vertical_grain
            ? vec3(n_o.x * nm.z, n_o.y - nm.x, n_o.z - nm.y * sx)
            : vec3(n_o.x * nm.z, n_o.y + nm.y, n_o.z - nm.x * sx);
        n_acc += nx_o * w.x;
    }
    if (w.y > 0.0) {
        vec2 uv_y = along_z
            ? vec2(op.z / tile + inst_off.x, -op.x * sy / tile + inst_off.y)
            : vec2(op.x * sy / tile + inst_off.x, op.z / tile + inst_off.y);
        vec4 det = texture(detail_tex, uv_y);
        alb += texture(albedo_tex, uv_y).rgb * w.y;
        r_acc += det.b * w.y;
        ao_acc += det.a * w.y;
        vec3 nm = unpack_detail_nm_str(det.rg, normal_depth);
        vec3 ny_o = along_z
            ? vec3(n_o.x + nm.y * sy, n_o.y * nm.z, n_o.z + nm.x)
            : vec3(n_o.x + nm.x * sy, n_o.y * nm.z, n_o.z - nm.y);
        n_acc += ny_o * w.y;
    }
    if (w.z > 0.0) {
        vec2 uv_z = vertical_grain
            ? vec2(-op.y / tile + inst_off.y, -op.x * sz / tile + inst_off.x)
            : vec2(op.x * sz / tile + inst_off.x, -op.y / tile + inst_off.y);
        vec4 det = texture(detail_tex, uv_z);
        alb += texture(albedo_tex, uv_z).rgb * w.z;
        r_acc += det.b * w.z;
        ao_acc += det.a * w.z;
        vec3 nm = unpack_detail_nm_str(det.rg, normal_depth);
        vec3 nz_o = vertical_grain
            ? vec3(n_o.x + nm.y * sz, n_o.y - nm.x, n_o.z * nm.z)
            : vec3(n_o.x + nm.x * sz, n_o.y + nm.y, n_o.z * nm.z);
        n_acc += nz_o * w.z;
    }

    alb = clamp(alb / norm_div, 0.0, 1.45);
    if (desaturate > 0.001) {
        float lum = dot(alb, vec3(0.2126, 0.7152, 0.0722));
        alb = mix(alb, vec3(lum), desaturate);
    }
    float weather = 0.88 + 0.24 * fbm2(wp.xz * 0.28 + wp.y * 0.35);

    ALBEDO = alb * tint * weather;
    ROUGHNESS = clamp(mix(rough_min, rough_max, r_acc), rough_min, rough_max);
    SPECULAR = spec_val;
    AO = ao_acc;
    AO_LIGHT_AFFECT = ao_affect;

    vec3 n_w = normalize(MODEL_NORMAL_MATRIX * normalize(n_acc));
    vec3 ng_w = normalize(wn);
    vec3 tg, bg;
    NORMAL_MAP = encode_world_normal(n_w, ng_w, tg, bg);
    TANGENT = normalize((VIEW_MATRIX * vec4(tg, 0.0)).xyz);
    BINORMAL = normalize((VIEW_MATRIX * vec4(bg, 0.0)).xyz);
    NORMAL_MAP_DEPTH = 1.0;
    }
}
";

        private const string FoliageCode = @"
shader_type spatial;
render_mode diffuse_lambert_wrap;
uniform vec3 colour : source_color = vec3(0.2, 0.45, 0.15);
uniform vec3 tip : source_color = vec3(0.55, 0.7, 0.2);
uniform float base = 0.0;
uniform float height = 1.0;
varying vec3 op;
varying float sky_facing;
" + Noise + @"
void vertex() {
    op = VERTEX;
    sky_facing = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz).y;
}
void fragment() {
    // Lighter towards the top of the plant and on the lumps that face the sky.
    float up = clamp((op.y - base) / height, 0.0, 1.0) * 0.55 + clamp(sky_facing, 0.0, 1.0) * 0.45;
    float leaf = vnoise(op.xz * 9.0 + op.y * 7.0);
    ALBEDO = mix(colour, tip, up * 0.75 + leaf * 0.2) * (0.8 + 0.4 * leaf);
    ROUGHNESS = mix(0.93, 0.84, up);
    SPECULAR = 0.18;
    BACKLIGHT = tip * 0.15;
}
";

        private const string FoliageCardCode = @"
shader_type spatial;
render_mode cull_disabled, depth_draw_opaque, alpha_to_coverage;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap, repeat_disable;
uniform vec3 tint : source_color = vec3(1.0, 1.0, 1.0);
uniform float normal_strength = 0.45;
uniform float alpha_scissor = 0.38;
varying vec2 inst_var;
" + Noise + @"
void vertex() {
    vec2 cell = floor(MODEL_MATRIX[3].xz * 2.0 + 0.5);
    inst_var = vec2(hash21(cell + vec2(11.7, 37.3)), hash21(cell + vec2(53.1, 19.9)));

    // Gentle grounded breeze sway: bases at y <= 0 never detach from the ground.
    float sway_w = clamp(VERTEX.y * 0.25, 0.0, 1.0);
    if (sway_w > 0.0) {
        vec3 world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        float phase = world_pos.x * 0.35 + world_pos.z * 0.27;
        float gust_x = (sin(TIME * 1.45 + phase) * 0.045 + sin(TIME * 3.10 + phase * 1.9 + VERTEX.y * 1.2) * 0.015) * sway_w;
        float gust_z = (cos(TIME * 1.15 + world_pos.z * 0.39 - world_pos.x * 0.21) * 0.032 + cos(TIME * 2.60 + phase * 1.5) * 0.012) * sway_w;
        vec3 wind_w = vec3(gust_x, 0.0, gust_z);
        vec3 ax = MODEL_MATRIX[0].xyz;
        vec3 az = MODEL_MATRIX[2].xyz;
        float lx = length(ax);
        float lz = length(az);
        if (lx > 1e-4) {
            VERTEX.x += dot(wind_w, ax / lx);
        }
        if (lz > 1e-4) {
            VERTEX.z += dot(wind_w, az / lz);
        }
    }
}
void fragment() {
    vec4 tex = texture(albedo_tex, UV);
    vec2 tex_size = vec2(textureSize(albedo_tex, 0));
    vec2 uv_dx = dFdx(UV) * tex_size;
    vec2 uv_dy = dFdy(UV) * tex_size;
    float mip_level = max(0.0, 0.5 * log2(max(dot(uv_dx, uv_dx), dot(uv_dy, uv_dy))));
    ALPHA = clamp(tex.a * (1.0 + mip_level * 0.25), 0.0, 1.0);
    ALPHA_SCISSOR_THRESHOLD = alpha_scissor;

    // Un-flip Godot's automatic backface normal flip BEFORE applying normal map so
    // Blender-transferred outward spherical/lobe normals shade both sides of every leaf card
    // as one cohesive sunlit crown volume.
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }
    if (normal_strength > 0.001) {
        NORMAL_MAP = texture(normal_tex, UV).rgb;
        NORMAL_MAP_DEPTH = normal_strength;
    } else {
        NORMAL_MAP_DEPTH = 0.0;
    }

    // Subtle per-instance world-position hue & value variation so neighbouring trees/bushes vary naturally.
    // Multiply COLOR.rgb so vertex-colored ferns and shrubs (COLOR_0) keep their per-frond/crown shading
    // (meshes without COLOR_0 default to vec4(1.0) in Godot 4).
    vec3 inst_tint = mix(vec3(0.93, 0.98, 0.96), vec3(1.07, 1.02, 0.91), inst_var.x) * mix(0.94, 1.06, inst_var.y);
    ALBEDO = tex.rgb * COLOR.rgb * tint * inst_tint;
    ROUGHNESS = 0.76;
    SPECULAR = 0.14;
    METALLIC = 0.0;
    BACKLIGHT = ALBEDO * 0.32;
}
";

        private const string WaterCode = @"
shader_type spatial;
uniform vec3 deep : source_color = vec3(0.015, 0.065, 0.155);
uniform vec3 shallow : source_color = vec3(0.045, 0.175, 0.285);
uniform float water_reflections = 1.0;
varying vec3 wp;
" + Noise + @"
vec3 vnoise_d(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    vec2 du = 6.0 * f * (1.0 - f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    float k1 = b - a;
    float k2 = c - a;
    float k3 = a - b - c + d;
    return vec3(a + k1 * u.x + k2 * u.y + k3 * u.x * u.y, du * vec2(k1 + k3 * u.y, k2 + k3 * u.x));
}
void vertex() { wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
void fragment() {
    if (water_reflections < 0.5) {
        ALBEDO = mix(deep, shallow, 0.42);
        METALLIC = 0.0;
        SPECULAR = 0.05;
        ROUGHNESS = 0.85;
    } else {
    float dist = length(INV_VIEW_MATRIX[3].xyz - wp);
    // Distance attenuation keeps basin ripples crisp while preventing horizon shimmer.
    float fade_fine = 1.0 - smoothstep(30.0, 130.0, dist);
    float fade_mid = 1.0 - smoothstep(120.0, 480.0, dist);
    float fade_swell = 1.0 - smoothstep(320.0, 1100.0, dist);

    // Three rotated wave scales moving in different directions so ripples never tile.
    mat2 m1 = mat2(vec2(0.14, 0.08), vec2(-0.11, 0.21));
    mat2 m2 = mat2(vec2(0.52, -0.34), vec2(0.41, 0.62));
    mat2 m3 = mat2(vec2(-1.35, 0.85), vec2(-0.95, -1.55));

    vec3 w1 = vnoise_d(m1 * wp.xz + vec2(TIME * 0.06, TIME * 0.04));
    vec3 w2 = vnoise_d(m2 * wp.xz + vec2(-TIME * 0.22, TIME * 0.16));
    vec3 w3 = vnoise_d(m3 * wp.xz + vec2(TIME * 0.36, -TIME * 0.28));

    // Analytic world-space gradient (grad_world = grad_local * M), tilted by a few degrees.
    vec2 slope = (w1.yz * m1) * (0.50 * fade_swell)
               + (w2.yz * m2) * (0.22 * fade_mid)
               + (w3.yz * m3) * (0.062 * fade_fine);
    vec3 n_world = normalize(vec3(-slope.x, 1.0, -slope.y));
    NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);

    // Dielectric water: Godot computes Schlick Fresnel sky reflection from SPECULAR and NORMAL.
    float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
    float swell = w1.x * 0.65 + w2.x * 0.25 + w3.x * 0.10;
    ALBEDO = mix(deep, shallow, clamp(swell * 0.72 + (1.0 - ndotv) * 0.12, 0.0, 1.0));
    METALLIC = 0.0;
    SPECULAR = 0.5;
    float chop = abs(w2.x - 0.5) * 2.0 * fade_mid + (1.0 - fade_fine) * 0.40;
    ROUGHNESS = clamp(0.025 + 0.03 * chop + 0.025 * (1.0 - fade_mid), 0.02, 0.09);
    }
}
";

        private const string SkyCode = @"
shader_type sky;
uniform vec3 top_colour : source_color = vec3(0.20, 0.25, 0.45);
uniform vec3 mid_colour : source_color = vec3(0.48, 0.43, 0.53);
uniform vec3 horizon_colour : source_color = vec3(0.96, 0.70, 0.50);
uniform vec3 anti_horizon_colour : source_color = vec3(0.68, 0.58, 0.58);
uniform vec3 sun_colour : source_color = vec3(1.0, 0.83, 0.56);
uniform vec3 ground_colour : source_color = vec3(0.07, 0.09, 0.14);
uniform vec3 night_top : source_color = vec3(0.048, 0.072, 0.138);
uniform vec3 night_horizon : source_color = vec3(0.090, 0.138, 0.240);
uniform vec3 night_ground : source_color = vec3(0.045, 0.065, 0.130);
uniform float night = 0.0;
" + Noise + @"
void sky() {
    vec3 dir = normalize(EYEDIR);
    float h = max(dir.y, 0.0);
    float sun_dot = dot(dir, LIGHT0_DIRECTION);
    float toward = max(sun_dot, 0.0);
    float sun_side = smoothstep(-0.55, 0.65, sun_dot);

    vec3 hor = mix(anti_horizon_colour, horizon_colour, sun_side);
    vec3 mid = mix(mix(top_colour, mid_colour, 0.65), mid_colour, sun_side);
    vec3 day = mix(hor, mid, smoothstep(0.0, 0.23, h));
    day = mix(day, top_colour, smoothstep(0.14, 0.65, h));
    vec3 dark = mix(night_horizon, night_top, smoothstep(0.0, 0.6, h));

    // Warm Mie scatter concentrated near the low sun and lower sky so the zenith stays cool blue-violet.
    float low_band = 1.0 - smoothstep(0.10, 0.50, h);
    float sun_glow = 0.26 * pow(toward, 4.5) + 0.14 * pow(toward, 2.0) * low_band;
    day += sun_colour * (sun_glow + (AT_CUBEMAP_PASS ? 0.0 : 0.35 * pow(toward, 55.0)));
    if (!AT_CUBEMAP_PASS) {
        day = mix(day, vec3(1.0, 0.95, 0.85) * 2.2, smoothstep(0.9986, 0.9993, toward));
    }
    dark += vec3(0.55, 0.65, 0.9) * (0.25 * pow(toward, 60.0) + (AT_CUBEMAP_PASS ? 0.0 : 2.0 * smoothstep(0.9990, 0.9995, toward)));

    // Soft streaks of cloud: dusty mauve-taupe away from the sun, warm apricot toward it.
    // They stand still: a sky that moves has its reflections filtered again every frame.
    vec2 cp = dir.xz / (dir.y + 0.18) * 1.3;
    float cloud = smoothstep(0.50, 0.85, fbm(cp * vec2(0.55, 1.2))) * smoothstep(0.02, 0.25, dir.y);
    vec3 day_cloud = mix(vec3(0.36, 0.29, 0.32), vec3(0.86, 0.58, 0.39), smoothstep(-0.10, 0.85, sun_dot));
    day = mix(day, day_cloud, cloud * 0.38);
    dark = mix(dark, vec3(0.08, 0.11, 0.19), cloud * 0.45);

    // Stars come out with the night.
    vec2 sp = dir.xz / (abs(dir.y) + 0.35) * 70.0;
    float star = step(0.992, hash21(floor(sp))) * smoothstep(0.35, 0.0, length(fract(sp) - 0.5)) * smoothstep(0.05, 0.3, dir.y);
    dark += vec3(0.9, 0.95, 1.0) * star * (1.0 - cloud);

    if (AT_CUBEMAP_PASS) {
        // In the radiance map: moderately reinforce cool zenith and anti-sun fill consistent with
        // the cooler visible sky, while keeping warm golden horizon bounce on sun-facing surfaces.
        float cool = smoothstep(0.30, -0.45, sun_dot) * 0.62 + smoothstep(0.15, 0.65, h) * 0.45;
        day = mix(day, vec3(0.05, 0.11, 0.26), clamp(cool, 0.0, 0.78));
    }

    vec3 col = mix(day, dark, night);
    if (AT_CUBEMAP_PASS) {
        // Below the horizon in the radiance map: fade straight into cool dark ground bounce so
        // undersides and shaded walls shade naturally rather than picking up sea-horizon haze.
        col = mix(col, mix(ground_colour, night_ground, night), smoothstep(0.0, -0.35, dir.y));
    } else {
        // Below the horizon: the haze the sea fades into.
        col = mix(col, mix(hor * 0.78, night_horizon, night), smoothstep(0.0, -0.08, dir.y));
    }
    COLOR = col;
}
";

        private const string HealthBarCode = @"
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled;
uniform float hp = 1.0;
void vertex() {
    // Faces the camera wherever it stands, at the node's own scale.
    mat4 facing = mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    facing = facing * mat4(vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0), vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0), vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0), vec4(0.0, 0.0, 0.0, 1.0));
    MODELVIEW_MATRIX = VIEW_MATRIX * facing;
    MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
}
void fragment() {
    float inside = step(0.03, UV.x) * step(UV.x, 0.97) * step(0.2, UV.y) * step(UV.y, 0.8);
    vec3 fill = mix(vec3(0.95, 0.30, 0.22), vec3(0.72, 0.10, 0.12), UV.y);
    vec3 bar = mix(vec3(0.16, 0.17, 0.22), fill, step(UV.x, 0.03 + 0.94 * hp));
    ALBEDO = mix(vec3(0.03, 0.03, 0.05), bar, inside);
}
";

        /// <summary>A bar over an enemy's head; each enemy has its own, set through the <c>hp</c> parameter (0..1).</summary>
        public static ShaderMaterial HealthBar() => new ShaderMaterial { Shader = Get("healthbar", HealthBarCode) };

        /// <summary>
        /// Doc 07 §5's "static busy-belt scrolling texture" for a belt drawn far (BeltLod): pale bands of
        /// mail sliding along the tile's length (UV.x, the way the belt runs) over the rubber, by TIME
        /// alone, so nothing is updated from the CPU.
        /// </summary>
        private const string BusyBeltCode = @"
shader_type spatial;
render_mode cull_disabled, shadows_disabled;
uniform float speed = 1.0;
void fragment() {
    float along = fract(UV.x * 4.0 - TIME * speed);
    float band = smoothstep(0.15, 0.25, along) * (1.0 - smoothstep(0.55, 0.65, along));
    float lanes = step(0.12, UV.y) * step(UV.y, 0.44) + step(0.56, UV.y) * step(UV.y, 0.88);
    ALBEDO = mix(vec3(0.10, 0.10, 0.11), vec3(0.83, 0.76, 0.62), band * lanes);
    ROUGHNESS = 0.9;
}
";

        /// <summary>The far belts' surface; one material for all, the bands' speed a Conveyor Belt's (2 m/s over a 2 m tile of four bands).</summary>
        public static ShaderMaterial BusyBelt()
        {
            if (Materials.TryGetValue("busy_belt", out var m)) return m;
            m = new ShaderMaterial { Shader = Get("busy_belt", BusyBeltCode) };
            m.SetShaderParameter("speed", 4.0f);
            Materials["busy_belt"] = m;
            return m;
        }

        private static readonly Dictionary<string, Shader> Compiled = new Dictionary<string, Shader>();
        private static readonly Dictionary<string, ShaderMaterial> Materials = new Dictionary<string, ShaderMaterial>();
        private static readonly List<WeakReference<ShaderMaterial>> WaterMaterials = new List<WeakReference<ShaderMaterial>>();
        private static bool _waterReflectionsEnabled = true;

        /// <summary>Updates all live PBR and water materials immediately from resolved graphics settings without rebuilding the world.</summary>
        public static void ApplyGraphics(EffectiveGraphics gfx)
        {
            PbrMaterials.ApplyGraphics(gfx);
            _waterReflectionsEnabled = gfx.WaterReflections;
            ApplyUniform(WaterMaterials, "water_reflections", gfx.WaterReflections ? 1.0f : 0.0f);
        }

        /// <summary>Updates all live PBR and water materials immediately without rebuilding the world.</summary>
        public static void ApplyGraphics(bool pbrTextures, bool waterReflections)
        {
            PbrMaterials.ApplyConfig(pbrTextures ? PbrRenderConfig.Full : PbrRenderConfig.Disabled);
            _waterReflectionsEnabled = waterReflections;
            ApplyUniform(WaterMaterials, "water_reflections", waterReflections ? 1.0f : 0.0f);
        }

        private static ShaderMaterial TrackPbr(ShaderMaterial material, bool texturesComplete = true, bool supportsHighDetail = false) =>
            PbrMaterials.Register(material, texturesComplete, supportsHighDetail);

        private static ShaderMaterial TrackWater(ShaderMaterial material)
        {
            material.SetShaderParameter("water_reflections", _waterReflectionsEnabled ? 1.0f : 0.0f);
            PruneAndAdd(WaterMaterials, material);
            return material;
        }

        private static void PruneAndAdd(List<WeakReference<ShaderMaterial>> list, ShaderMaterial material)
        {
            int write = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].TryGetTarget(out var existing) && GodotObject.IsInstanceValid(existing))
                {
                    if (ReferenceEquals(existing, material)) return;
                    list[write++] = list[i];
                }
            }
            if (write < list.Count) list.RemoveRange(write, list.Count - write);
            list.Add(new WeakReference<ShaderMaterial>(material));
        }

        private static void ApplyUniform(List<WeakReference<ShaderMaterial>> list, string param, float value)
        {
            int write = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].TryGetTarget(out var material) && GodotObject.IsInstanceValid(material))
                {
                    material.SetShaderParameter(param, value);
                    list[write++] = list[i];
                }
            }
            if (write < list.Count) list.RemoveRange(write, list.Count - write);
        }

        private sealed class PbrSet
        {
            public readonly Texture2D? Albedo, Normal, Roughness, Ao;
            public bool IsComplete => Albedo != null && Normal != null && Roughness != null && Ao != null;
            public PbrSet(Texture2D? albedo, Texture2D? normal, Texture2D? roughness, Texture2D? ao)
            {
                Albedo = albedo;
                Normal = normal;
                Roughness = roughness;
                Ao = ao;
            }
        }

        private static PbrSet? _walls, _roofs, _trim, _docks;

        private static Texture2D? LoadTexSafe(string path) =>
            ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;

        // Constant res:// paths loaded via ResourceLoader.Load so Godot's export dependency scan
        // detects every shipped texture and each texture is loaded once and cached for the session.
        private static PbrSet WallsSet() => _walls ??= new PbrSet(
            LoadTexSafe("res://assets/textures/walls/walls_albedo.jpg"),
            LoadTexSafe("res://assets/textures/walls/walls_normal.jpg"),
            LoadTexSafe("res://assets/textures/walls/walls_roughness.jpg"),
            LoadTexSafe("res://assets/textures/walls/walls_ao.jpg"));

        private static PbrSet RoofsSet() => _roofs ??= new PbrSet(
            LoadTexSafe("res://assets/textures/roofs/roofs_albedo.jpg"),
            LoadTexSafe("res://assets/textures/roofs/roofs_normal.jpg"),
            LoadTexSafe("res://assets/textures/roofs/roofs_roughness.jpg"),
            LoadTexSafe("res://assets/textures/roofs/roofs_ao.jpg"));

        private static PbrSet TrimSet() => _trim ??= new PbrSet(
            LoadTexSafe("res://assets/textures/trim/trim_albedo.jpg"),
            LoadTexSafe("res://assets/textures/trim/trim_normal.jpg"),
            LoadTexSafe("res://assets/textures/trim/trim_roughness.jpg"),
            LoadTexSafe("res://assets/textures/trim/trim_ao.jpg"));

        private static PbrSet DocksSet() => _docks ??= new PbrSet(
            LoadTexSafe("res://assets/textures/docks/docks_albedo.jpg"),
            LoadTexSafe("res://assets/textures/docks/docks_normal.jpg"),
            LoadTexSafe("res://assets/textures/docks/docks_roughness.jpg"),
            LoadTexSafe("res://assets/textures/docks/docks_ao.jpg"));

        private static void SetTex(ShaderMaterial material, string param, Texture2D? tex) =>
            PbrMaterials.SetTexture(material, param, tex);

        private static bool BindSet(ShaderMaterial material, PbrSet set, string prefix = "")
        {
            bool ok = true;
            ok &= PbrMaterials.SetTexture(material, $"{prefix}albedo_tex", set.Albedo);
            ok &= PbrMaterials.SetTexture(material, $"{prefix}normal_tex", set.Normal);
            ok &= PbrMaterials.SetTexture(material, $"{prefix}roughness_tex", set.Roughness);
            ok &= PbrMaterials.SetTexture(material, $"{prefix}ao_tex", set.Ao);
            return ok;
        }

        private static Shader Get(string name, string code)
        {
            if (!Compiled.TryGetValue(name, out var shader)) Compiled[name] = shader = new Shader { Code = code };
            return shader;
        }

        /// <param name="groundMap">Red: path, green: lawn, blue: paving, alpha: beach, over the rectangle of ground from <paramref name="origin"/>.</param>
        /// <summary>A generated island's biomes on the ground outside the town (<see cref="Ground"/>'s biome_map).</summary>
        public static void GroundBiomes(ShaderMaterial ground, Texture2D biomeMap, Vector2 origin, Vector2 size, Vector2 townSize)
        {
            using Variant map = biomeMap;
            ground.SetShaderParameter("biome_map", map);
            ground.SetShaderParameter("has_biomes", true);
            ground.SetShaderParameter("biome_origin", origin);
            ground.SetShaderParameter("biome_size", size);
            ground.SetShaderParameter("town_size", townSize);
        }

        public static ShaderMaterial Ground(Texture2D groundMap, Vector2 origin, Vector2 size, float seaLevel = -3.5f, Vector2? townSize = null)
        {
            var material = new ShaderMaterial { Shader = Get("ground", GroundCode) };
            // A Variant holding an object keeps a reference until C# finalises it, which at exit is
            // after the renderer has gone (Godot reports the texture as leaked); let it go here.
            using Variant map = groundMap;
            material.SetShaderParameter("ground_map", map);
            material.SetShaderParameter("map_origin", origin);
            material.SetShaderParameter("map_size", size);
            material.SetShaderParameter("sea_level", seaLevel);
            material.SetShaderParameter("town_size", townSize ?? size);
            bool complete = true;
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.Grass, "grass_albedo", "grass_detail");
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.Dirt, "dirt_albedo", "dirt_detail");
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.Paths, "path_albedo", "path_detail");
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.Rock, "rock_albedo", "rock_detail");
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.Sand, "sand_albedo", "sand_detail");
            complete &= PbrMaterials.BindDetailSet(material, PbrMaterials.ForestFloor, "forest_floor_albedo", "forest_floor_detail");
            return TrackPbr(material, texturesComplete: complete, supportsHighDetail: true);
        }

        public static ShaderMaterial Clapboard(Color colour)
        {
            string key = $"clapboard/{colour.ToHtml()}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("clapboard", ClapboardCode) };
            material.SetShaderParameter("colour", colour);
            bool complete = BindSet(material, WallsSet());
            var trim = TrimSet();
            complete &= PbrMaterials.SetTexture(material, "grain_albedo", trim.Albedo);
            complete &= PbrMaterials.SetTexture(material, "grain_normal", trim.Normal);
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        public static ShaderMaterial Shingles(Color colour)
        {
            string key = $"shingles/{colour.ToHtml()}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("shingles", ShingleCode) };
            material.SetShaderParameter("colour", colour);
            bool complete = BindSet(material, RoofsSet());
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        /// <summary>Weathered brown timber planks for trim, beams, posts, railings, fences, benches, counters, palisade and towers.</summary>
        public static ShaderMaterial TrimWood(Color? tint = null, bool vertical = false, float tile = 2.0f)
        {
            var c = tint ?? Colors.White;
            string key = $"trim/{c.ToHtml()}/{vertical}/{tile:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("triplanar_pbr", TriplanarPbrCode) };
            material.SetShaderParameter("tint", c);
            material.SetShaderParameter("fallback_albedo", new Color(0.38f, 0.30f, 0.23f));
            material.SetShaderParameter("tile", tile);
            material.SetShaderParameter("vertical_grain", vertical);
            material.SetShaderParameter("along_z", false);
            material.SetShaderParameter("rough_min", 0.56f);
            material.SetShaderParameter("rough_max", 0.95f);
            material.SetShaderParameter("spec_val", 0.36f);
            material.SetShaderParameter("normal_depth", 0.85f);
            material.SetShaderParameter("ao_affect", 0.50f);
            bool complete = BindSet(material, TrimSet());
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        /// <summary>Painted timber trim (weathered wood grain tinted cleanly by a paint colour, e.g. Post Office red trim or painted doors).</summary>
        public static ShaderMaterial PaintedWood(Color colour, bool vertical = false, float tile = 2.0f)
        {
            string key = $"painted_wood/{colour.ToHtml()}/{vertical}/{tile:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("triplanar_pbr", TriplanarPbrCode) };
            material.SetShaderParameter("tint", colour);
            material.SetShaderParameter("fallback_albedo", Colors.White);
            material.SetShaderParameter("tile", tile);
            material.SetShaderParameter("vertical_grain", vertical);
            material.SetShaderParameter("along_z", false);
            // Normalize trim_albedo via source_color sRGB mean (~0.376, 0.295, 0.225, slightly lifted for highlight headroom)
            // so painted trim and doors keep crisp photographic wood grain in BOTH Compatibility (sRGB) and Forward+ (linear).
            material.SetShaderParameter("norm_div", new Color(0.41f, 0.32f, 0.25f));
            material.SetShaderParameter("desaturate", 0.62f);
            material.SetShaderParameter("rough_min", 0.56f);
            material.SetShaderParameter("rough_max", 0.92f);
            material.SetShaderParameter("spec_val", 0.40f);
            material.SetShaderParameter("normal_depth", 0.95f);
            material.SetShaderParameter("ao_affect", 0.60f);
            bool complete = BindSet(material, TrimSet());
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        /// <summary>Weathered dock deck planks for harbour docks, jetties, Business Dock deck, piers, pontoons, and house porch decks.</summary>
        public static ShaderMaterial DockWood(Color? tint = null, bool alongZ = false, bool vertical = false, float tile = 2.2f)
        {
            var c = tint ?? Colors.White;
            string key = $"dock/{c.ToHtml()}/{alongZ}/{vertical}/{tile:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("triplanar_pbr", TriplanarPbrCode) };
            material.SetShaderParameter("tint", c);
            material.SetShaderParameter("fallback_albedo", new Color(0.42f, 0.34f, 0.27f));
            material.SetShaderParameter("tile", tile);
            material.SetShaderParameter("vertical_grain", vertical);
            material.SetShaderParameter("along_z", alongZ);
            // Weather wood_floor_deck's rich orange varnish down into natural sea-aged coastal timber while preserving full grain/knots.
            material.SetShaderParameter("desaturate", 0.42f);
            material.SetShaderParameter("rough_min", 0.44f);
            material.SetShaderParameter("rough_max", 0.92f);
            material.SetShaderParameter("spec_val", 0.40f);
            material.SetShaderParameter("normal_depth", 1.00f);
            material.SetShaderParameter("ao_affect", 0.55f);
            bool complete = BindSet(material, DocksSet());
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        /// <summary>Photoreal stone masonry (from the packed cobblestone PBR set) for foundations, harbour quay walls, roads, and chimneys.</summary>
        public static ShaderMaterial StoneMasonry(Color? tint = null, bool wet = false, float desaturate = 0.35f, float tile = 1.8f)
        {
            var c = tint ?? Colors.White;
            string key = $"stone/{c.ToHtml()}/{wet}/{desaturate:0.##}/{tile:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("triplanar_detail_pbr", TriplanarDetailPbrCode) };
            material.SetShaderParameter("tint", c);
            material.SetShaderParameter("fallback_albedo", new Color(0.50f, 0.49f, 0.48f));
            material.SetShaderParameter("tile", tile);
            material.SetShaderParameter("desaturate", desaturate);
            material.SetShaderParameter("rough_min", wet ? 0.28f : 0.68f);
            material.SetShaderParameter("rough_max", wet ? 0.74f : 0.95f);
            material.SetShaderParameter("spec_val", wet ? 0.55f : 0.34f);
            material.SetShaderParameter("normal_depth", 0.95f);
            material.SetShaderParameter("ao_affect", 0.55f);
            bool complete = PbrMaterials.BindDetailSet(material, PbrMaterials.Paths, "albedo_tex", "detail_tex");
            return Materials[key] = TrackPbr(material, texturesComplete: complete);
        }

        /// <param name="bottom">Mesh-space height where the plant's green starts.</param>
        /// <param name="height">How far above that it reaches.</param>
        public static ShaderMaterial Foliage(Color colour, Color tip, float bottom, float height)
        {
            string key = $"foliage/{colour.ToHtml()}/{tip.ToHtml()}/{bottom:0.##}/{height:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("foliage", FoliageCode) };
            material.SetShaderParameter("colour", colour);
            material.SetShaderParameter("tip", tip);
            material.SetShaderParameter("base", bottom);
            material.SetShaderParameter("height", height);
            return Materials[key] = material;
        }

        /// <summary>
        /// Alpha-tested foliage branch-cluster shader for realistic trees, ferns, and shrubs: un-flips
        /// backface normals before applying the normal map so spherical/lobe split normals shade both
        /// sides as one cohesive crown volume, preserves vertex color (COLOR_0) shading, adds gentle
        /// grounded breeze sway, subtle per-instance variation, and matte leaf translucency.
        /// </summary>
        public static ShaderMaterial Foliage(Texture2D albedo, Texture2D? normal, Color tint, float normalStrength = 0.45f, float alphaScissor = 0.38f)
        {
            float strength = normal != null ? normalStrength : 0f;
            float scissor = Mathf.Clamp(alphaScissor, 0.01f, 0.99f);
            string albedoKey = albedo != null ? albedo.GetInstanceId().ToString() : "null";
            string normalKey = normal != null ? normal.GetInstanceId().ToString() : "null";
            string key = $"foliage_card/{albedoKey}/{normalKey}/{tint.R:0.###},{tint.G:0.###},{tint.B:0.###}/{strength:0.###}/{scissor:0.###}";
            if (Materials.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
            var material = new ShaderMaterial { Shader = Get("foliage_card", FoliageCardCode) };
            SetTex(material, "albedo_tex", albedo);
            SetTex(material, "normal_tex", normal);
            material.SetShaderParameter("tint", tint);
            material.SetShaderParameter("normal_strength", strength);
            material.SetShaderParameter("alpha_scissor", scissor);
            return Materials[key] = material;
        }

        public static ShaderMaterial Water()
        {
            if (Materials.TryGetValue("water", out var cached)) return cached;
            return Materials["water"] = TrackWater(new ShaderMaterial { Shader = Get("water", WaterCode) });
        }

        public static ShaderMaterial Sky() => new ShaderMaterial { Shader = Get("sky", SkyCode) };
    }
}
