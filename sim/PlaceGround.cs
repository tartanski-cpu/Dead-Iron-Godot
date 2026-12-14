using System;

namespace DeadIron.Sim;

/// <summary>
/// A whole real place's ground, as the web game reads it (its sim/terrain.ts: surveyHeight with
/// the FINE squares, softnessAt, surfaceAt, plantsAt), over the place's own grids exported by
/// tools/export/place.test.ts. Plain data: loading the files is the caller's (scripts/Place.cs).
///
/// Frames: the web game's world is centred on the field (x east, z south). The Godot scene is
/// centred on a point `ox, oz` of it (near the start, so the numbers stay small and the near square
/// of the older scripts keeps its meaning): every question here is asked in the scene's frame and
/// moved by (ox, oz) first.
///
/// `Overlay` (optional): a square of softness and surface held finer than the place's own grid
/// (the near square's 1 m bytes, where the test bogs are laid: scripts/DeformPatch.cs LayWallows),
/// read in place of the place's own inside it.
/// </summary>
public sealed class PlaceGround : Ground
{
    readonly float[] H;
    readonly int nx, nz;
    readonly double cell, halfX, halfZ;
    // Fine squares: FT grid cells a side, FK fine points a cell, FN points along a square's side.
    readonly float[][] fine;
    readonly int across, FT, FK, FN;
    readonly byte[] S, SURF, plants;
    readonly int softNx, softNz, plantNx, plantNz;
    readonly double softCell, plantCell;
    public readonly double ox, oz;

    /// <summary>The square overlay: n by n points `step` m apart, centred on the scene's origin; two bytes a point (softness, surface).</summary>
    public byte[] Overlay;
    public int OverlayN;
    public double OverlayStep;

    public PlaceGround(float[] heights, int nx, int nz, double cell,
        float[][] fineTiles, int fineAcross, int fineTile, double fineCell,
        byte[] softness, byte[] surface, int softNx, int softNz, double softCell,
        byte[] plantBits, int plantNx, int plantNz, double plantCell,
        double ox, double oz)
    {
        H = heights; this.nx = nx; this.nz = nz; this.cell = cell;
        halfX = (nx - 1) * cell / 2; halfZ = (nz - 1) * cell / 2;
        fine = fineTiles; across = fineAcross; FT = fineTiles != null ? fineTile : 1;
        FK = fineTiles != null ? (int)Math.Round(cell / fineCell) : 1;
        FN = FT * FK + 1;
        S = softness; SURF = surface; this.softNx = softNx; this.softNz = softNz; this.softCell = softCell;
        plants = plantBits; this.plantNx = plantNx; this.plantNz = plantNz; this.plantCell = plantCell;
        this.ox = ox; this.oz = oz;
    }

    public int Nx => nx;
    public int Nz => nz;
    public double Cell => cell;
    public double HalfX => halfX;
    // (Read by the drawing only: scripts/PlaceTerrain.cs's land class picture.)
    public byte[] SoftGrid => S;
    public byte[] SurfaceGrid => SURF;
    public int SoftNx => softNx;
    public int SoftNz => softNz;
    public double SoftCell => softCell;
    public double HalfZ => halfZ;
    /// <summary>The fine square's heights over grid cell (col, row), or null (web: fineTile).</summary>
    public float[] FineTile(int col, int row)
    {
        if (fine == null || col < 0 || row < 0 || col >= nx || row >= nz || col / FT >= across) return null;
        int i = (row / FT) * across + col / FT;
        return i < fine.Length ? fine[i] : null;
    }
    public int FineCells => FT;
    public int FinePerCell => FK;
    public double FineCell => cell / FK;

    /// <summary>Height at the place's own grid point (col, row), clamped to the field's edge (web: gridHeight).</summary>
    public float GridHeight(int col, int row) => H[Math.Clamp(row, 0, nz - 1) * nx + Math.Clamp(col, 0, nx - 1)];

    /// <summary>Ground reshaped in the scene's frame after loading (the test water's pools, scripts/Water.cs LayPools): given the point and the survey's height there, the height to use. Null: the survey as it is.</summary>
    public Func<double, double, double, double> Reshape;

    /// <summary>The barn's inspection pit (sim/Pit.cs), or null: what stands and rolls reads it (the web game's groundHeight).</summary>
    public Pit Pit;

    public override double Height(double x, double z)
    {
        if (Pit != null) { double h = Pit.HeightAt(x, z); if (!double.IsNaN(h)) return h; }
        return SurveyHeight(x, z);
    }

    public override double SurveyHeight(double x, double z)
    {
        double h = WebHeight(x + ox, z + oz);
        return Reshape == null ? h : Reshape(x, z, h);
    }

    /// <summary>The web game's surveyHeight, in its own frame (line for line).</summary>
    public double WebHeight(double x, double z)
    {
        double fc = M.clamp((x + halfX) / cell, 0, nx - 1.0001);
        double fr = M.clamp((z + halfZ) / cell, 0, nz - 1.0001);
        int c = (int)Math.Floor(fc), r = (int)Math.Floor(fr);
        if (fine != null)
        {
            int tc = c / FT, tr = r / FT;
            // (Past the last whole row or column of fine squares there are none: the web reads undefined.)
            int ti = tr * across + tc;
            var t = tc < across && ti < fine.Length ? fine[ti] : null;
            if (t != null)
            {
                double gc = Math.Min((fc - tc * FT) * FK, FN - 1.0001);
                double gr = Math.Min((fr - tr * FT) * FK, FN - 1.0001);
                int ic = (int)Math.Floor(gc), ir = (int)Math.Floor(gr);
                double a = gc - ic, b = gr - ir;
                int i = ir * FN + ic;
                if (a + b <= 1) return t[i] + a * (t[i + 1] - t[i]) + b * (t[i + FN] - t[i]);
                return t[i + FN + 1] + (1 - a) * (t[i + FN] - t[i + FN + 1]) + (1 - b) * (t[i + 1] - t[i + FN + 1]);
            }
        }
        double u = fc - c, v = fr - r;
        double h00 = H[r * nx + c], h10 = H[r * nx + c + 1], h01 = H[(r + 1) * nx + c], h11 = H[(r + 1) * nx + c + 1];
        if (u + v <= 1) return h00 + u * (h10 - h00) + v * (h01 - h00);
        return h11 + (1 - u) * (h01 - h11) + (1 - v) * (h10 - h11);
    }

    bool InOverlay(double x, double z, out double gx, out double gz)
    {
        gx = gz = 0;
        if (Overlay == null) return false;
        double half = (OverlayN - 1) * OverlayStep / 2;
        gx = (x + half) / OverlayStep; gz = (z + half) / OverlayStep;
        return gx >= 0 && gz >= 0 && gx <= OverlayN - 1.0001 && gz <= OverlayN - 1.0001;
    }

    public override double Softness(double x, double z)
    {
        if (InOverlay(x, z, out double ogx, out double ogz))
        {
            int oc = (int)ogx, or = (int)ogz;
            double ou = ogx - oc, ov = ogz - or;
            int k = or * OverlayN + oc;
            byte at(int j) => Overlay[j * 2];
            return ((at(k) * (1 - ou) + at(k + 1) * ou) * (1 - ov) + (at(k + OverlayN) * (1 - ou) + at(k + OverlayN + 1) * ou) * ov) / 255;
        }
        return WebSoftness(x + ox, z + oz);
    }

    /// <summary>The web game's softnessAt, in its own frame.</summary>
    public double WebSoftness(double x, double z)
    {
        double fc = M.clamp((x + halfX) / softCell, 0, softNx - 1.0001);
        double fr = M.clamp((z + halfZ) / softCell, 0, softNz - 1.0001);
        int c = (int)Math.Floor(fc), r = (int)Math.Floor(fr);
        double u = fc - c, v = fr - r;
        int i = r * softNx + c;
        return ((S[i] * (1 - u) + S[i + 1] * u) * (1 - v) + (S[i + softNx] * (1 - u) + S[i + softNx + 1] * u) * v) / 255;
    }

    public override int Surface(double x, double z)
    {
        if (InOverlay(x, z, out double ogx, out double ogz))
            return Overlay[((int)Math.Round(ogz) * OverlayN + (int)Math.Round(ogx)) * 2 + 1];
        return WebSurface(x + ox, z + oz);
    }

    /// <summary>The web game's surfaceAt (the nearest point of the softness grid), in its own frame.</summary>
    public int WebSurface(double x, double z)
    {
        int c = (int)Math.Round((x + halfX) / softCell), r = (int)Math.Round((z + halfZ) / softCell);
        if (c < 0 || r < 0 || c >= softNx || r >= softNz) return 0;
        return SURF[r * softNx + c];
    }

    /// <summary>Whether the land cover lets plants grow here (web: plantsAt), in its own frame.</summary>
    public bool WebPlants(double x, double z)
    {
        if (plants == null) return true;
        double half = softCell / 2;
        int c = (int)Math.Floor((x + halfX + half) / plantCell), r = (int)Math.Floor((z + halfZ + half) / plantCell);
        if (c < 0 || r < 0 || c >= plantNx || r >= plantNz) return false;
        int i = r * plantNx + c;
        return (plants[i >> 3] & (1 << (i & 7))) != 0;
    }
}
