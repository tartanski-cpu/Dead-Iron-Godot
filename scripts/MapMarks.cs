using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The radio's tips pencilled on a map sheet (the web game's paperMap.ts markRumours; docs/RUMOURS.md): each one
/// unfound as the dashed wedge it gives from the barn with its short line, each wreck found as a red cross where
/// she lies. Drawn once into a clear picture laid over the print in the sheet's own shader, so a sheet is still
/// one draw call. A recovery job's casualty is a blue ring on the place (docs/JOBS.md). Drawn again only when a tip comes, one is found, or a table is zoomed or dragged.
/// </summary>
public sealed partial class MapMarks
{
    const int PX = 1024;
    readonly SubViewport _vp;
    readonly Pencil _pencil;
    readonly MapHands _maps;
    readonly ShaderMaterial _mat;
    readonly float _size;
    List<Rumour> _list = new();
    Func<string, Vector2?> _where;
    Vector3 _rect = new(0, 0, 1);
    bool _dirty;

    sealed partial class Pencil : Godot.Control
    {
        public MapMarks M;
        public override void _Draw() => M.Draw(this);
    }

    /// <summary>`size`: the lettering's, over the web's.</summary>
    public MapMarks(Node parent, MapHands maps, ShaderMaterial mat, float size = 1)
    {
        _maps = maps;
        _mat = mat;
        _size = size;
        _vp = new SubViewport { Name = "MapMarks", Size = new Vector2I(PX, PX), Disable3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa2D = Viewport.Msaa.Msaa4X };
        parent.AddChild(_vp);
        _pencil = new Pencil { M = this, Size = new Vector2(PX, PX) };
        _vp.AddChild(_pencil);
    }

    /// <summary>What is heard or found has changed. `where`: a wreck's place now (web frame).</summary>
    public void Set(List<Rumour> list, Func<string, Vector2?> where)
    {
        _list = list;
        _where = where;
        _dirty = true;
    }
    /// <summary>The part of the sheet shown (its corner and span, uv).</summary>
    public void Shown(Vector3 rect) { if (rect == _rect) return; _rect = rect; _dirty = true; }

    /// <summary>Each frame while its sheet is out: drawn if it needs to be.</summary>
    public void Update()
    {
        if (!_dirty) return;
        _dirty = false;
        _mat.SetShaderParameter("marks_on", _list.Count > 0 ? 1f : 0f);
        if (_list.Count == 0) return;
        _mat.SetShaderParameter("marks", _vp.GetTexture());
        _pencil.QueueRedraw();
        _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    Vector2 P(float x, float z) => (_maps.UvFree(x, z) - new Vector2(_rect.X, _rect.Y)) / _rect.Z * PX;

    void Draw(CanvasItem c)
    {
        var font = Notebook.Hand();
        int fs = (int)MathF.Round(PX * 0.021f * _size);
        void Say(string s, Vector2 at, Color col)
        {
            // (A label whose mark is off the part of a table shown is off it too.)
            if (_rect.Z < 1 && (at.X < 0 || at.Y < 0 || at.X > PX || at.Y > PX)) return;
            float w = font.GetStringSize(s, HorizontalAlignment.Left, -1, fs).X;
            // (Kept wholly on the paper, however near its edge the wedge reaches.)
            var p = new Vector2(Math.Clamp(at.X - w / 2, PX * 0.01f, PX - w - PX * 0.01f), Math.Clamp(at.Y, PX * 0.03f, PX * 0.97f) + fs * 0.35f);
            // (A pale edge, so it reads over the contours.)
            c.DrawStringOutline(font, p, s, HorizontalAlignment.Left, -1, fs, (int)(fs * 0.35f), new Color(0.95f, 0.93f, 0.85f, 0.75f));
            c.DrawString(font, p, s, HorizontalAlignment.Left, -1, fs, col);
        }
        float wide = PX / 300f;
        foreach (var r in _list)
        {
            if (r.found && _where?.Invoke(r.truck) is Vector2 lies)
            {
                var p = P(lies.X, lies.Y);
                if (p.X < -40 || p.Y < -40 || p.X > PX + 40 || p.Y > PX + 40) continue;
                float k = PX * 0.009f;
                var red = new Color(0.59f, 0.12f, 0.08f, 0.95f);
                c.DrawLine(p + new Vector2(-k, -k), p + new Vector2(k, k), red, wide, true);
                c.DrawLine(p + new Vector2(k, -k), p + new Vector2(-k, k), red, wide, true);
                int cut = r.title.IndexOf(':');
                Say(cut > 0 ? r.title[..cut] : r.title, p - new Vector2(0, PX * 0.024f), new Color(0.47f, 0.1f, 0.07f, 0.95f));
                continue;
            }
            if (r.from == null) continue;
            if (r.what == "job")
            {
                // (A job: somebody knows just where she is, so a ring on the place itself.)
                var at = P((float)r.x, (float)r.z);
                if (at.X < -40 || at.Y < -40 || at.X > PX + 40 || at.Y > PX + 40) continue;
                var col = new Color(0.1f, 0.25f, 0.5f, 0.95f);
                c.DrawArc(at, PX * 0.011f, 0, MathF.Tau, 28, col, wide * 1.3f, true);
                c.DrawCircle(at, wide, col);
                Say(r.title, at + new Vector2(0, PX * 0.026f), col);
                continue;
            }
            // The wedge: its far arc, its near arc back, closed. Points on the sheet, so the span and the scale come with them.
            var pts = new List<Vector2>();
            const int n = 24;
            Vector2 On(double deg, double d) { double a = deg * Math.PI / 180; return P((float)(r.from[0] + d * Math.Sin(a)), (float)(r.from[1] - d * Math.Cos(a))); }
            for (int i = 0; i <= n; i++) pts.Add(On(r.bearing[0] + (r.bearing[1] - r.bearing[0]) * i / n, r.dist[1]));
            for (int i = n; i >= 0; i--) pts.Add(On(r.bearing[0] + (r.bearing[1] - r.bearing[0]) * i / n, r.dist[0]));
            c.DrawColoredPolygon(pts.ToArray(), new Color(0.235f, 0.235f, 0.43f, 0.16f));
            pts.Add(pts[0]);
            var ink = new Color(0.16f, 0.16f, 0.235f, 0.95f);
            Dashed(c, pts, PX / 120f, PX / 170f, ink, wide);
            double mid = (r.bearing[0] + r.bearing[1]) / 2;
            var from = P((float)r.from[0], (float)r.from[1]);
            var far = On(mid, r.dist[1]);
            Say(r.title, far + (far - from).Normalized() * PX * 0.022f, ink);
        }
    }

    static void Dashed(CanvasItem c, List<Vector2> pts, float on, float off, Color col, float w)
    {
        float left = on;
        bool pen = true;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            float len = a.DistanceTo(b), at = 0;
            // (A wedge zoomed far into: its line off the sheet is not drawn dash by dash.)
            if (len > PX * 30) { c.DrawLine(a, b, col, w, true); continue; }
            while (at < len)
            {
                float go = Math.Min(left, len - at);
                if (pen) c.DrawLine(a.Lerp(b, at / len), a.Lerp(b, (at + go) / len), col, w, true);
                at += go;
                left -= go;
                if (left <= 1e-4f) { pen = !pen; left = pen ? on : off; }
            }
        }
    }
}
