using System;
using System.Collections.Generic;
using Godot;
using static PerformativeMail.Client.Presentation.Sculpt;
using static PerformativeMail.Client.Presentation.Carve;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>The styles a carrier can be made in; the raider and the archer have them too, for comparing. <see cref="Today"/> is the game as it is.</summary>
    public enum ArtStyle { Today, Storybook, Carved, Inked }

    /// <summary>
    /// The same three people and four props in each look, for choosing one. The bodies are ordinary
    /// <see cref="CharacterModel"/>s, so they walk, strike, flash and fall like the current ones.
    /// </summary>
    public static class ArtStyles
    {
        /// <summary>The style a cosmetic of kind "style" picks (doc 10 §8).</summary>
        public static ArtStyle Of(Sim.Content.CosmeticDef style) => style.Id switch
        {
            "style_storybook" => ArtStyle.Storybook,
            "style_carved" => ArtStyle.Carved,
            "style_inked" => ArtStyle.Inked,
            _ => ArtStyle.Today,
        };

        /// <summary>The look the game's carriers of the default style, raiders and archers are drawn in ("-- --art=storybook|carved|inked").</summary>
        public static ArtStyle Current = ArtStyle.Today;

        public static readonly Color Skin = new Color("eab48f"), RaiderSkin = new Color("cf9670"), Hair = new Color("6b3f24"), Navy = new Color("2f3c63"),
            Leather = new Color("8a5230"), Boot = new Color("4a2f24"), Cream = new Color("f4e6c8"), Gold = new Color("eeb63c"), Red = new Color("9e2b2c"),
            Iron = new Color("8f98a6"), Fur = new Color("6d5140"), Wood = new Color("8f5d36"), Green = new Color("4c7040"), Ink = new Color("1d1a22"),
            Leaf = new Color("6fa044"), Roof = new Color("8c4a3a"), Plaster = new Color("f0dfbd"), Timber = new Color("6a4128"), Paper = new Color("cf9f63"), Glass = new Color("ffdf94");

        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
        private static Shader? _painted, _toon, _outline;

        public static Material Mat(ArtStyle style, Color colour, float shine = 0f)
        {
            string key = $"{style}{colour.ToHtml()}{shine:0.##}";
            if (Materials.TryGetValue(key, out var cached)) return cached;
            if (style == ArtStyle.Carved)
                return Materials[key] = new StandardMaterial3D { AlbedoColor = colour, VertexColorUseAsAlbedo = true, Roughness = 0.9f - shine * 0.5f, Metallic = shine * 0.35f, MetallicSpecular = 0.3f };
            var material = new ShaderMaterial { Shader = style == ArtStyle.Storybook ? _painted ??= new Shader { Code = PaintedCode } : _toon ??= new Shader { Code = ToonCode } };
            material.SetShaderParameter("colour", colour);
            material.SetShaderParameter("shine", shine);
            if (style == ArtStyle.Inked)
            {
                var outline = new ShaderMaterial { Shader = _outline ??= new Shader { Code = OutlineCode } };
                outline.SetShaderParameter("ink", colour.Darkened(0.82f));
                material.NextPass = outline;
            }
            return Materials[key] = material;
        }

        /// <summary>Soft hand-painted cloth: warm where it faces the sky, cool underneath, a faint brush grain.</summary>
        private const string PaintedCode = @"shader_type spatial;
uniform vec3 colour : source_color; uniform float shine = 0.0; varying vec3 at;
float h(vec3 p){ return fract(sin(dot(p, vec3(127.1,311.7,74.7)))*43758.5); }
float n(vec3 p){ vec3 i=floor(p), f=fract(p); f=f*f*(3.0-2.0*f);
 return mix(mix(mix(h(i),h(i+vec3(1,0,0)),f.x),mix(h(i+vec3(0,1,0)),h(i+vec3(1,1,0)),f.x),f.y),
 mix(mix(h(i+vec3(0,0,1)),h(i+vec3(1,0,1)),f.x),mix(h(i+vec3(0,1,1)),h(i+vec3(1,1,1)),f.x),f.y),f.z); }
void vertex(){ at = VERTEX; }
void fragment(){ float up=(INV_VIEW_MATRIX*vec4(NORMAL,0.0)).y*0.5+0.5;
 float grain = n(at*vec3(26.0,9.0,26.0))*0.6+n(at*5.0)*0.4;
 ALBEDO = colour*mix(vec3(0.72,0.68,0.80),vec3(1.08,1.05,1.0),smoothstep(0.0,0.85,up))*(0.93+0.14*grain);
 ROUGHNESS = 0.88-shine*0.5; METALLIC = shine*0.35; SPECULAR = 0.35; RIM = 0.3; RIM_TINT = 0.7; }";

        /// <summary>Flat paint in two tones with a hard edge between light and shade.</summary>
        private const string ToonCode = @"shader_type spatial;
uniform vec3 colour : source_color; uniform float shine = 0.0;
void fragment(){ ALBEDO = colour; ROUGHNESS = 1.0; SPECULAR = 0.0; }
void light(){ float l = dot(NORMAL, LIGHT);
 float lit = smoothstep(0.02,0.07,l)*smoothstep(0.3,0.42,ATTENUATION);
 DIFFUSE_LIGHT += LIGHT_COLOR/PI*(lit*0.78+0.10);
 float s = pow(max(dot(NORMAL,normalize(LIGHT+VIEW)),0.0),60.0);
 SPECULAR_LIGHT += LIGHT_COLOR/PI*smoothstep(0.4,0.5,s)*lit*shine*0.5; }";

        /// <summary>The ink line: the shape again, a little bigger, seen from inside.</summary>
        private const string OutlineCode = @"shader_type spatial; render_mode unshaded, cull_front, shadows_disabled;
uniform vec3 ink : source_color;
void vertex(){ float far = length((MODELVIEW_MATRIX*vec4(VERTEX,1.0)).xyz); VERTEX += NORMAL*clamp(far*0.0024,0.004,0.03); }
void fragment(){ ALBEDO = ink; }";

        /// <summary>The body for <paramref name="id"/> in the current look; null when the current look has none.</summary>
        public static CharacterModel? Body(string id, Color colour, Color? cap = null) => Body(Current, id, colour, cap);

        public static CharacterModel? Body(ArtStyle style, string id, Color colour, Color? cap = null)
        {
            if (style == ArtStyle.Today || id != "carrier" && id != "raider" && id != "archer") return null;
            return style == ArtStyle.Carved ? CarvedBody(id, colour, cap ?? colour.Darkened(0.35f)) : SculptedBody(style, id, colour, cap ?? colour.Darkened(0.35f));
        }

        // ------------------------------------------------------------------ sculpted (storybook, inked)

        private static CharacterModel SculptedBody(ArtStyle style, string id, Color colour, Color capColour)
        {
            bool toon = style == ArtStyle.Inked, raider = id == "raider", archer = id == "archer";
            // Proportions: storybook is a stocky adult, inked is a big-headed figurine.
            float hip = toon ? 0.46f : 0.76f, sh = toon ? 0.86f : 1.27f, hr = toon ? 0.33f : 0.205f, hy = toon ? 1.27f : 1.57f, wide = (raider ? 1.22f : archer ? 0.92f : 1f) * (toon ? 0.95f : 1f);
            float arm = toon ? 0.4f : 0.6f, cell = 0.017f;
            float chest = 0.215f * wide, waist = 0.185f * wide * (raider ? 1.12f : 1f);
            string K(string part) => $"{style}/{id}/{part}";
            Material M(Color c, float shine = 0f) => Mat(style, c, shine);
            var m = new CharacterModel { Name = raider ? "Raider" : archer ? "Archer" : "Carrier", Height = 1.9f, LeanAt = hip, RaisedArm = raider ? 2.05f : archer ? 1.6f : 2.5f };
            void T(string part, Sdf f, Material mat, float fine = 1f) => m.Part(m.Trunk, Mesh(K(part), f, cell * fine), mat, Vector3.Zero);

            var skin = raider ? RaiderSkin : archer ? RaiderSkin : Skin;
            var tunic = raider ? Red : archer ? Green : colour;
            // ---- the torso and what lies over it
            Sdf body = Flat(Join(0.1f, Limb(V(0, hip + 0.1f, 0), V(0, sh - 0.12f, 0), waist, chest), Ell(V(0, sh - 0.05f, 0), V(chest * 1.32f, 0.1f, chest * 0.85f))), 0.86f);
            // Ink lines need a little more air between a body and what lies on it.
            float lift = toon ? 0.012f : 0f, hem = hip - (toon ? 0.05f : 0.08f), beltY = hip + (toon ? 0.09f : 0.16f);
            Sdf skirt = Flat(Drum(V(0, (hem + beltY) * 0.5f, 0), waist * 1.5f, waist * 1.03f, (beltY - hem) * 0.5f + 0.02f, 0.025f), 0.9f);
            Sdf dressed = Join(0.05f, body, skirt);
            T("tunic", dressed, M(tunic));
            T("trim", And(Grow(skirt, 0.015f + lift), Slab(V(0, hem + 0.03f, 0), Vector3.Up, 0.024f), 0.01f), M(raider ? Fur : archer ? Green.Darkened(0.35f) : Cream));
            T("belt", And(Grow(dressed, 0.016f + lift), Slab(V(0, beltY, 0), Vector3.Up, 0.034f), 0.012f), M(Leather));
            float front = -(Radius(dressed, beltY) + 0.018f + lift);
            T("buckle", Cut(Box(V(0, beltY, front), V(0.05f, 0.044f, 0.014f), 0.012f), Box(V(0, beltY, front - 0.01f), V(0.026f, 0.02f, 0.03f), 0.005f)), M(raider ? Iron : Gold, 0.8f));

            // ---- head: skull, cheeks, nose and ears in one piece
            Sdf skull = Join(0.06f, Ell(V(0, hy, 0), V(hr * 0.96f, hr, hr * 0.94f)), Ell(V(0, hy - hr * 0.5f, -hr * 0.12f), V(hr * 0.74f, hr * 0.55f, hr * 0.72f)));
            float faceZ = -hr * 0.92f, noseR = hr * (raider ? 0.25f : 0.19f);
            Sdf head = Join(0.025f, skull, Mirror(Ell(V(hr * 0.98f, hy - hr * 0.08f, 0.01f), V(hr * 0.13f, hr * 0.24f, hr * 0.17f))),
                Ell(V(0, hy - hr * 0.2f, faceZ - noseR * 0.35f), V(noseR, noseR * 0.92f, noseR)));
            head = Join(0.03f, head, Limb(V(0, sh - 0.05f, 0), V(0, hy - hr * 0.6f, 0), hr * 0.42f, hr * 0.42f));
            T("head", head, M(skin));
            float eyeX = hr * 0.36f, eyeY = hy + hr * 0.06f, eyeZ = -Radius(p => skull(new Vector3(p.X + eyeX, p.Y, p.Z)), eyeY);
            var eyeR = toon ? V(hr * 0.17f, hr * 0.27f, 0.02f) : V(hr * 0.125f, hr * 0.17f, 0.014f);
            T("eyes", Mirror(Ell(V(eyeX, eyeY, eyeZ), eyeR)), M(Ink, 0.4f), 0.5f);
            T("glint", Mirror(Ball(V(eyeX - eyeR.X * 0.3f, eyeY + eyeR.Y * 0.4f, eyeZ - eyeR.Z * 0.75f), eyeR.X * 0.33f)), MeshKit.Glow(Colors.White, 0.6f), 0.25f);
            var hair = raider ? new Color("a4522a") : Hair;
            float tilt = raider ? 20f : -8f;
            T("brows", Mirror(Turn(Limb(V(eyeX - hr * 0.16f, eyeY + hr * 0.3f, eyeZ - 0.004f), V(eyeX + hr * 0.18f, eyeY + hr * 0.3f, eyeZ + hr * 0.1f), hr * 0.055f, hr * 0.04f), V(eyeX, eyeY + hr * 0.3f, eyeZ), V(0, 0, tilt))), M(hair), 0.5f);

            if (id == "carrier")
            {
                T("hair", And(Grow(skull, hr * 0.09f), Join(0.02f, Under(V(0, hy, hr * 0.1f), V(0, 0.2f, -1f)), Under(V(0, hy + hr * 0.42f, 0), V(0, -1f, 0))), 0.03f), M(hair));
                T("moustache", Mirror(Limb(V(hr * 0.07f, hy - hr * 0.4f, faceZ - 0.012f), V(hr * 0.42f, hy - hr * 0.47f, faceZ + hr * 0.14f), hr * 0.11f, hr * 0.03f)), M(hair));
                // The postal cap: a band, a full crown that leans back, a glossy peak and a brass horn badge.
                float cy = hy + hr * 0.5f;
                T("cap", Join(0.03f, Drum(V(0, cy + hr * 0.12f, 0.0f), hr * 0.98f, hr * 1.02f, hr * 0.2f, 0.02f), Turn(Ell(V(0, cy + hr * 0.5f, 0.01f), V(hr * 1.24f, hr * 0.34f, hr * 1.2f)), V(0, cy + hr * 0.4f, 0), V(9f, 0, 0))), M(capColour));
                T("capband", Drum(V(0, cy + hr * 0.05f, 0), hr * 1.02f, hr * 1.03f, hr * 0.09f, 0.008f), M(Cream));
                T("peak", And(Turn(Ell(V(0, cy - hr * 0.02f, -hr * 0.72f), V(hr * 0.9f, hr * 0.09f, hr * 0.74f)), V(0, cy, -hr * 0.7f), V(-13f, 0, 0)), Under(V(0, 0, -hr * 0.45f), V(0, 0, 1f)), 0.01f), M(Ink, 0.5f));
                T("badge", Ell(V(0, cy + hr * 0.34f, -hr * 1.1f), V(hr * 0.19f, hr * 0.19f, 0.02f)), M(Gold, 0.9f));
                // A short shoulder cape, like an old town messenger's, fastened at the throat.
                Sdf cape = And(Grow(Join(0.07f, body, Mirror(Ball(V(chest * 1.18f, sh - 0.03f, 0), 0.085f))), 0.022f + lift), Under(V(0, sh - 0.12f, 0), V(0, -1f, -0.18f)), 0.015f);
                T("cape", cape, M(Navy));
                T("collar", Flat(Drum(V(0, sh + 0.045f, 0), hr * 0.62f, hr * 0.54f, 0.032f, 0.018f), 0.95f), M(Cream));
                T("clasp", Ball(V(0, sh - 0.005f, -(Radius(cape, sh - 0.005f) + 0.004f)), 0.024f), M(Gold, 0.9f), 0.6f);
                // The satchel on its strap.
                float sx = -(waist * 1.35f + 0.075f), sy = hip + 0.0f, sc = toon ? 0.8f : 1f;
                T("strap", And(Cut(Grow(dressed, 0.02f + lift), Under(V(0, hip + 0.02f, 0), Vector3.Up)), Slab(V(-waist * 0.2f, (sh + hip) * 0.5f + 0.02f, 0), V(0.78f, -0.62f, 0), 0.027f), 0.01f), M(Leather.Darkened(0.2f)));
                T("bag", Box(V(sx, sy, 0), V(0.062f, 0.125f * sc, 0.165f * sc), 0.035f), M(Leather));
                T("flap", And(Box(V(sx, sy + 0.02f, 0), V(0.074f, 0.118f * sc, 0.173f * sc), 0.035f), Under(V(sx, sy + 0.0f, 0), V(0, -1f, 0)), 0.02f), M(Leather.Darkened(0.2f)));
                T("bagpin", Ball(V(sx - 0.072f, sy + 0.005f, 0), 0.021f), M(Gold, 0.9f), 0.6f);
                T("letters", Join(0f, Turn(Box(V(sx, sy + 0.15f * sc, -0.045f), V(0.008f, 0.06f, 0.075f), 0.006f), V(sx, sy, 0), V(9f, 0, 0)), Turn(Box(V(sx + 0.026f, sy + 0.16f * sc, 0.04f), V(0.008f, 0.06f, 0.07f), 0.006f), V(sx, sy, 0), V(-7f, 0, 0))), M(Cream));
            }
            else if (raider)
            {
                T("beard", Lumpy(Join(0.05f, Ell(V(0, hy - hr * 0.72f, -hr * 0.55f), V(hr * 0.8f, hr * 0.5f, hr * 0.5f)), Limb(V(0, hy - hr * 0.9f, -hr * 0.8f), V(0, hy - hr * 1.65f, -hr * 0.95f), hr * 0.4f, hr * 0.1f), Mirror(Ell(V(hr * 0.72f, hy - hr * 0.35f, -hr * 0.3f), V(hr * 0.22f, hr * 0.42f, hr * 0.35f)))), 0.02f, 16f), M(hair));
                T("moustache", Mirror(Limb(V(hr * 0.1f, hy - hr * 0.46f, faceZ - 0.03f), V(hr * 0.6f, hy - hr * 0.72f, faceZ + hr * 0.1f), hr * 0.16f, hr * 0.04f)), M(hair.Lightened(0.1f)));
                Sdf dome = And(Grow(Ell(V(0, hy + hr * 0.1f, 0), V(hr, hr * 1.1f, hr)), hr * 0.13f), Under(V(0, hy + hr * 0.32f, 0), V(0, -1f, 0)), 0.01f);
                T("helmet", dome, M(Iron, 0.8f));
                T("rim", Join(0.02f, Drum(V(0, hy + hr * 0.38f, 0), hr * 1.16f, hr * 1.14f, hr * 0.1f, 0.012f), Box(V(0, hy + hr * 0.1f, faceZ - 0.035f), V(hr * 0.09f, hr * 0.36f, 0.016f), 0.012f)), M(Iron.Darkened(0.35f), 0.8f));
                T("studs", Studs(hy + hr * 0.38f, hr * 1.16f, 8, 0.017f), M(Gold, 0.9f), 0.5f);
                T("horns", Mirror(Join(0.02f, Limb(V(hr * 1.02f, hy + hr * 0.6f, 0), V(hr * 1.5f, hy + hr * 0.8f, 0), hr * 0.2f, hr * 0.16f), Limb(V(hr * 1.5f, hy + hr * 0.8f, 0), V(hr * 1.68f, hy + hr * 1.4f, -0.01f), hr * 0.16f, hr * 0.03f))), M(Cream));
                T("fur", Lumpy(And(Grow(Join(0.08f, body, Mirror(Ball(V(chest * 1.25f, sh - 0.02f, 0), 0.1f))), 0.045f), Under(V(0, sh - 0.11f, 0), V(0, -1f, -0.1f)), 0.05f), 0.07f, 13f), M(Fur));
                T("sash", And(Grow(dressed, 0.022f + lift), Slab(V(0, (sh + hip) * 0.5f, 0), V(0.7f, 0.7f, 0), 0.036f), 0.012f), M(Leather));
            }
            else
            {
                // Hood, cloak and quiver.
                Sdf outer = Join(0.05f, Grow(Ell(V(0, hy + hr * 0.04f, 0.015f), V(hr, hr * 1.08f, hr * 1.02f)), hr * 0.2f), Limb(V(0, hy + hr * 0.8f, hr * 0.5f), V(0, hy + hr * 0.72f, hr * 1.7f), hr * 0.42f, hr * 0.05f));
                Sdf hood = Cut(outer, Ell(V(0, hy - hr * 0.06f, -hr * 0.95f), V(hr * 0.8f, hr * 0.98f, hr * 0.95f)), 0.03f);
                Sdf mantle = And(Grow(Join(0.07f, body, Mirror(Ball(V(chest * 1.2f, sh - 0.03f, 0), 0.085f))), 0.022f + lift), Under(V(0, sh - 0.14f, 0), V(0, -1f, -0.2f)), 0.015f);
                T("hood", Join(0.04f, hood, mantle), M(Green.Darkened(0.18f)));
                T("scarf", Ell(V(0, hy - hr * 0.86f, -hr * 0.12f), V(hr * 1.02f, hr * 0.56f, hr * 0.98f)), M(Red));
                float backZ = Radius(dressed, sh - 0.2f);
                T("cloak", Lumpy(Box(V(0, (sh + hem) * 0.5f, backZ + 0.05f), V(chest * 1.15f, (sh - hem) * 0.5f, 0.022f), 0.02f), 0.03f, 7f), M(Green.Darkened(0.18f)));
                var qa = V(-0.04f, hip + 0.16f, backZ + 0.11f);
                var qb = V(chest * 0.95f, sh + 0.1f, backZ + 0.1f);
                T("quiver", And(Limb(qa, qb, 0.058f, 0.072f), Under(qb, qb - qa), 0.01f), M(Leather));
                var dir = (qb - qa).Normalized();
                T("shafts", Join(0f, Limb(qb, qb + dir * 0.14f + V(0.02f, 0, 0), 0.008f, 0.008f), Limb(qb, qb + dir * 0.12f + V(-0.035f, 0.02f, 0.02f), 0.012f, 0.012f)), M(Wood), 0.4f);
                T("fletching", Join(0f, Ell(qb + dir * 0.15f + V(0.02f, 0, 0), V(0.03f, 0.045f, 0.014f)), Ell(qb + dir * 0.13f + V(-0.035f, 0.02f, 0.02f), V(0.03f, 0.045f, 0.014f)), Ell(qb + dir * 0.1f + V(0.0f, 0.02f, -0.03f), V(0.014f, 0.045f, 0.03f))), M(Cream), 0.4f);
            }

            // ---- legs: trousers into boots with a turned cuff
            float lx = toon ? 0.115f : 0.115f * wide, lr = (toon ? 0.098f : 0.092f) * (raider ? 1.12f : 1f), foot = toon ? 0.16f : 0.15f;
            Node3D Leg(string name, float x)
            {
                var pivot = m.Pivot(name, new Vector3(x, hip + 0.02f, 0f), onTrunk: false);
                float ground = -hip - 0.02f, cuff = ground + (toon ? 0.2f : 0.34f);
                void L(string part, Sdf f, Material mat) => m.Part(pivot, Mesh(K(part), f, cell), mat, Vector3.Zero);
                L("trousers", Limb(V(0, 0.0f, 0), V(0, cuff, 0), lr * 1.12f, lr), M(raider ? new Color("4a3830") : archer ? new Color("6b5236") : Navy));
                L("boot", Join(0.05f, Limb(V(0, cuff - 0.02f, 0), V(0, ground + 0.09f, 0.005f), lr * 1.02f, lr * 0.86f), And(Ell(V(0, ground + 0.055f, -0.055f), V(lr * 1.02f, 0.085f, foot)), Under(V(0, ground + 0.02f, 0), Vector3.Down), 0.01f)), M(Boot));
                L("cuff", Drum(V(0, cuff, 0), lr * 1.1f, lr * 1.24f, 0.032f, 0.018f), M(raider ? Fur : Leather));
                L("sole", And(Grow(Ell(V(0, ground + 0.05f, -0.055f), V(lr * 1.02f, 0.085f, foot)), 0.014f), Slab(V(0, ground + 0.015f, 0), Vector3.Up, 0.016f), 0.005f), M(Ink));
                return pivot;
            }
            var legL = Leg("LegL", -lx);
            var legR = Leg("LegR", lx);

            // ---- arms: sleeve, cuff and a mitten hand with a thumb
            float ar = (toon ? 0.078f : 0.07f) * (raider ? 1.25f : 1f), handR = toon ? 0.088f : 0.072f * (raider ? 1.12f : 1f);
            Node3D Arm(string name, float side)
            {
                var pivot = m.Pivot(name, new Vector3(side * (chest * 1.2f + ar * 0.55f), sh - 0.04f, 0f));
                void A(string part, Sdf f, Material mat) => m.Part(pivot, Mesh(K($"{part}{side}"), f, cell), mat, Vector3.Zero);
                var elbow = V(side * 0.05f, -arm * 0.48f, 0.012f);
                var wrist = V(side * 0.035f, -arm * 0.84f, -0.02f);
                var grip = V(side * 0.03f, -arm, -0.025f);
                A("arm", Join(0.03f, Limb(V(0, 0, 0), elbow, ar * 1.15f, ar), Limb(elbow, wrist, ar, ar * 0.82f)), raider ? M(skin) : M(tunic));
                if (raider) A("bracer", And(Grow(Limb(elbow, wrist, ar, ar * 0.82f), 0.014f), Slab((elbow + wrist) * 0.5f + V(0, -0.02f, 0), wrist - elbow, arm * 0.13f), 0.012f), M(Leather));
                else A("sleeve", Drum(wrist + V(0, 0.015f, 0), ar * 1.12f, ar * 1.06f, 0.034f, 0.016f), M(archer ? Leather : Cream));
                A("hand", Join(0.03f, Ell(grip, V(handR * 0.82f, handR, handR * 0.92f)), Limb(grip + V(-side * handR * 0.3f, handR * 0.35f, -handR * 0.5f), grip + V(-side * handR * 0.75f, -handR * 0.1f, -handR * 0.95f), handR * 0.34f, handR * 0.3f)), M(archer ? Leather.Darkened(0.15f) : skin));
                return pivot;
            }
            var armL = Arm("ArmL", -1f);
            var armR = Arm("ArmR", 1f);
            var hand = new Node3D { Name = "Hand", Position = V(0.03f, -arm, -0.025f) };
            armR.AddChild(hand);
            m.SetLimbs(armL, armR, legL, legR, hand);

            if (raider)
            {
                Sdf club = Join(0.05f, Limb(V(0, -0.12f, 0), V(0, 0.5f, 0), 0.028f, 0.05f), Limb(V(0, 0.45f, 0), V(0, 0.66f, 0), 0.075f, 0.095f));
                var turn = new Vector3(-72f, 0f, 0f);
                m.Part(hand, Mesh(K("club"), club, cell), M(Wood), Vector3.Zero, turn);
                m.Part(hand, Mesh(K("clubband"), Join(0f, Drum(V(0, 0.46f, 0), 0.085f, 0.09f, 0.022f, 0.008f), Drum(V(0, 0.66f, 0), 0.105f, 0.105f, 0.022f, 0.008f)), cell), M(Iron, 0.8f), Vector3.Zero, turn);
                m.Part(hand, Mesh(K("clubspikes"), Spikes(0.56f, 0.08f, 5), cell * 0.7f), M(Iron, 0.8f), Vector3.Zero, turn);
            }
            else if (archer)
            {
                var stave = new List<Sdf>();
                Vector3 On(float t) => V(0, t * 0.6f, -0.1f + 0.24f * t * t + (Mathf.Abs(t) > 0.8f ? -0.5f * (Mathf.Abs(t) - 0.8f) : 0f));
                for (int i = -5; i < 5; i++) stave.Add(Limb(On(i / 5f), On((i + 1) / 5f), 0.024f - 0.0022f * Mathf.Abs(i), 0.024f - 0.0022f * Mathf.Abs(i + 1)));
                m.Part(hand, Mesh(K("bow"), Join(0.01f, stave.ToArray()), 0.012f), M(Wood), Vector3.Zero);
                m.Part(hand, Mesh(K("bowgrip"), Limb(V(0, -0.07f, -0.098f), V(0, 0.07f, -0.098f), 0.031f, 0.031f), 0.012f), M(Red), Vector3.Zero);
                m.Part(hand, MeshKit.Cylinder(0.005f, 0.005f, 1.2f, 5), MeshKit.Mat(Cream), On(1f) * V(0, 0, 1f));
            }
            return m;
        }

        /// <summary>How far in front of the middle line a shape's surface lies at height <paramref name="y"/>.</summary>
        private static float Radius(Sdf f, float y)
        {
            float lo = 0f, hi = 1.2f;
            for (int i = 0; i < 24; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (f(new Vector3(0f, y, -mid)) < 0f) lo = mid; else hi = mid;
            }
            return lo;
        }

        private static Sdf Studs(float y, float r, int count, float size) => p =>
        {
            float a = Mathf.Atan2(p.X, p.Z), s = Mathf.Tau / count;
            a = (Mathf.Round(a / s - 0.5f) + 0.5f) * s;
            return (p - new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r)).Length() - size;
        };

        private static Sdf Spikes(float y, float r, int count)
        {
            var spikes = new Sdf[count];
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.Tau / count;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                spikes[i] = Limb(V(0, y, 0) + d * r, V(0, y, 0) + d * (r + 0.075f), 0.024f, 0.005f);
            }
            return Join(0f, spikes);
        }

        // ------------------------------------------------------------------ carved (low poly)

        private static CharacterModel CarvedBody(string id, Color colour, Color capColour)
        {
            bool raider = id == "raider", archer = id == "archer";
            float w = raider ? 1.2f : archer ? 0.92f : 1f;
            var m = new CharacterModel { Name = raider ? "Raider" : archer ? "Archer" : "Carrier", Height = 1.95f, LeanAt = 0.76f, RaisedArm = raider ? 2.05f : archer ? 1.6f : 2.5f };
            Material M(Color c, float shine = 0f) => Mat(ArtStyle.Carved, c, shine);
            string K(string part) => $"carved/{id}/{part}";
            MeshInstance3D T(string part, int sides, Color c, float shine, Vector3 at, Vector3 turn, params (float, float, float, float, float)[] rings) => m.Part(m.Trunk, Loft(K(part), sides, rings), M(c, shine), at, turn);
            var o = Vector3.Zero;
            var skin = raider || archer ? RaiderSkin : Skin;
            var tunic = raider ? Red : archer ? Green : colour;
            var hair = raider ? new Color("a4522a") : Hair;
            // Torso: a long tunic, nipped at the belt, broad at the shoulder.
            T("tunic", 8, tunic, 0, o, o, R(0.7f, 0.28f * w, 0.225f * w), R(0.92f, 0.2f * w, 0.155f * w), R(1.22f, 0.27f * w, 0.185f * w), R(1.38f, 0.24f * w, 0.155f * w), R(1.45f, 0.11f, 0.1f));
            T("trim", 8, raider ? Fur : archer ? Green.Darkened(0.35f) : Cream, 0, o, o, R(0.68f, 0.295f * w, 0.24f * w), R(0.74f, 0.282f * w, 0.225f * w));
            T("belt", 8, Leather, 0, o, o, R(0.89f, 0.218f * w, 0.172f * w), R(0.97f, 0.222f * w, 0.172f * w));
            m.Part(m.Trunk, Block(V(0.1f, 0.095f, 0.03f), 0.012f), M(raider ? Iron : Gold, 0.8f), V(0, 0.93f, -0.178f * w));
            // Head: a tapered block with a jaw, a wedge of a nose.
            T("neck", 6, skin, 0, o, o, R(1.42f, 0.075f, 0.075f), R(1.52f, 0.075f, 0.075f));
            T("head", 8, skin, 0, o, o, R(1.47f, 0.09f, 0.1f, 0, -0.03f), R(1.54f, 0.155f, 0.165f, 0, -0.015f), R(1.68f, 0.185f, 0.185f), R(1.8f, 0.17f, 0.175f), R(1.86f, 0.1f, 0.11f));
            T("nose", 4, skin.Darkened(0.06f), 0, o, o, R(1.585f, 0.032f, 0.045f, 0, -0.19f), R(1.61f, 0.036f, 0.05f, 0, -0.195f), R(1.69f, 0.016f, 0.02f, 0, -0.175f));
            for (int s = -1; s <= 1; s += 2)
            {
                m.Part(m.Trunk, Block(V(0.036f, 0.058f, 0.02f), 0.006f), M(Ink), V(s * 0.07f, 1.695f, -0.18f));
                m.Part(m.Trunk, Block(V(0.075f, 0.022f, 0.028f), 0.006f), M(hair), V(s * 0.073f, 1.748f, -0.183f), V(0, 0, s * (raider ? 18f : -7f)));
                m.Part(m.Trunk, Loft(K("ear"), 4, R(1.62f, 0.014f, 0.026f), R(1.71f, 0.022f, 0.036f)), M(skin), V(s * 0.19f, 0, 0.01f));
            }

            if (id == "carrier")
            {
                T("hair", 8, hair, 0, o, o, R(1.56f, 0.155f, 0.12f, 0, 0.075f), R(1.68f, 0.192f, 0.14f, 0, 0.068f), R(1.8f, 0.188f, 0.17f, 0, 0.03f));
                for (int s = -1; s <= 1; s += 2) m.Part(m.Trunk, Loft(K("moustache"), 4, R(-0.055f, 0.007f, 0.014f), R(0f, 0.026f, 0.028f), R(0.05f, 0.014f, 0.018f)), M(hair), V(s * 0.048f, 1.565f, -0.182f), V(0, 0, s * 62f));
                T("capband", 8, Cream, 0, o, o, R(1.775f, 0.19f, 0.195f), R(1.815f, 0.194f, 0.198f));
                T("cap", 8, capColour, 0, o, o, R(1.81f, 0.196f, 0.2f), R(1.86f, 0.198f, 0.202f), R(1.925f, 0.25f, 0.25f, 0, 0.012f), R(1.965f, 0.2f, 0.2f, 0, 0.022f));
                m.Part(m.Trunk, Loft(K("peak"), 8, R(-0.012f, 0.17f, 0.12f), R(0.012f, 0.165f, 0.115f)), M(Ink, 0.5f), V(0, 1.775f, -0.21f), V(-14f, 0, 0));
                T("badge", 6, Gold, 0.8f, V(0, 1.862f, -0.215f), V(90f, 0, 0), R(-0.012f, 0.032f, 0.032f), R(0.012f, 0.026f, 0.026f));
                T("cape", 8, Navy, 0, o, o, R(1.2f, 0.35f, 0.235f), R(1.33f, 0.325f, 0.2f), R(1.43f, 0.2f, 0.145f), R(1.47f, 0.12f, 0.12f));
                T("collar", 8, Cream, 0, o, o, R(1.445f, 0.128f, 0.13f), R(1.505f, 0.112f, 0.114f));
                m.Part(m.Trunk, Block(V(0.05f, 0.05f, 0.03f), 0.012f), M(Gold, 0.8f), V(0, 1.4f, -0.175f), V(0, 0, 45f));
                m.Part(m.Trunk, Block(V(0.46f, 0.052f, 0.02f), 0.006f), M(Leather.Darkened(0.2f)), V(-0.02f, 1.07f, -0.195f), V(-6f, 0, 42f));
                m.Part(m.Trunk, Block(V(0.13f, 0.25f, 0.33f), 0.025f), M(Leather), V(-0.325f, 0.79f, 0));
                m.Part(m.Trunk, Block(V(0.15f, 0.14f, 0.345f), 0.025f), M(Leather.Darkened(0.2f)), V(-0.325f, 0.87f, 0));
                m.Part(m.Trunk, Block(V(0.03f, 0.045f, 0.045f), 0.01f), M(Gold, 0.8f), V(-0.402f, 0.82f, 0));
                m.Part(m.Trunk, Block(V(0.014f, 0.13f, 0.16f), 0.003f), M(Cream), V(-0.34f, 0.96f, -0.05f), V(9f, 0, 0));
                m.Part(m.Trunk, Block(V(0.014f, 0.13f, 0.15f), 0.003f), M(Cream), V(-0.31f, 0.965f, 0.05f), V(-7f, 0, 0));
            }
            else if (raider)
            {
                T("beard", 6, hair, 0, o, o, R(1.28f, 0.02f, 0.02f, 0, -0.2f), R(1.42f, 0.1f, 0.075f, 0, -0.16f), R(1.55f, 0.165f, 0.13f, 0, -0.08f), R(1.65f, 0.19f, 0.09f, 0, -0.045f));
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Part(m.Trunk, Loft(K("moustache"), 4, R(-0.075f, 0.008f, 0.014f), R(0f, 0.036f, 0.034f), R(0.06f, 0.016f, 0.02f)), M(hair.Lightened(0.1f)), V(s * 0.06f, 1.55f, -0.215f), V(0, 0, s * 50f));
                    m.Part(m.Trunk, Loft(K("horn1"), 6, R(0, 0.052f, 0.052f), R(0.13f, 0.042f, 0.042f)), M(Cream), V(s * 0.18f, 1.84f, 0), V(0, 0, s * -62f));
                    m.Part(m.Trunk, Loft(K("horn2"), 6, R(0, 0.042f, 0.042f), R(0.19f, 0.004f, 0.004f)), M(Cream), V(s * 0.29f, 1.895f, 0), V(0, 0, s * -12f));
                    m.Part(m.Trunk, Loft(K("fur"), 7, R(-0.1f, 0.11f, 0.13f), R(-0.01f, 0.165f, 0.19f), R(0.07f, 0.11f, 0.13f)), M(Fur), V(s * 0.29f, 1.36f, 0), V(0, s * 20f, s * -14f));
                }
                T("collar", 8, Fur.Darkened(0.15f), 0, o, o, R(1.3f, 0.25f, 0.23f), R(1.4f, 0.26f, 0.22f), R(1.47f, 0.13f, 0.13f));
                T("helmet", 8, Iron, 0.8f, o, o, R(1.77f, 0.205f, 0.21f), R(1.87f, 0.19f, 0.195f), R(1.95f, 0.115f, 0.12f), R(2.0f, 0.015f, 0.015f));
                T("rim", 8, Iron.Darkened(0.35f), 0.8f, o, o, R(1.75f, 0.22f, 0.225f), R(1.8f, 0.22f, 0.225f));
                m.Part(m.Trunk, Block(V(0.042f, 0.17f, 0.03f), 0.008f), M(Iron.Darkened(0.35f), 0.8f), V(0, 1.69f, -0.232f));
                m.Part(m.Trunk, Block(V(0.6f, 0.07f, 0.02f), 0.006f), M(Leather), V(0, 1.12f, -0.228f), V(-5f, 0, -42f));
            }
            else
            {
                var hood = Green.Darkened(0.18f);
                // The hood: a shell of panels round the face, a point falling back.
                T("hoodback", 8, hood, 0, o, o, R(1.45f, 0.17f, 0.12f, 0, 0.09f), R(1.68f, 0.225f, 0.14f, 0, 0.09f), R(1.85f, 0.2f, 0.15f, 0, 0.07f), R(1.95f, 0.07f, 0.09f, 0, 0.06f));
                m.Part(m.Trunk, Block(V(0.4f, 0.1f, 0.34f), 0.045f), M(hood), V(0, 1.86f, -0.06f), V(10f, 0, 0));
                for (int s = -1; s <= 1; s += 2) m.Part(m.Trunk, Block(V(0.09f, 0.44f, 0.32f), 0.035f), M(hood), V(s * 0.19f, 1.67f, -0.05f), V(0, 0, s * 3f));
                T("point", 6, hood, 0, V(0, 1.86f, 0.14f), V(105f, 0, 0), R(0, 0.12f, 0.1f), R(0.2f, 0.05f, 0.045f), R(0.32f, 0.006f, 0.006f));
                T("mantle", 8, hood, 0, o, o, R(1.2f, 0.33f, 0.23f), R(1.33f, 0.305f, 0.195f), R(1.44f, 0.19f, 0.15f), R(1.5f, 0.15f, 0.15f));
                T("scarf", 8, Red, 0, o, o, R(1.46f, 0.12f, 0.13f, 0, -0.03f), R(1.54f, 0.168f, 0.178f, 0, -0.02f), R(1.62f, 0.178f, 0.186f, 0, -0.01f));
                T("cloak", 4, hood, 0, o, o, R(0.64f, 0.29f, 0.02f, 0, 0.3f), R(0.95f, 0.24f, 0.02f, 0, 0.22f), R(1.35f, 0.22f, 0.02f, 0, 0.2f));
                T("quiver", 6, Leather, 0, V(0.06f, 1.02f, 0.32f), V(0, 0, -24f), R(-0.24f, 0.055f, 0.055f), R(0.26f, 0.072f, 0.072f));
                for (int k = 0; k < 3; k++) m.Part(m.Trunk, Block(V(k == 1 ? 0.012f : 0.06f, 0.11f, k == 1 ? 0.06f : 0.012f), 0.004f), M(Cream), V(0.185f + k * 0.03f, 1.37f - k * 0.012f, 0.3f + k * 0.02f), V(0, 0, -24f));
            }

            Node3D Leg(string name, float x)
            {
                var pivot = m.Pivot(name, new Vector3(x, 0.76f, 0f), onTrunk: false);
                m.Part(pivot, Loft(K("trousers"), 6, R(-0.5f, 0.082f * w, 0.085f * w), R(0f, 0.105f * w, 0.11f * w)), M(raider ? new Color("4a3830") : archer ? new Color("6b5236") : Navy), o);
                m.Part(pivot, Loft(K("shaft"), 6, R(-0.7f, 0.08f, 0.085f), R(-0.42f, 0.095f * w, 0.1f * w)), M(Boot), o);
                m.Part(pivot, Loft(K("cuff"), 6, R(-0.44f, 0.108f * w, 0.113f * w), R(-0.38f, 0.115f * w, 0.12f * w)), M(raider ? Fur : Leather), o);
                m.Part(pivot, Loft(K("foot"), 6, R(-0.735f, 0.088f, 0.158f, 0, -0.05f), R(-0.69f, 0.086f, 0.152f, 0, -0.05f), R(-0.62f, 0.07f, 0.09f, 0, -0.012f)), M(Boot), o);
                m.Part(pivot, Loft(K("sole"), 6, R(-0.76f, 0.094f, 0.165f, 0, -0.05f), R(-0.733f, 0.094f, 0.165f, 0, -0.05f)), M(Ink), o);
                return pivot;
            }
            var legL = Leg("LegL", -0.13f * w);
            var legR = Leg("LegR", 0.13f * w);
            Node3D Arm(string name, float side)
            {
                var pivot = m.Pivot(name, new Vector3(side * 0.315f * w, 1.35f, 0f));
                pivot.AddChild(new Node3D());
                float a = raider ? 1.2f : 1f;
                m.Part(pivot, Loft(K("upper"), 6, R(-0.32f, 0.064f * a, 0.066f * a), R(0.0f, 0.083f * a, 0.085f * a), R(0.05f, 0.05f, 0.05f)), M(raider ? skin : tunic), o, V(0, 0, side * 7f));
                m.Part(pivot, Loft(K("lower"), 6, R(-0.24f, 0.056f * a, 0.058f * a), R(0f, 0.066f * a, 0.068f * a)), M(raider ? skin : tunic), V(side * 0.036f, -0.3f, 0), V(6f, 0, 0));
                m.Part(pivot, Loft(K("wrist"), 6, R(-0.045f, 0.076f * a, 0.078f * a), R(raider ? 0.1f : 0.03f, 0.078f * a, 0.08f * a)), M(raider || archer ? Leather : Cream), V(side * 0.036f, -0.48f, -0.018f), V(6f, 0, 0));
                m.Part(pivot, Loft(K("hand"), 6, R(-0.075f, 0.035f, 0.05f), R(-0.02f, 0.06f, 0.07f), R(0.07f, 0.05f, 0.055f)), M(archer ? Leather.Darkened(0.15f) : skin), V(side * 0.036f, -0.59f, -0.03f));
                m.Part(pivot, Block(V(0.036f, 0.075f, 0.04f), 0.01f), M(archer ? Leather.Darkened(0.15f) : skin), V(side * 0.0f, -0.575f, -0.085f), V(-25f, 0, side * 14f));
                return pivot;
            }
            var armL = Arm("ArmL", -1f);
            var armR = Arm("ArmR", 1f);
            var hand = new Node3D { Name = "Hand", Position = V(0.036f, -0.59f, -0.03f) };
            armR.AddChild(hand);
            m.SetLimbs(armL, armR, legL, legR, hand);
            if (raider)
            {
                var turn = V(-72f, 0, 0);
                m.Part(hand, Loft(K("club"), 6, R(-0.14f, 0.03f, 0.03f), R(0.38f, 0.045f, 0.045f), R(0.5f, 0.09f, 0.09f), R(0.7f, 0.1f, 0.1f), R(0.75f, 0.06f, 0.06f)), M(Wood), o, turn);
                m.Part(hand, Loft(K("band"), 6, R(0.5f, 0.1f, 0.1f), R(0.54f, 0.104f, 0.104f)), M(Iron, 0.8f), o, turn);
                m.Part(hand, Loft(K("band2"), 6, R(0.66f, 0.108f, 0.108f), R(0.7f, 0.108f, 0.108f)), M(Iron, 0.8f), o, turn);
            }
            else if (archer)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    m.Part(hand, Loft(K("limb1"), 4, R(0, 0.018f, 0.026f), R(0.34f, 0.015f, 0.02f)), M(Wood), V(0, 0, -0.1f), V(s > 0 ? 14f : 166f, 0, 0));
                    m.Part(hand, Loft(K("limb2"), 4, R(0, 0.015f, 0.02f), R(0.28f, 0.009f, 0.011f)), M(Wood), V(0, s * 0.325f, -0.018f), V(s > 0 ? 28f : 152f, 0, 0));
                }
                m.Part(hand, Loft(K("bowgrip"), 6, R(-0.075f, 0.028f, 0.034f), R(0.075f, 0.028f, 0.034f)), M(Red), V(0, 0, -0.098f));
                m.Part(hand, MeshKit.Cylinder(0.005f, 0.005f, 1.14f, 5), MeshKit.Mat(Cream), V(0, 0, 0.11f));
            }
            return m;
        }

        // ------------------------------------------------------------------ props

        /// <summary>"mailbox", "parcels", "tree" or "cottage", standing on the ground and facing −Z.</summary>
        public static Node3D Prop(ArtStyle style, string id, Color colour)
        {
            var root = new Node3D { Name = id };
            bool carved = style == ArtStyle.Carved, toon = style == ArtStyle.Inked;
            void P(Mesh mesh, Color c, Vector3 at = default, Vector3 turn = default, float shine = 0f) => root.AddChild(MeshKit.Instance(mesh, Mat(style, c, shine), at, turn));
            // A plank or block in the hand of the style: planed, softly worn, or plump.
            void B(Vector3 size, Color c, Vector3 at, Vector3 turn = default, float shine = 0f)
            {
                float least = Mathf.Min(size.X, Mathf.Min(size.Y, size.Z));
                P(carved ? Block(size, least * 0.12f) : MeshKit.RoundedBox(size, least * (toon ? 0.42f : 0.3f), 4), c, at, turn, shine);
            }
            switch (id)
            {
                case "mailbox":
                    B(V(0.12f, 1.02f, 0.12f), Wood, V(0, 0.5f, 0));
                    B(V(0.34f, 0.07f, 0.5f), Wood.Darkened(0.12f), V(0, 1.02f, 0));
                    B(V(0.07f, 0.36f, 0.07f), Wood.Darkened(0.12f), V(0, 0.86f, -0.13f), V(-42f, 0, 0));
                    if (carved)
                    {
                        // An arched box: a half-octagon drawn along its length.
                        P(Loft("carved/box", 8, R(-0.32f, 0.2f, 0.2f), R(0.32f, 0.2f, 0.2f)), colour, V(0, 1.25f, 0), V(90f, 0, 0), 0.2f);
                        P(Loft("carved/lid", 8, R(-0.02f, 0.212f, 0.212f), R(0.02f, 0.212f, 0.212f)), colour.Darkened(0.28f), V(0, 1.25f, -0.32f), V(90f, 0, 0), 0.2f);
                        P(Loft("carved/lid", 8, R(-0.02f, 0.212f, 0.212f), R(0.02f, 0.212f, 0.212f)), colour.Darkened(0.28f), V(0, 1.25f, 0.32f), V(90f, 0, 0), 0.2f);
                    }
                    else
                    {
                        Sdf arch(float r, float half) => Join(0f, And(p => Mathf.Sqrt(p.X * p.X + (p.Y - 1.26f) * (p.Y - 1.26f)) - r, Slab(Vector3.Zero, V(0, 0, 1), half), 0.025f), Box(V(0, 1.16f, 0), V(r, 0.1f, half), 0.02f));
                        P(Mesh($"{style}/box", arch(0.185f, 0.33f), 0.018f), colour, shine: 0.3f);
                        P(Mesh($"{style}/lid", Join(0f, p => arch(0.2f, 0.025f)(p + V(0, 0, 0.325f)), p => arch(0.2f, 0.025f)(p - V(0, 0, 0.325f))), 0.014f), colour.Darkened(0.28f), shine: 0.3f);
                    }
                    B(V(0.07f, 0.045f, 0.04f), Gold, V(0, 1.36f, -0.36f), shine: 0.8f);
                    B(V(0.2f, 0.13f, 0.016f), Cream, V(0, 1.23f, -0.353f));
                    B(V(0.03f, 0.3f, 0.045f), Red, V(-0.21f, 1.4f, -0.02f));
                    B(V(0.034f, 0.11f, 0.17f), Red, V(-0.21f, 1.51f, -0.085f));
                    break;
                case "parcels":
                    Parcel(V(0.62f, 0.42f, 0.5f), V(0, 0.21f, 0), 6f, Paper, Red);
                    Parcel(V(0.42f, 0.3f, 0.36f), V(0.03f, 0.57f, 0.02f), -14f, Paper.Lightened(0.14f), colour);
                    Parcel(V(0.34f, 0.26f, 0.3f), V(-0.52f, 0.13f, -0.12f), 24f, Paper.Darkened(0.14f), Cream);
                    break;
                    void Parcel(Vector3 size, Vector3 at, float yaw, Color paper, Color ribbon)
                    {
                        var turn = V(0, yaw, 0);
                        var basis = Basis.FromEuler(turn * (Mathf.Pi / 180f));
                        P(carved ? Block(size, 0.02f) : MeshKit.RoundedBox(size, toon ? 0.06f : 0.035f, 4), paper, at, turn);
                        float grow = 0.016f;
                        P(carved ? Block(V(size.X + grow, size.Y + grow, 0.05f), 0.012f) : MeshKit.RoundedBox(V(size.X + grow, size.Y + grow, 0.05f), 0.02f), ribbon, at, turn);
                        P(carved ? Block(V(0.05f, size.Y + grow, size.Z + grow), 0.012f) : MeshKit.RoundedBox(V(0.05f, size.Y + grow, size.Z + grow), 0.02f), ribbon, at, turn);
                        B(V(0.13f, 0.09f, 0.014f), Cream, at + basis * V(size.X * 0.27f, size.Y * 0.12f, -size.Z * 0.5f - 0.004f), turn);
                        var seal = at + basis * V(0, 0, -size.Z * 0.5f - 0.014f);
                        if (carved) P(Loft("carved/seal", 6, R(-0.012f, 0.045f, 0.045f), R(0.012f, 0.038f, 0.038f)), Red.Lightened(0.08f), seal, V(90f, yaw, 0));
                        else P(Mesh($"{style}/seal", Lumpy(Ell(Vector3.Zero, V(0.05f, 0.05f, 0.02f)), 0.012f, 30f), 0.009f), Red.Lightened(0.08f), seal, turn, 0.4f);
                    }
                case "tree":
                    if (carved)
                    {
                        P(Loft("carved/trunk", 7, R(0, 0.3f, 0.3f), R(0.18f, 0.19f, 0.19f), R(1.3f, 0.14f, 0.14f, 0.05f), R(2.1f, 0.09f, 0.09f)), Timber.Lightened(0.08f));
                        Crown("a", V(0, 2.45f, 0), 1.0f, Leaf);
                        Crown("b", V(0.55f, 2.0f, -0.25f), 0.62f, Leaf.Darkened(0.1f));
                        Crown("c", V(-0.6f, 2.15f, 0.1f), 0.66f, Leaf.Lightened(0.06f));
                        Crown("d", V(0.1f, 3.1f, 0.05f), 0.62f, Leaf.Lightened(0.12f));
                    }
                    else
                    {
                        P(Mesh($"{style}/trunk", Join(0.12f, Limb(V(0, 0.1f, 0), V(0.05f, 1.3f, 0), 0.19f, 0.13f), Limb(V(0.05f, 1.2f, 0), V(0.4f, 1.9f, -0.1f), 0.1f, 0.06f), Limb(V(0.05f, 1.2f, 0), V(-0.35f, 2.0f, 0.05f), 0.11f, 0.06f),
                            Limb(V(0, 0.12f, 0), V(0.32f, 0f, -0.16f), 0.12f, 0.05f), Limb(V(0, 0.12f, 0), V(-0.3f, 0f, -0.2f), 0.12f, 0.05f), Limb(V(0, 0.12f, 0), V(0.02f, 0f, 0.33f), 0.12f, 0.05f)), 0.035f), Timber.Lightened(0.08f));
                        Sdf low = Join(0.12f, Ell(V(0, 2.3f, 0), V(0.95f, 0.7f, 0.9f)), Ell(V(0.68f, 2.05f, -0.2f), V(0.58f, 0.48f, 0.55f)), Ell(V(-0.7f, 2.12f, 0.05f), V(0.6f, 0.5f, 0.58f)), Ell(V(-0.1f, 1.98f, -0.6f), V(0.55f, 0.42f, 0.48f)));
                        Sdf high = Join(0.1f, Ell(V(0.05f, 2.85f, 0), V(0.72f, 0.55f, 0.7f)), Ell(V(0.42f, 2.62f, -0.36f), V(0.46f, 0.38f, 0.42f)), Ell(V(-0.42f, 2.7f, -0.3f), V(0.44f, 0.38f, 0.42f)));
                        float lump = toon ? 0.05f : 0.2f;
                        P(Mesh($"{style}/low", Lumpy(low, lump, 4.5f), 0.045f), Leaf.Darkened(0.1f));
                        P(Mesh($"{style}/high", Lumpy(high, lump, 4.5f), 0.045f), Leaf.Lightened(0.06f));
                    }
                    break;
                    void Crown(string name, Vector3 at, float r, Color c) => P(Loft($"carved/crown{name}", 7, R(-0.72f * r, 0.42f * r, 0.42f * r), R(-0.3f * r, 0.95f * r, 0.95f * r), R(0.25f * r, 0.88f * r, 0.85f * r), R(0.68f * r, 0.45f * r, 0.45f * r)), c, at, V(6f, r * 77f, -5f));
                case "cottage":
                    Cottage();
                    break;
            }
            return root;

            // A half-timbered cottage: the town's house with an older frame.
            void Cottage()
            {
                const float w = 3.4f, h = 2.1f, d = 3.0f;
                float rise = 1.75f, front = -d * 0.5f;
                B(V(w + 0.14f, 0.36f, d + 0.14f), Iron.Darkened(0.12f), V(0, 0.18f, 0));
                P(carved ? Block(V(w, h, d), 0.03f) : MeshKit.RoundedBox(V(w, h, d), toon ? 0.1f : 0.06f, 4), Plaster, V(0, 0.3f + h * 0.5f, 0));
                P(Loft($"{style}/gable", 4, R(0, w * 0.5f, d * 0.5f), R(rise, 0.02f, d * 0.5f)), Plaster, V(0, 0.3f + h, 0));
                float top = 0.3f + h, post = 0.17f;
                foreach (float x in new[] { -w * 0.5f + 0.04f, w * 0.5f - 0.04f }) B(V(post, h + 0.1f, post), Timber, V(x, 0.3f + h * 0.5f, front));
                B(V(w + 0.16f, post, post), Timber, V(0, top, front));
                B(V(post * 0.8f, h - 0.4f, 0.12f), Timber, V(-0.62f, 0.4f + h * 0.5f, front));
                B(V(post * 0.8f, h - 0.4f, 0.12f), Timber, V(0.12f, 0.4f + h * 0.5f, front));
                B(V(post * 0.8f, 1.5f, 0.12f), Timber, V(0, top + 0.72f, front));
                B(V(post * 0.7f, 1.1f, 0.1f), Timber, V(-0.52f, top + 0.42f, front), V(0, 0, -44f));
                B(V(post * 0.7f, 1.1f, 0.1f), Timber, V(0.52f, top + 0.42f, front), V(0, 0, 44f));
                // The door on the right as you face it, a lit window on the left.
                B(V(0.86f, 1.62f, 0.1f), Timber.Darkened(0.2f), V(-1.13f, 1.1f, front - 0.01f));
                B(V(0.7f, 1.5f, 0.12f), colour, V(-1.13f, 1.08f, front - 0.03f));
                for (int k = -1; k <= 1; k += 2) B(V(0.6f, 0.055f, 0.03f), Ink, V(-1.13f, 1.08f + k * 0.42f, front - 0.095f));
                B(V(0.055f, 0.055f, 0.08f), Gold, V(-1.38f, 1.08f, front - 0.11f), shine: 0.9f);
                B(V(0.3f, 0.12f, 0.03f), Gold, V(-1.13f, 1.22f, front - 0.1f), shine: 0.8f);
                B(V(1.08f, 0.98f, 0.1f), Timber, V(0.9f, 1.45f, front - 0.01f));
                root.AddChild(MeshKit.Instance(MeshKit.Box(V(0.9f, 0.8f, 0.1f)), MeshKit.Glow(Glass, 0.9f), V(0.9f, 1.45f, front - 0.02f)));
                B(V(0.05f, 0.82f, 0.05f), Timber, V(0.9f, 1.45f, front - 0.08f));
                B(V(0.92f, 0.05f, 0.05f), Timber, V(0.9f, 1.45f, front - 0.08f));
                for (int k = -1; k <= 1; k += 2) B(V(0.3f, 0.98f, 0.06f), colour, V(0.9f + k * 0.7f, 1.45f, front - 0.07f));
                B(V(1.1f, 0.2f, 0.24f), Wood, V(0.9f, 0.9f, front - 0.15f));
                for (int k = 0; k < 5; k++)
                {
                    var at = V(0.5f + k * 0.2f, 1.06f, front - 0.17f);
                    var bloom = k % 2 == 0 ? Red.Lightened(0.15f) : Gold;
                    if (carved) P(Loft("carved/bloom", 6, R(-0.08f, 0.05f, 0.05f), R(0f, 0.1f, 0.1f), R(0.08f, 0.04f, 0.04f)), bloom, at, V(0, k * 31f, 0));
                    else P(MeshKit.Sphere(0.095f, 16), bloom, at);
                }
                // The roof: courses of thatch-thick shingle on each slope, a ridge and a chimney.
                float slope = Mathf.Sqrt(w * w * 0.25f + rise * rise) + 0.42f, angle = Mathf.RadToDeg(Mathf.Atan2(rise, w * 0.5f));
                const int courses = 6;
                for (int s = -1; s <= 1; s += 2)
                    for (int k = 0; k < courses; k++)
                    {
                        float t = (k + 0.5f) / courses * slope;
                        var at = V(s * t * Mathf.Cos(Mathf.DegToRad(angle)), top + rise + 0.1f - t * Mathf.Sin(Mathf.DegToRad(angle)), 0);
                        B(V(slope / courses + 0.1f, 0.15f, d + 0.62f + (k % 2) * 0.05f), k % 2 == 0 ? Roof : Roof.Darkened(0.09f), at, V(0, 0, s * -(angle - 5f)));
                    }
                B(V(0.3f, 0.2f, d + 0.76f), Roof.Darkened(0.25f), V(0, top + rise + 0.14f, 0));
                B(V(0.56f, 1.7f, 0.56f), Iron.Darkened(0.12f), V(1.0f, top + 1.3f, 0.55f));
                B(V(0.7f, 0.16f, 0.7f), Iron.Darkened(0.3f), V(1.0f, top + 2.12f, 0.55f));
            }
        }
    }
}
