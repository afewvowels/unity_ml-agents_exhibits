using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Painter's world: the 36 x 64 (9:16) canvas, the three brush shapes, the landscape generator and the
/// reward weights. Everything is in palette *slots* (0..7), never colours: a scene is a stack of shapes,
/// each painted with one slot, and the agent paints with slots too. Colours only arrive when the result is
/// drawn, so any palette can be swapped in afterwards (the web page's Recolor button).
/// Keep in step with sim/painter/painter_core.py (same rules; that one uses numpy's random numbers).
///
/// Coordinates: u across (0 left .. 1 right), v down (0 top .. 1 bottom). A pixel is painted when its
/// centre ((x + 0.5) / W, (y + 0.5) / H) is inside the shape. Pixel index = y * W + x, row 0 at the top.
/// </summary>
public static class PainterScenes
{
    public const int W = 36, H = 64, Pixels = W * H;
    public const int Slots = 8;
    public const int Unpainted = -1;
    public const double Aspect = (double)W / H; // a circle's height in v is its width in u times this

    // What the generator uses each slot for (the agent doesn't know or care)
    public const int Sky = 0, Glow = 1, Sun = 2, Peaks = 3, Hills = 4, Ground = 5, Leaves = 6, Dark = 7;

    public const int Rect = 0, Ellipse = 1, Triangle = 2, Shapes = 3;

    public struct Stroke
    {
        public int shape, slot;
        public double u0, v0, u1, v1;
        public Stroke(int shape, int slot, double u0, double v0, double u1, double v1)
        { this.shape = shape; this.slot = slot; this.u0 = u0; this.v0 = v0; this.u1 = u1; this.v1 = v1; }
    }

    /// <summary>Is the point (cu, cv) inside the stroke's shape? Triangles point up (apex at the top middle).</summary>
    public static bool Covers(in Stroke s, double cu, double cv)
    {
        if (s.shape == Rect) return cu >= s.u0 && cu < s.u1 && cv >= s.v0 && cv < s.v1;
        double mx = (s.u0 + s.u1) * 0.5, my = (s.v0 + s.v1) * 0.5;
        double rx = System.Math.Max(1e-6, (s.u1 - s.u0) * 0.5), ry = System.Math.Max(1e-6, (s.v1 - s.v0) * 0.5);
        if (s.shape == Ellipse)
        {
            double a = (cu - mx) / rx, b = (cv - my) / ry;
            return a * a + b * b <= 1.0;
        }
        double t = (cv - s.v0) / System.Math.Max(1e-6, s.v1 - s.v0); // 0 at the apex, 1 at the base
        return t >= 0 && t < 1 && System.Math.Abs(cu - mx) <= rx * t;
    }

    public static void Paint(int[] img, in Stroke s)
    {
        for (int y = 0; y < H; y++)
        {
            double cv = (y + 0.5) / H;
            for (int x = 0; x < W; x++)
                if (Covers(s, (x + 0.5) / W, cv)) img[y * W + x] = s.slot;
        }
    }

    /// <summary>The brush's grid: box edges snap to every 2 pixels (18 columns, 32 rows of cells).</summary>
    public const int GX = 18, GY = 32;

    /// <summary>
    /// 4 discrete picks to a box on the grid: two columns (0..17) and two rows (0..31), in any order. The box
    /// runs from the smaller pick's cell to the larger's, inclusive, so it's always at least one cell (2 x 2 px).
    /// Must match box_from_action() in painter_core.py.
    /// </summary>
    public static Stroke FromAction(int l, int r, int t, int b, int shape, int slot)
    {
        double u0 = System.Math.Min(l, r) / (double)GX, u1 = (System.Math.Max(l, r) + 1) / (double)GX;
        double v0 = System.Math.Min(t, b) / (double)GY, v1 = (System.Math.Max(t, b) + 1) / (double)GY;
        return new Stroke(shape, slot, u0, v0, u1, v1);
    }

    /// <summary>The grid picks nearest a stroke's box (for the autopilot): edges rounded to the nearest grid line.</summary>
    public static void ToAction(in Stroke s, int[] a)
    {
        int l = Mathf.Clamp((int)System.Math.Round(s.u0 * GX), 0, GX - 1);
        int r = Mathf.Clamp((int)System.Math.Round(s.u1 * GX) - 1, l, GX - 1);
        int t = Mathf.Clamp((int)System.Math.Round(s.v0 * GY), 0, GY - 1);
        int b = Mathf.Clamp((int)System.Math.Round(s.v1 * GY) - 1, t, GY - 1);
        a[0] = l; a[1] = r; a[2] = t; a[3] = b;
    }

    public const int MinBudget = 3, MaxBudget = 96;

    /// <summary>The lesson's typical strokes per painting. Must match budget() in painter_core.py.</summary>
    public static int Budget(float c) => Mathf.RoundToInt(8 + 40 * c);

    /// <summary>
    /// Training varies the budget so the brain copes with whatever a visitor's slider sets: 0.35x to 2x the
    /// lesson's typical budget, spread evenly in log space (as many short paintings as long ones).
    /// Must match sample_budget() in painter_core.py.
    /// </summary>
    public static int SampleBudget(float c, System.Random r)
    {
        double k = System.Math.Exp(U(r, System.Math.Log(0.35), System.Math.Log(2.0)));
        return Mathf.Clamp((int)System.Math.Round(Budget(c) * k), MinBudget, MaxBudget);
    }

    static double U(System.Random r, double a, double b) => a + (b - a) * r.NextDouble();

    /// <summary>
    /// A landscape as strokes, back to front. c (0..1, the curriculum's "complexity") adds layers:
    ///   0     sky and ground, maybe a sun
    ///   0.25  + horizon glow band, sun, a cloud or two
    ///   0.5   + far mountains
    ///   0.75  + rolling hills, maybe a lake
    ///   1     + trees and houses, more clouds
    /// </summary>
    public static void Make(float c, System.Random r, List<Stroke> s)
    {
        s.Clear();
        double hz = U(r, 0.5, 0.72); // horizon
        s.Add(new Stroke(Rect, Sky, 0, 0, 1, 1));
        if (c >= 0.2f)
            s.Add(new Stroke(Rect, Glow, 0, hz - U(r, 0.06, 0.16), 1, hz));
        double sunP = c < 0.2f ? 0.35 : 1.0;
        if (r.NextDouble() < sunP)
        {
            double rad = U(r, 0.07, 0.16);
            double cx = U(r, 0.15, 0.85), cy = U(r, 0.12, hz - 0.1);
            s.Add(new Stroke(Ellipse, Sun, cx - rad, cy - rad * Aspect, cx + rad, cy + rad * Aspect));
        }
        if (c >= 0.2f)
        {
            int clouds = r.Next(1, 2 + (int)(c * 3));
            for (int i = 0; i < clouds; i++)
            {
                double cw = U(r, 0.18, 0.4), ch = U(r, 0.025, 0.05);
                double cx = U(r, 0.0, 1.0), cy = U(r, 0.06, hz - 0.2);
                s.Add(new Stroke(Ellipse, Glow, cx - cw / 2, cy - ch / 2, cx + cw / 2, cy + ch / 2));
            }
        }
        if (c >= 0.45f)
        {
            int n = r.Next(1, 2 + (int)((c - 0.45f) * 5));
            for (int i = 0; i < n; i++)
            {
                double w = U(r, 0.35, 0.9), h = U(r, 0.1, 0.24), cx = U(r, 0.0, 1.0);
                s.Add(new Stroke(Triangle, Peaks, cx - w / 2, hz - h, cx + w / 2, hz + 0.002));
            }
        }
        if (c >= 0.7f)
        {
            int n = r.Next(1, 3);
            for (int i = 0; i < n; i++)
            {
                double w = U(r, 0.6, 1.4), h = U(r, 0.06, 0.12), cx = U(r, 0.0, 1.0);
                s.Add(new Stroke(Ellipse, Hills, cx - w / 2, hz - h, cx + w / 2, hz + h));
            }
        }
        s.Add(new Stroke(Rect, Ground, 0, hz, 1, 1));
        if (c >= 0.7f && r.NextDouble() < 0.6)
        {
            double lw = U(r, 0.4, 0.9), lh = U(r, 0.05, 0.1);
            double lx = U(r, 0.2, 0.8), ly = U(r, hz + 0.08, 0.9);
            s.Add(new Stroke(Ellipse, Glow, lx - lw / 2, ly - lh / 2, lx + lw / 2, ly + lh / 2));
        }
        if (c >= 0.9f)
        {
            int things = r.Next(2, 6);
            for (int i = 0; i < things; i++)
            {
                double b = U(r, hz + 0.04, 0.97); // further down = nearer = bigger
                double k = 0.6 + (b - hz) / (1 - hz) * 1.2;
                double x = U(r, 0.08, 0.92);
                if (r.NextDouble() < 0.3) // a house: wall + roof
                {
                    double w = 0.13 * k, h = 0.05 * k;
                    s.Add(new Stroke(Rect, Dark, x - w / 2, b - h, x + w / 2, b));
                    s.Add(new Stroke(Triangle, Peaks, x - w * 0.62, b - h - 0.05 * k, x + w * 0.62, b - h));
                }
                else if (r.NextDouble() < 0.5) // a pine: trunk + cone
                {
                    double w = 0.1 * k, h = 0.11 * k;
                    s.Add(new Stroke(Rect, Dark, x - 0.012 * k, b - 0.03 * k, x + 0.012 * k, b));
                    s.Add(new Stroke(Triangle, Leaves, x - w / 2, b - 0.03 * k - h, x + w / 2, b - 0.02 * k));
                }
                else // a round tree: trunk + blob
                {
                    double rad = 0.06 * k;
                    s.Add(new Stroke(Rect, Dark, x - 0.013 * k, b - 0.05 * k, x + 0.013 * k, b));
                    s.Add(new Stroke(Ellipse, Leaves, x - rad, b - 0.05 * k - rad * Aspect * 1.6, x + rad, b - 0.04 * k));
                }
            }
        }
    }

    public static void Render(List<Stroke> strokes, int[] img)
    {
        System.Array.Fill(img, Unpainted);
        foreach (var st in strokes) Paint(img, st);
    }

    /// <summary>
    /// Per-pixel worth: half shared evenly by all pixels, half shared evenly by the slots in the picture,
    /// so a small sun's slot is worth as much as the whole sky's. Sums to 1, so a perfect painting scores 1.
    /// Also fills present[slot].
    /// </summary>
    public static void Weights(int[] target, double[] w, bool[] present)
    {
        var count = new int[Slots];
        foreach (int s in target) if (s >= 0) count[s]++;
        int distinct = 0;
        for (int s = 0; s < Slots; s++) { present[s] = count[s] > 0; if (present[s]) distinct++; }
        for (int i = 0; i < Pixels; i++)
            w[i] = 0.5 / Pixels + 0.5 / (distinct * (double)count[target[i]]);
    }

    // ---------------------------------------------------------------- palettes (display only)

    static Color Hsv(double h, double s, double v)
    {
        h -= System.Math.Floor(h);
        return Color.HSVToRGB((float)h, (float)s, (float)v);
    }

    /// <summary>8 colours for the 8 slots in a loose illustrated-landscape harmony. Display only.</summary>
    public static Color[] Palette(System.Random r)
    {
        double h = r.NextDouble();
        bool dusk = r.NextDouble() < 0.35;
        return new[]
        {
            Hsv(h, dusk ? 0.55 : 0.35, dusk ? 0.55 : 0.9),        // sky
            Hsv(h + 0.08, 0.3, dusk ? 0.8 : 0.97),                // glow, clouds, lakes
            Hsv(h + 0.45 + U(r, -0.1, 0.1), 0.55, 1.0),           // sun
            Hsv(h + 0.6, 0.25, dusk ? 0.45 : 0.62),               // peaks, roofs
            Hsv(h + 0.75, 0.4, dusk ? 0.42 : 0.58),               // hills
            Hsv(h + 0.85, 0.45, dusk ? 0.32 : 0.5),               // ground
            Hsv(h + 0.9, 0.55, dusk ? 0.22 : 0.33),               // leaves
            Hsv(h + 0.55, 0.3, 0.14),                             // dark: trunks, walls
        };
    }

    public static readonly Color Primed = new Color(0.96f, 0.95f, 0.92f); // unpainted canvas
}
