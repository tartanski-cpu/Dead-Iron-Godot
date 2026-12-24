using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE BARN'S ORDER BOARD (the web game's app/shopBoard.ts, its parts counter): any part of any truck, new, reconditioned
/// or used, ordered here and delivered to the pallets beside it (sim/Shop.cs has the prices and the stock). It hangs where
/// the web game's hangs, over the exported board. Desktop: look at a line and click. Headset: point at it and pull the trigger.
/// One draw call; its page is written again only when it changes. (Trucks for sale and their colours are not here.)
/// </summary>
public sealed partial class ShopBoard
{
    // (The board's size, place and distance from the wall: shopBoard.ts W, H, MID, onBackWall.)
    const float WIDE = 2.1f, TALL = 1.55f, MID = 1.95f, ACROSS = 1.7f, OUT = 0.19f;
    const int W = 1024, H = 756, HEAD = 100, FOOT = 62, ROWS = 8, ROW = (H - HEAD - FOOT) / ROWS;
    public const float REACH = 3.5f;

    sealed partial class Page : Godot.Control { public ShopBoard B; public override void _Draw() => B.Write(this); }
    sealed class Line { public string text, note; public double? price; public bool dim; public Action go; }

    readonly MeshInstance3D _sheet;
    readonly SubViewport _vp;
    readonly Page _page;
    readonly Simulation _sim;
    readonly Action<string, double, string> _say;
    string _kind, _message = "", _written = "", _title = "";
    bool _mech;
    int _grade, _from, _hover = -1;
    double _till;
    List<Line> _lines = new();
    /// <summary>A hand or the look is on it (this frame).</summary>
    public bool Aimed => _hover >= 0 || _on;
    bool _on;

    public ShopBoard(Node parent, Simulation sim, Action<string, double, string> say)
    {
        _sim = sim;
        _say = say;
        _vp = new SubViewport { Size = new Vector2I(W, H), Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        parent.AddChild(_vp);
        _page = new Page { B = this, Size = new Vector2(W, H) };
        _vp.AddChild(_page);
        var w = sim.workshop;
        var at = V(w.World(ACROSS, MID, w.depth / 2 - OUT));
        var into = V(w.World(0, 0, -1)) - V(w.World(0, 0, 0));
        _sheet = new MeshInstance3D
        {
            Name = "ShopBoard", TopLevel = true, Mesh = new QuadMesh { Size = new Vector2(WIDE, TALL) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 25,
            MaterialOverride = new StandardMaterial3D { AlbedoTexture = _vp.GetTexture(), Roughness = 1, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic },
        };
        parent.AddChild(_sheet);
        _sheet.GlobalTransform = new Transform3D(Basis.LookingAt(-into, Vector3.Up), at);
    }
    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>A look or a hand's ray on it, and whether it clicks. True: it is on the board.</summary>
    public bool Point(Vector3 from, Vector3 dir, bool click)
    {
        var inv = _sheet.GlobalTransform.AffineInverse();
        var (p, d) = (inv * from, inv.Basis * dir);
        if (d.Z > -1e-3f || p.Z < 0) return false;
        float far = p.Z / -d.Z;
        p += d * far;
        if (far > REACH || Math.Abs(p.X) > WIDE / 2 || Math.Abs(p.Y) > TALL / 2) return false;
        _on = true;
        int row = (int)MathF.Floor(((0.5f - p.Y / TALL) * H - HEAD) / ROW);
        if (row < 0 || row >= _lines.Count) return true;
        _hover = row;
        if (click) { _lines[row].go?.Invoke(); _hover = -1; }
        return true;
    }

    /// <summary>A line's middle in the world, by its words (the checks), or null: not on this page.</summary>
    public Vector3? LineAt(string text)
    {
        int k = _lines.FindIndex(l => l.text.Contains(text, StringComparison.OrdinalIgnoreCase));
        return k < 0 ? null : _sheet.GlobalTransform * new Vector3(0, (0.5f - (HEAD + (k + 0.5f) * ROW) / H) * TALL, 0);
    }
    public Vector3 Middle => _sheet.GlobalPosition;
    public Vector3 Facing => _sheet.GlobalBasis.Z;

    void Tell(string s) { _message = s; _till = _sim.time + 5; }
    static string NameOf(string kind) => Regex.Replace(Data.Pack(kind).spec.name ?? kind, "^[Tt]he ", "");

    void Lines()
    {
        _lines = new();
        if (_kind == null)
        {
            _title = "ORDER PARTS";
            foreach (var kind in Data.Kinds.Where(q => FileAccess.FileExists($"res://data/skins/{q}.gzdata")))
            {
                string k = kind;
                int here = _sim.trucks.Values.Count(t => t.spec == k && _sim.workshop.Inside(t.pos[0], t.pos[2]));
                _lines.Add(new Line { text = $"Parts for the {NameOf(k)}  ›", note = here > 0 ? "One of them stands in the barn" : null, go = () => { _kind = k; _from = 0; _mech = false; } });
            }
            return;
        }
        _title = NameOf(_kind).ToUpperInvariant();
        _lines.Add(new Line { text = "‹ Back to the trucks", go = () => { _kind = null; _from = 0; } });
        _lines.Add(new Line { text = _mech ? "Engine and running gear  ›" : "Body: panels, doors, glass  ›", note = _mech ? "Click for her body" : "Click for her engine and running gear", go = () => { _mech = !_mech; _from = 0; } });
        _lines.Add(new Line
        {
            text = _grade switch { 0 => "New, from the makers  ›", 1 => "Reconditioned, from the makers  ›", _ => "Used, from Mr. Hughes  ›" },
            note = _grade switch { 0 => "Fresh paint. Click for reconditioned", 1 => "Cheaper: sound, but they look their age. Click for used", _ => "Cheapest, off old trucks: his note says what each wants. Click for new" },
            go = () => { _grade = (_grade + 1) % 3; },
        });
        var all = Shop.Stock(_kind).Where(p => (Catalogue.OwnPart(_kind, p.id) != null) == _mech).ToList();
        const int per = ROWS - 4;
        // (What is off your own one in the barn is said: you can see the hole.)
        var hers = _sim.trucks.Values.Where(t => t.spec == _kind && _sim.workshop.Inside(t.pos[0], t.pos[2])).ToList();
        foreach (var p in all.Skip(_from).Take(per))
        {
            string place = p.id, grade = Shop.GRADES[_grade];
            double price = Shop.PartPrice(_kind, place, grade);
            string note = _grade == 2 ? Shop.Offer(_sim, _kind, place).note : hers.Any(t => Loose.IsGone(t, place)) ? "The one in the barn has none on her" : null;
            string label = p.wheel != null ? "Wheel" : Shop.LabelOf(_kind, place);
            _lines.Add(new Line
            {
                text = label, price = price, dim = price > _sim.money, note = note,
                go = () =>
                {
                    if (price > _sim.money) { Tell($"£{price:0}: you have £{_sim.money:0}"); return; }
                    _say("partOrder", _grade, $"{_kind}|{place}");
                    Tell($"Ordered: {label.ToLowerInvariant()}. It is by the pallets, to your right as you face the board");
                },
            });
        }
        if (all.Count > per) _lines.Add(new Line { text = _from + per < all.Count ? $"More  ›   ({_from / per + 1} of {(all.Count + per - 1) / per})" : "‹ The first of them", go = () => { _from = _from + per < all.Count ? _from + per : 0; } });
    }

    /// <summary>Each frame, after the pointing: written again if it says something new. `eye`: from too far to read, it is left as it is.</summary>
    public void Draw(Vector3 eye)
    {
        if (_written != "" && eye.DistanceTo(_sheet.GlobalPosition) > 9) { _hover = -1; _on = false; return; }
        Lines();
        if (_sim.time > _till) _message = "";
        string key = $"{_hover}|{_message}|{_sim.money:0}|" + string.Join("|", _lines.Select(l => l.text + l.note + l.price + l.dim));
        if (key != _written)
        {
            _written = key;
            _drawHover = _hover;
            _page.QueueRedraw();
            _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        _hover = -1;
        _on = false;
    }
    int _drawHover;

    void Write(CanvasItem c)
    {
        var font = ThemeDB.FallbackFont;
        var ink = Place.Hex(0x2b2a24);
        c.DrawRect(new Rect2(0, 0, W, H), Place.Hex(0xe9e2cc));
        c.DrawRect(new Rect2(0, 0, W, HEAD - 8), Place.Hex(0x3d4a35));
        c.DrawString(font, new Vector2(30, 62), _title, HorizontalAlignment.Left, -1, 46, Place.Hex(0xf2ecd8));
        c.DrawString(font, new Vector2(0, 62), $"£{_sim.money:#,0} in hand", HorizontalAlignment.Right, W - 30, 36, Place.Hex(0xf2ecd8));
        for (int i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i];
            float y = HEAD + i * ROW;
            if (i == _drawHover) c.DrawRect(new Rect2(10, y + 2, W - 20, ROW - 4), Place.Hex(0xcfd8b4));
            c.DrawLine(new Vector2(20, y + ROW), new Vector2(W - 20, y + ROW), ink with { A = 0.25f }, 1);
            var col = ink with { A = l.dim ? 0.45f : 1 };
            c.DrawString(font, new Vector2(30, y + (l.note == null ? 48 : 34)), l.text, HorizontalAlignment.Left, W - 220, 30, col);
            if (l.note != null)
            {
                int size = 20;
                while (size > 14 && font.GetStringSize(l.note, HorizontalAlignment.Left, -1, size).X > W - 200) size--;
                c.DrawString(font, new Vector2(32, y + 60), l.note, HorizontalAlignment.Left, W - 190, size, ink with { A = 0.7f });
            }
            if (l.price is double p) c.DrawString(font, new Vector2(0, y + 48), $"£{p:#,0}", HorizontalAlignment.Right, W - 30, 32, col);
        }
        c.DrawString(font, new Vector2(30, H - 20), _message != "" ? _message : "Parts come to the pallets on your right, at once.", HorizontalAlignment.Left, W - 60, 24, _message != "" ? Place.Hex(0x7a3a16) : ink with { A = 0.6f });
    }
}
