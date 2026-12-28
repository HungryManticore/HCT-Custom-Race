using System;
using System.Collections.Generic;
using com.aquiris.retroracers.model.item.game.race;
using UnityEngine;

namespace HCTCustomRace
{
    /// <summary>
    /// Draws a track's outline into a texture from the same data the game's track-selection cards
    /// use (Race.MinimapPoints, MinimapRotation, FinishLinePercentage): a white ribbon with a dark
    /// drop shadow and a chequered finish line.
    /// </summary>
    internal static class TrackMapRenderer
    {
        private const int Width = 720;
        private const int Height = 480;
        private const int Margin = 36;
        private const float LineRadius = 7f;
        private const float ShadowRadius = 9f;
        private static readonly Vector2 ShadowOffset = new Vector2(7f, -8f);

        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        public static Texture2D Get(Race race)
        {
            if (race == null || race.MinimapPoints == null || race.MinimapPoints.Count < 2)
            {
                return null;
            }
            Texture2D tex;
            if (Cache.TryGetValue(race.ItemId, out tex) && tex != null)
            {
                return tex;
            }
            try
            {
                tex = Render(race);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not draw the map of " + race.ItemId + ": " + e.Message);
                tex = null;
            }
            Cache[race.ItemId] = tex;
            return tex;
        }

        private static Texture2D Render(Race race)
        {
            // Rotate the points as the game does, then fit them into the texture.
            Quaternion rot = Quaternion.Euler(0f, 0f, (float)race.MinimapRotation);
            List<Vector2> pts = new List<Vector2>(race.MinimapPoints.Count);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            foreach (Vector3 p in race.MinimapPoints)
            {
                Vector3 r = rot * new Vector3(p.x, p.y, 0f);
                Vector2 v = new Vector2(r.x, r.y);
                pts.Add(v);
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            Vector2 size = max - min;
            float scale = Mathf.Min((Width - 2 * Margin) / Mathf.Max(size.x, 0.0001f),
                                    (Height - 2 * Margin) / Mathf.Max(size.y, 0.0001f));
            Vector2 offset = new Vector2((Width - size.x * scale) / 2f, (Height - size.y * scale) / 2f);
            for (int i = 0; i < pts.Count; i++)
            {
                pts[i] = (pts[i] - min) * scale + offset;
            }

            float[] shadow = new float[Width * Height];
            float[] line = new float[Width * Height];
            List<Vector2> shadowPts = new List<Vector2>(pts.Count);
            foreach (Vector2 p in pts)
            {
                shadowPts.Add(p + ShadowOffset);
            }
            StrokePolyline(shadow, shadowPts, ShadowRadius);
            StrokePolyline(line, pts, LineRadius);

            // Finish line: a short chequered bar across the track at FinishLinePercentage of its length.
            float[] chequer = new float[Width * Height];
            bool[] chequerDark = new bool[Width * Height];
            DrawFinishLine(chequer, chequerDark, pts, Mathf.Repeat((float)race.FinishLinePercentage, 1f));

            Color32[] pixels = new Color32[Width * Height];
            for (int i = 0; i < pixels.Length; i++)
            {
                float sa = shadow[i] * 0.55f;
                float la = line[i];
                // Shadow (dark navy) under a white line.
                float r = 0.03f, g = 0.06f, b = 0.09f;
                float a = sa;
                // composite line over shadow
                float outA = la + a * (1f - la);
                if (outA > 0f)
                {
                    float lr = 1f, lg = 1f, lb = 1f;
                    if (chequer[i] > 0f)
                    {
                        float c = chequerDark[i] ? 0.12f : 1f;
                        lr = Mathf.Lerp(lr, c, chequer[i]);
                        lg = Mathf.Lerp(lg, c, chequer[i]);
                        lb = Mathf.Lerp(lb, c, chequer[i]);
                    }
                    r = (lr * la + r * a * (1f - la)) / outA;
                    g = (lg * la + g * a * (1f - la)) / outA;
                    b = (lb * la + b * a * (1f - la)) / outA;
                }
                pixels[i] = new Color32((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f), (byte)(Mathf.Clamp01(outA) * 255f));
            }

            Texture2D tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Antialiased round-capped stroke: coverage = distance to the nearest segment.</summary>
        private static void StrokePolyline(float[] buf, List<Vector2> pts, float radius)
        {
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % pts.Count]; // closed loop
                if (i == pts.Count - 1 && (a - b).sqrMagnitude > 40f * 40f)
                {
                    break; // not a loop (point-to-point track)
                }
                StrokeSegment(buf, a, b, radius);
            }
        }

        private static void StrokeSegment(float[] buf, Vector2 a, Vector2 b, float radius)
        {
            float reach = radius + 1f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - reach));
            int x1 = Mathf.Min(Width - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + reach));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - reach));
            int y1 = Mathf.Min(Height - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + reach));
            Vector2 ab = b - a;
            float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                    float d = (p - (a + ab * t)).magnitude;
                    float cov = Mathf.Clamp01(radius + 0.5f - d);
                    int idx = y * Width + x;
                    if (cov > buf[idx])
                    {
                        buf[idx] = cov;
                    }
                }
            }
        }

        private static void DrawFinishLine(float[] cov, bool[] dark, List<Vector2> pts, float fraction)
        {
            // Find the point at `fraction` of the path length.
            float total = 0f;
            for (int i = 1; i < pts.Count; i++) { total += (pts[i] - pts[i - 1]).magnitude; }
            if (total <= 0f) { return; }
            float target = fraction * total, acc = 0f;
            Vector2 pos = pts[0], dir = (pts[1] - pts[0]).normalized;
            for (int i = 1; i < pts.Count; i++)
            {
                float seg = (pts[i] - pts[i - 1]).magnitude;
                if (acc + seg >= target && seg > 0f)
                {
                    float t = (target - acc) / seg;
                    pos = Vector2.Lerp(pts[i - 1], pts[i], t);
                    dir = (pts[i] - pts[i - 1]) / seg;
                    break;
                }
                acc += seg;
            }
            Vector2 normal = new Vector2(-dir.y, dir.x);
            // A 2 x 4 chequer, 4 px squares, laid across the ribbon.
            const float cell = 3.6f;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    Vector2 d = new Vector2(x + 0.5f, y + 0.5f) - pos;
                    float u = Vector2.Dot(d, dir);      // along the track
                    float v = Vector2.Dot(d, normal);   // across the track
                    if (Mathf.Abs(u) > cell || Mathf.Abs(v) > LineRadius + 0.5f)
                    {
                        continue;
                    }
                    int idx = y * Width + x;
                    int cu = Mathf.FloorToInt((u + cell) / cell);
                    int cv = Mathf.FloorToInt((v + LineRadius + 0.5f) / cell);
                    cov[idx] = 1f;
                    dark[idx] = ((cu + cv) & 1) == 0;
                }
            }
        }
    }
}
