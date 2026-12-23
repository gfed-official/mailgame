using System.Collections.Generic;
using Godot;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The surfaces of the concept video that a plain colour cannot give: clapboard siding, shingle
    /// roofs, the dirt-and-cobble path through grass, soft foliage, the sea and the sunset sky.
    /// All of it is procedural (no texture files) and works in both renderers.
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
float fbm(vec2 p) {
    float a = 0.5, s = 0.0;
    for (int i = 0; i < 4; i++) { s += a * vnoise(p); p = p * 2.03 + 17.0; a *= 0.5; }
    return s;
}
";

        private const string GroundCode = @"
shader_type spatial;
uniform sampler2D ground_map : filter_linear, repeat_disable;
uniform vec2 map_origin = vec2(0.0, 0.0);
uniform vec2 map_size = vec2(92.0, 52.0);
uniform vec3 grass_a : source_color = vec3(0.11, 0.25, 0.08);
uniform vec3 grass_b : source_color = vec3(0.19, 0.36, 0.10);
uniform vec3 grass_c : source_color = vec3(0.30, 0.44, 0.13);
uniform vec3 dirt_a : source_color = vec3(0.24, 0.17, 0.15);
uniform vec3 dirt_b : source_color = vec3(0.34, 0.25, 0.21);
uniform vec3 stone_a : source_color = vec3(0.30, 0.28, 0.34);
uniform vec3 stone_b : source_color = vec3(0.47, 0.44, 0.48);
uniform vec3 rock : source_color = vec3(0.40, 0.38, 0.44);
uniform vec3 sand : source_color = vec3(0.78, 0.62, 0.42);
uniform vec3 beach_sand : source_color = vec3(0.88, 0.79, 0.60);
uniform vec3 forest_floor : source_color = vec3(0.09, 0.19, 0.07);
uniform float sea_level = -3.5;
// A generated island's biomes, a texel a tile: r beach, g forest, b rocky; the town's rect keeps its own ground.
uniform sampler2D biome_map : filter_linear, repeat_disable;
uniform bool has_biomes = false;
uniform vec2 biome_origin = vec2(0.0, 0.0);
uniform vec2 biome_size = vec2(1.0, 1.0);
uniform vec2 town_size = vec2(1.0, 1.0);
varying vec3 wp;
varying vec3 wn;
" + Noise + @"
// x: distance to the nearest stone's centre, y: that stone's own random number.
vec2 cobble(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    float best = 8.0, id = 0.0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 g = vec2(float(x), float(y));
            vec2 o = vec2(hash21(i + g), hash21(i + g + 31.7));
            vec2 d = g + 0.15 + 0.7 * o - f;
            float dist = dot(d, d);
            if (dist < best) { best = dist; id = hash21(i + g + 7.3); }
        }
    }
    return vec2(sqrt(best), id);
}
void vertex() {
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}
void fragment() {
    vec2 uv = (wp.xz - map_origin) / map_size;
    vec4 ma = texture(ground_map, uv);
    ma *= step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
    vec3 m = ma.rgb;
    float n = fbm(wp.xz * 0.7);
    vec3 grass = mix(grass_a, grass_b, fbm(wp.xz * 0.08 + 40.0));
    grass = mix(grass, grass_c, smoothstep(0.5, 0.8, fbm(wp.xz * 0.3 + 9.0)) * 0.6);
    // Blades: fine streaks, stretched a little one way so it reads as grass and not as sand.
    grass *= 0.72 + 0.34 * vnoise(wp.xz * 7.0) + 0.3 * vnoise(wp.xz * vec2(46.0, 19.0));
    vec3 lawn = mix(grass, grass_c, 0.3);
    vec3 col = mix(grass, lawn, smoothstep(0.35, 0.65, m.g + (n - 0.5) * 0.3));

    // The yard of the Post Office: flagstones with dark joints.
    vec2 flag = cobble(wp.xz * 1.7);
    float flag_top = 1.0 - smoothstep(0.40, 0.5, flag.x);
    float yard_mask = smoothstep(0.4, 0.6, m.b + (n - 0.5) * 0.25);
    vec3 paving = mix(stone_a, stone_b, flag.y) * 1.25 * mix(0.5, 1.0, flag_top);
    col = mix(col, paving, yard_mask);

    // The path: packed dirt with ragged edges, cobbles down its middle.
    float path = smoothstep(0.40, 0.56, m.r + (n - 0.5) * 0.4);
    vec3 dirt = mix(dirt_a, dirt_b, fbm(wp.xz * 1.3 + 3.0));
    col = mix(col, dirt, path);
    vec2 cb = cobble(wp.xz * 3.3);
    float core = smoothstep(0.62, 0.9, m.r + (fbm(wp.xz * 0.3 + 70.0) - 0.5) * 0.45);
    float stone = (1.0 - smoothstep(0.36, 0.44, cb.x)) * core * step(0.06, cb.y);
    // Rounded tops: each stone is lighter in its middle than at its rim.
    col = mix(col, mix(stone_a, stone_b, cb.y) * (1.15 - 0.9 * cb.x), stone);

    // Off the flat of the town: sand near the water, rock on anything steep. On the map, the
    // beach's tiles: fine ripples blown across it.
    float shore = smoothstep(0.35, 0.65, ma.a + (n - 0.5) * 0.35);
    float wild = 0.0;
    if (has_biomes) {
        vec4 bm = texture(biome_map, (wp.xz - biome_origin) / biome_size);
        wild = 1.0 - step(0.0, wp.x) * step(wp.x, town_size.x) * step(0.0, wp.z) * step(wp.z, town_size.y);
        col = mix(col, forest_floor * (0.8 + 0.4 * n), smoothstep(0.3, 0.7, bm.g + (n - 0.5) * 0.3) * 0.75 * wild);
        col = mix(col, rock * (0.8 + 0.4 * fbm(wp.xz * 0.4)), smoothstep(0.35, 0.75, bm.b + (n - 0.5) * 0.3) * 0.8 * wild);
        shore = max(shore, smoothstep(0.3, 0.7, bm.r + (n - 0.5) * 0.3) * wild);
    }
    float beach = max(1.0 - smoothstep(sea_level - 0.1, sea_level + 1.3, wp.y), shore) * (1.0 - path);
    float ripple = 0.94 + 0.06 * sin(wp.x * 5.0 + wp.z * 2.0 + vnoise(wp.xz * 1.5) * 4.0) * shore;
    col = mix(col, mix(sand, beach_sand, shore) * (0.9 + 0.2 * n) * ripple, beach);
    float steep = 1.0 - smoothstep(0.62, 0.80, wn.y + (n - 0.5) * 0.15);
    col = mix(col, rock * (0.75 + 0.5 * fbm(wp.xz * 0.5 + wp.y)), steep);

    ALBEDO = col;
    // Matte grass/dirt/sand/rock (0.94), satin worn cobbles & flagstones (0.52-0.68), damp glossy shore near sea level (0.28).
    float cobble_crown = 1.0 - smoothstep(0.0, 0.36, cb.x);
    float worn_stone = max(stone, yard_mask * flag_top * (1.0 - path));
    float stone_rough = mix(0.66, 0.52, stone * cobble_crown);
    float wet_shore = (1.0 - smoothstep(sea_level - 0.05, sea_level + 0.55, wp.y)) * beach;
    ROUGHNESS = mix(mix(0.94, stone_rough, worn_stone), 0.28, wet_shore);
    SPECULAR = mix(mix(0.22, 0.50, worn_stone), 0.50, wet_shore);
}
";

        private const string ClapboardCode = @"
shader_type spatial;
uniform vec3 colour : source_color = vec3(0.8, 0.3, 0.35);
uniform float board = 0.21;
varying vec3 op;
void vertex() { op = VERTEX; }
void fragment() {
    float f = fract(op.y / board + 0.5);
    // Each board overlaps the one below: a shadow line under its lip, then a gentle fall-off.
    float shade = mix(0.62, 1.0, smoothstep(0.0, 0.12, f)) * mix(1.0, 0.92, f);
    ALBEDO = colour * shade;
    ROUGHNESS = mix(0.92, 0.84, smoothstep(0.0, 0.2, f));
    SPECULAR = 0.30;
}
";

        private const string ShingleCode = @"
shader_type spatial;
uniform vec3 colour : source_color = vec3(0.2, 0.19, 0.27);
varying vec3 op;
float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}
void vertex() { op = VERTEX; }
void fragment() {
    vec2 p = vec2(op.z / 0.42, op.x / 0.30);
    float row = floor(p.y);
    p.x += mod(row, 2.0) * 0.5;
    vec2 f = fract(p);
    float edge = smoothstep(0.0, 0.07, f.x) * smoothstep(0.0, 0.14, f.y);
    float tint = hash21(vec2(floor(p.x), row));
    ALBEDO = colour * mix(0.55, 1.0, edge) * (0.82 + 0.36 * tint);
    ROUGHNESS = mix(0.88, 0.80, tint);
    SPECULAR = 0.35;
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

        private const string WaterCode = @"
shader_type spatial;
uniform vec3 deep : source_color = vec3(0.015, 0.065, 0.155);
uniform vec3 shallow : source_color = vec3(0.045, 0.175, 0.285);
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

        public static ShaderMaterial Ground(Texture2D groundMap, Vector2 origin, Vector2 size, float seaLevel = -3.5f)
        {
            var material = new ShaderMaterial { Shader = Get("ground", GroundCode) };
            // A Variant holding an object keeps a reference until C# finalises it, which at exit is
            // after the renderer has gone (Godot reports the texture as leaked); let it go here.
            using Variant map = groundMap;
            material.SetShaderParameter("ground_map", map);
            material.SetShaderParameter("map_origin", origin);
            material.SetShaderParameter("map_size", size);
            material.SetShaderParameter("sea_level", seaLevel);
            return material;
        }

        public static ShaderMaterial Clapboard(Color colour) => Coloured("clapboard", ClapboardCode, colour);

        public static ShaderMaterial Shingles(Color colour) => Coloured("shingles", ShingleCode, colour);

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

        public static ShaderMaterial Water() => new ShaderMaterial { Shader = Get("water", WaterCode) };

        public static ShaderMaterial Sky() => new ShaderMaterial { Shader = Get("sky", SkyCode) };

        private static ShaderMaterial Coloured(string name, string code, Color colour)
        {
            string key = $"{name}/{colour.ToHtml()}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            var material = new ShaderMaterial { Shader = Get(name, code) };
            material.SetShaderParameter("colour", colour);
            return Materials[key] = material;
        }
    }
}
