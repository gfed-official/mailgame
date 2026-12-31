using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>Distance to a surface: negative inside. Shapes are combined as functions, then meshed once.</summary>
    public delegate float Sdf(Vector3 p);

    /// <summary>
    /// Clay for the sculpted art styles: rounded shapes that melt into each other instead of poking
    /// through each other, turned into one clean mesh per material (<see cref="Mesh"/>).
    /// </summary>
    public static class Sculpt
    {
        private static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        public static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public static Sdf Ball(Vector3 c, float r) => p => (p - c).Length() - r;

        public static Sdf Ell(Vector3 c, Vector3 r) => p =>
        {
            var q = p - c;
            float k0 = (q / r).Length(), k1 = (q / (r * r)).Length();
            return k1 < 1e-5f ? -Mathf.Min(r.X, Mathf.Min(r.Y, r.Z)) : k0 * (k0 - 1f) / k1;
        };

        /// <summary>A limb from <paramref name="a"/> to <paramref name="b"/>, rounded at both ends.</summary>
        public static Sdf Limb(Vector3 a, Vector3 b, float ra, float rb)
        {
            var ab = b - a;
            float inv = 1f / Mathf.Max(1e-6f, ab.LengthSquared());
            return p =>
            {
                float t = Mathf.Clamp((p - a).Dot(ab) * inv, 0f, 1f);
                return (p - a - ab * t).Length() - Mathf.Lerp(ra, rb, t);
            };
        }

        public static Sdf Box(Vector3 c, Vector3 half, float round) => p =>
        {
            var q = (p - c).Abs() - half + Vector3.One * round;
            return q.Max(Vector3.Zero).Length() + Mathf.Min(Mathf.Max(q.X, Mathf.Max(q.Y, q.Z)), 0f) - round;
        };

        /// <summary>An upright drum or cone frustum.</summary>
        public static Sdf Drum(Vector3 c, float bottom, float top, float half, float round) => p =>
        {
            var q = p - c;
            float r = Mathf.Lerp(bottom, top, Mathf.Clamp(q.Y / (2f * half) + 0.5f, 0f, 1f));
            float dx = Mathf.Sqrt(q.X * q.X + q.Z * q.Z) - r + round, dy = Mathf.Abs(q.Y) - half + round;
            float ox = Mathf.Max(dx, 0f), oy = Mathf.Max(dy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(dx, dy), 0f) - round;
        };

        /// <summary>Melts shapes together; <paramref name="k"/> is how wide the melt is, in metres.</summary>
        public static Sdf Join(float k, params Sdf[] parts) => p =>
        {
            float d = parts[0](p);
            for (int i = 1; i < parts.Length; i++) d = Min(d, parts[i](p), k);
            return d;
        };

        public static Sdf Cut(Sdf a, Sdf b, float k = 0.01f) => p => -Min(-a(p), b(p), k);
        public static Sdf And(Sdf a, Sdf b, float k = 0.01f) => p => -Min(-a(p), -b(p), k);
        /// <summary>The same shape grown by <paramref name="r"/>: cloth over a body.</summary>
        public static Sdf Grow(Sdf a, float r) => p => a(p) - r;
        /// <summary>The slab |n·(p − c)| &lt; half: a belt or a strap when met with a grown body.</summary>
        public static Sdf Slab(Vector3 c, Vector3 normal, float half)
        {
            var n = normal.Normalized();
            return p => Mathf.Abs(n.Dot(p - c)) - half;
        }
        /// <summary>Everything on the far side of a plane from <paramref name="normal"/>.</summary>
        public static Sdf Under(Vector3 c, Vector3 normal)
        {
            var n = normal.Normalized();
            return p => n.Dot(p - c);
        }
        /// <summary>Squashes a shape front to back.</summary>
        public static Sdf Flat(Sdf a, float z) => p => a(new Vector3(p.X, p.Y, p.Z / z)) * Mathf.Min(1f, z);
        public static Sdf Turn(Sdf a, Vector3 about, Vector3 degrees)
        {
            var inv = Basis.FromEuler(degrees * (Mathf.Pi / 180f)).Inverse();
            return p => a(inv * (p - about) + about);
        }
        public static Sdf Lumpy(Sdf a, float depth, float frequency) => p => a(p) - depth * (MeshKit.Noise3(p * frequency + Vector3.One * 40f) - 0.5f);
        public static Sdf Mirror(Sdf a) => p => a(new Vector3(Mathf.Abs(p.X), p.Y, p.Z));

        private static float Min(float a, float b, float k)
        {
            if (k <= 0f) return Mathf.Min(a, b);
            float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
            return Mathf.Min(a, b) - h * h * k * 0.25f;
        }

        /// <summary>
        /// The surface as a mesh with vertices about <paramref name="cell"/> metres apart (surface
        /// nets, each vertex then pulled onto the true surface, normals from the shape itself).
        /// </summary>
        public static Mesh Mesh(string key, Sdf f, float cell)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            // Where the shape is, from a coarse scan.
            const float step = 0.1f, reach = 2.6f;
            // People and props stand on the ground, so the scan reaches further up than down.
            var origin = new Vector3(-reach, -1.2f, -reach);
            Vector3 lo = Vector3.One * 9f, hi = Vector3.One * -9f;
            int n = Mathf.CeilToInt(reach * 2f / step);
            var los = new Vector3[n + 1];
            var his = new Vector3[n + 1];
            Parallel.For(0, n + 1, i =>
            {
                Vector3 l = Vector3.One * 9f, h = Vector3.One * -9f;
                for (int j = 0; j <= n; j++)
                    for (int k = 0; k <= n; k++)
                    {
                        var p = new Vector3(i, j, k) * step + origin;
                        if (f(p) > step) continue;
                        l = l.Min(p);
                        h = h.Max(p);
                    }
                los[i] = l;
                his[i] = h;
            });
            for (int i = 0; i <= n; i++) { lo = lo.Min(los[i]); hi = hi.Max(his[i]); }
            lo -= Vector3.One * step;
            hi += Vector3.One * step;

            int nx = Mathf.CeilToInt((hi.X - lo.X) / cell) + 1, ny = Mathf.CeilToInt((hi.Y - lo.Y) / cell) + 1, nz = Mathf.CeilToInt((hi.Z - lo.Z) / cell) + 1;
            var d = new float[nx * ny * nz];
            int At(int x, int y, int z) => x + nx * (y + ny * z);
            Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++) d[At(x, y, z)] = f(lo + new Vector3(x, y, z) * cell);
            });

            var b = new MeshBuilder();
            var index = new int[d.Length];
            // Each layer's corners are found on its own thread and joined in order, so a mesh always comes out the same.
            var layers = new List<(int At, Vector3 P, Vector3 N)>[nz];
            float e = cell * 0.35f;
            Vector3 Gradient(Vector3 p) => new Vector3(
                f(p + new Vector3(e, 0, 0)) - f(p - new Vector3(e, 0, 0)),
                f(p + new Vector3(0, e, 0)) - f(p - new Vector3(0, e, 0)),
                f(p + new Vector3(0, 0, e)) - f(p - new Vector3(0, 0, e))) / (2f * e);
            Parallel.For(0, nz - 1, z =>
            {
                var layer = layers[z] = new List<(int, Vector3, Vector3)>();
                var corner = new float[8];
                for (int y = 0; y + 1 < ny; y++)
                    for (int x = 0; x + 1 < nx; x++)
                    {
                        int inside = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            corner[c] = d[At(x + (c & 1), y + (c >> 1 & 1), z + (c >> 2))];
                            if (corner[c] < 0f) inside++;
                        }
                        if (inside == 0 || inside == 8) continue;
                        var sum = Vector3.Zero;
                        int count = 0;
                        for (int c = 0; c < 8; c++)
                            for (int axis = 0; axis < 3; axis++)
                            {
                                if ((c >> axis & 1) != 0) continue;
                                int o = c | 1 << axis;
                                if (corner[c] < 0f == corner[o] < 0f) continue;
                                var from = new Vector3(c & 1, c >> 1 & 1, c >> 2);
                                from[axis] += corner[c] / (corner[c] - corner[o]);
                                sum += from;
                                count++;
                            }
                        var p = lo + (new Vector3(x, y, z) + sum / count) * cell;
                        for (int k = 0; k < 2; k++)
                        {
                            var g = Gradient(p);
                            float l2 = g.LengthSquared();
                            if (l2 < 0.05f) break;
                            p -= (g * (f(p) / l2)).LimitLength(cell * 0.5f);
                        }
                        layer.Add((At(x, y, z), p, Gradient(p).Normalized()));
                    }
            });
            for (int z = 0; z + 1 < nz; z++)
                foreach (var (at, p, normal) in layers[z]) index[at] = b.Add(p, normal);
            for (int z = 1; z + 1 < nz; z++)
                for (int y = 1; y + 1 < ny; y++)
                    for (int x = 1; x + 1 < nx; x++)
                    {
                        bool a = d[At(x, y, z)] < 0f;
                        if (a != d[At(x + 1, y, z)] < 0f) b.Quad(index[At(x, y - 1, z - 1)], index[At(x, y, z - 1)], index[At(x, y, z)], index[At(x, y - 1, z)]);
                        if (a != d[At(x, y + 1, z)] < 0f) b.Quad(index[At(x - 1, y, z - 1)], index[At(x, y, z - 1)], index[At(x, y, z)], index[At(x - 1, y, z)]);
                        if (a != d[At(x, y, z + 1)] < 0f) b.Quad(index[At(x - 1, y - 1, z)], index[At(x, y - 1, z)], index[At(x, y, z)], index[At(x - 1, y, z)]);
                    }
            return Cache[key] = b.Build();
        }
    }

    /// <summary>Flat-faced shapes for the carved style: rings of corners joined into crisp planes.</summary>
    public static class Carve
    {
        private static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();

        /// <summary>One ring of a carved shape: its height, half-widths, and how far it is shifted.</summary>
        public static (float Y, float X, float Z, float Cx, float Cz) R(float y, float x, float z, float cx = 0f, float cz = 0f) => (y, x, z, cx, cz);

        /// <summary>Rings joined bottom to top, every face a single plane with its own slight shade.</summary>
        public static Mesh Loft(string key, int sides, params (float Y, float X, float Z, float Cx, float Cz)[] rings)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var st = new SurfaceTool();
            st.Begin(Godot.Mesh.PrimitiveType.Triangles);
            uint seed = 7;
            foreach (char ch in key) seed = seed * 31 + ch;
            // Four sides are drawn square to the front, others with a flat face forward.
            Vector3 P(int r, int s)
            {
                float a = (s + 0.5f) * Mathf.Tau / sides, k = 1f / Mathf.Cos(Mathf.Pi / sides);
                var ring = rings[r];
                return new Vector3(ring.Cx + Mathf.Sin(a) * ring.X * k, ring.Y, ring.Cz - Mathf.Cos(a) * ring.Z * k);
            }
            void Face(params Vector3[] c)
            {
                var n = (c[2] - c[0]).Cross(c[1] - c[0]);
                if (n.LengthSquared() < 1e-12f && c.Length > 3) n = (c[3] - c[0]).Cross(c[2] - c[0]);
                if (n.LengthSquared() < 1e-12f) return;
                n = n.Normalized();
                seed = seed * 1664525 + 1013904223;
                float shade = 0.93f + (seed >> 16 & 255) / 255f * 0.07f;
                for (int i = 1; i + 1 < c.Length; i++)
                    foreach (var v in new[] { c[0], c[i], c[i + 1] })
                    {
                        st.SetColor(new Color(shade, shade, shade));
                        st.SetNormal(n);
                        st.AddVertex(v);
                    }
            }
            for (int r = 0; r + 1 < rings.Length; r++)
                for (int s = 0; s < sides; s++) Face(P(r, s), P(r, s + 1), P(r + 1, s + 1), P(r + 1, s));
            var top = new Vector3[sides];
            var bottom = new Vector3[sides];
            for (int s = 0; s < sides; s++) { top[s] = P(rings.Length - 1, s); bottom[s] = P(0, sides - 1 - s); }
            Face(top);
            Face(bottom);
            return Cache[key] = st.Commit();
        }

        /// <summary>A block with its edges planed off.</summary>
        public static Mesh Block(Vector3 size, float bevel)
        {
            float x = size.X * 0.5f, y = size.Y * 0.5f, z = size.Z * 0.5f, b = bevel;
            return Loft($"block{size}/{bevel}", 4, R(-y, x - b, z - b), R(-y + b, x, z), R(y - b, x, z), R(y, x - b, z - b));
        }
    }
}
