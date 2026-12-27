using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.Media;
using Cubane.Core.Appearance;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>Une boîte arrondie placée dans la scène, telle qu'envoyée à la carte graphique.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Shape
{
    public Vector4 Row0, Row1, Row2, Size, Color;
}

/// <summary>Un panneau d'image (écran ou enseigne) et la zone de la planche qu'il affiche.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ImagePanel
{
    public Vector4 Row0, Row1, Row2, Area;
}

internal sealed class ShapeList
{
    public List<Shape> Items { get; } = [];

    /// <param name="glow">0 : éclairé ; 1 : lumineux ; -1 : parquet ; -2 : moquette.</param>
    public void Box(in Matrix4x4 m, Vector3 half, float radius, Vector3 color, float glow = 0) => Items.Add(new Shape
    {
        Row0 = new(m.M11, m.M21, m.M31, m.M41),
        Row1 = new(m.M12, m.M22, m.M32, m.M42),
        Row2 = new(m.M13, m.M23, m.M33, m.M43),
        Size = new(half, Math.Min(radius, Math.Min(half.X, Math.Min(half.Y, half.Z)))),
        Color = new(color, glow),
    });

    public void Box(in Matrix4x4 frame, float x, float y, float z, float hx, float hy, float hz, float radius, Vector3 color, float glow = 0) =>
        Box(Matrix4x4.CreateTranslation(x, y, z) * frame, new(hx, hy, hz), radius, color, glow);

    /// <summary>Membre arrondi entre deux points.</summary>
    public void Limb(in Matrix4x4 frame, Vector3 a, Vector3 b, float radius, Vector3 color)
    {
        var axis = b - a;
        var length = axis.Length();
        var up = length > 1e-4f ? axis / length : Vector3.UnitY;
        var side = Vector3.Normalize(Vector3.Cross(Math.Abs(up.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, up));
        var front = Vector3.Cross(side, up);
        var c = (a + b) / 2;
        var local = new Matrix4x4(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, front.X, front.Y, front.Z, 0, c.X, c.Y, c.Z, 1);
        Box(local * frame, new(radius, length / 2 + radius, radius), radius, color);
    }
}

/// <summary>Couleurs et lumière de la scène, déduites du thème de Cubane.</summary>
internal sealed record OfficePalette(bool Dark, Vector3 Accent, Vector3 Wall, Vector3 Wood, Vector3 Desk, Vector3 Metal, Vector3 Ground,
    Vector3 Fog, Vector3 Sun, Vector3 Sky, Vector3 Bounce, Vector3 Leaf)
{
    public static OfficePalette From(ThemeDefinition theme)
    {
        var p = theme.Palette;
        var accent = ToVector(p.Accent);
        if (Saturation(accent) < 0.12f) accent = ToVector(theme.Base == ThemeBase.Dark ? "#56D6BB" : "#197968"); // comme le fond des conversations
        return theme.Base == ThemeBase.Dark
            ? new(true, accent, Vector3.Lerp(ToVector(p.Panel), new(0.86f, 0.84f, 0.82f), 0.50f), new(0.50f, 0.37f, 0.28f), new(0.72f, 0.58f, 0.45f),
                new(0.20f, 0.20f, 0.23f), Vector3.Lerp(ToVector(p.Rail), new(0.20f, 0.28f, 0.24f), 0.35f), ToVector(p.Rail),
                new(0.92f, 0.75f, 0.57f), new(0.56f, 0.57f, 0.66f), new(0.42f, 0.36f, 0.33f), new(0.24f, 0.42f, 0.30f))
            : new(false, accent, Vector3.Lerp(ToVector(p.Editor), Vector3.One, 0.35f), new(0.78f, 0.62f, 0.46f), new(0.88f, 0.76f, 0.62f),
                new(0.33f, 0.34f, 0.37f), new(0.62f, 0.70f, 0.55f), Vector3.Lerp(ToVector(p.Rail), new(0.80f, 0.88f, 0.93f), 0.45f),
                new(0.86f, 0.78f, 0.66f), new(0.56f, 0.60f, 0.66f), new(0.40f, 0.36f, 0.32f), new(0.36f, 0.56f, 0.36f));
    }

    public static Vector3 ToVector(string color) { var c = Color.Parse(color); return new(c.R / 255f, c.G / 255f, c.B / 255f); }
    private static float Saturation(Vector3 c) => Math.Max(c.X, Math.Max(c.Y, c.Z)) - Math.Min(c.X, Math.Min(c.Y, c.Z));
}

/// <summary>Construit les formes du bâtiment (fixes) et des personnes (recalculées quand elles bougent).</summary>
internal sealed class OfficeScene
{
    private const float WallHeight = 2.8f;
    private static readonly Vector3 Shoe = new(0.16f, 0.15f, 0.16f);
    private static readonly Vector3[] Skins = [new(0.96f, 0.80f, 0.69f), new(0.86f, 0.66f, 0.51f), new(0.62f, 0.43f, 0.31f), new(0.40f, 0.27f, 0.20f)];
    private static readonly Vector3[] Hairs = [new(0.13f, 0.10f, 0.09f), new(0.30f, 0.18f, 0.11f), new(0.62f, 0.42f, 0.20f), new(0.52f, 0.20f, 0.11f), new(0.60f, 0.59f, 0.58f)];
    private static readonly Vector3[] Trousers = [new(0.19f, 0.22f, 0.31f), new(0.24f, 0.24f, 0.26f), new(0.42f, 0.36f, 0.29f)];
    private static readonly Vector3[] Carpets = [new(0.36f, 0.45f, 0.47f), new(0.47f, 0.41f, 0.45f), new(0.42f, 0.46f, 0.37f), new(0.50f, 0.43f, 0.35f), new(0.37f, 0.41f, 0.52f)];

    public ShapeList Solid { get; } = new();
    public ShapeList Walls { get; } = new();
    public ShapeList Ceiling { get; } = new();
    public ShapeList Glass { get; } = new();
    public ShapeList People { get; } = new();
    public List<ImagePanel> Screens { get; } = [];
    public List<ImagePanel> Signs { get; } = [];
    public OfficePalette Palette { get; private set; } = OfficePalette.From(ThemeCatalog.CubaneDark);

    public void Build(OfficePlan plan, OfficePalette palette)
    {
        Palette = palette;
        Solid.Items.Clear(); Walls.Items.Clear(); Ceiling.Items.Clear(); Glass.Items.Clear();
        var world = Matrix4x4.Identity;
        var b = plan.Building;
        var c = b.Center;
        Solid.Box(world, c.X, -0.30f, 0, b.Width / 2 + 70, 0.10f, b.Depth / 2 + 70, 0, palette.Ground);
        Solid.Box(world, c.X, -0.13f, 0, b.Width / 2 + 0.7f, 0.10f, b.Depth / 2 + 0.7f, 0.04f, palette.Wall * 0.72f);
        Solid.Box(world, c.X, -0.05f, 0, b.Width / 2, 0.05f, b.Depth / 2, 0, palette.Wood, -1);
        foreach (var room in plan.Rooms) Carpet(room.Area, Carpets[Hash(room.Key) % (uint)Carpets.Length]);
        foreach (var lounge in plan.Lounges) Carpet(lounge, Vector3.Lerp(palette.Accent, new(0.5f), 0.62f));
        foreach (var wall in plan.Walls) Wall(wall);
        foreach (var room in plan.Rooms)
        {
            Walls.Box(world, room.Door.X, 2.575f, room.Door.Y, 0.75f, 0.225f, 0.07f, 0, palette.Wall);
            foreach (var x in new[] { -0.78f, 0.78f }) Walls.Box(world, room.Door.X + x, 1.18f, room.Door.Y, 0.04f, 1.18f, 0.085f, 0.01f, palette.Metal);
            foreach (var seat in room.Seats) Desk(seat);
        }
        foreach (var item in plan.Items) Furniture(item);
        Trees(b);

        Ceiling.Box(world, c.X, WallHeight + 0.06f, 0, b.Width / 2, 0.06f, b.Depth / 2, 0, Vector3.Lerp(palette.Wall, Vector3.One, 0.3f));
        var lamp = palette.Dark ? new Vector3(1f, 0.86f, 0.68f) : new Vector3(1f, 0.98f, 0.93f);
        for (var x = 1.8f; x < b.MaxX - 1; x += 2.9f)
            foreach (var z in new[] { -7.2f, -4.0f, 0, 4.0f, 7.2f })
                Ceiling.Box(world, x, WallHeight - 0.015f, z, z == 0 ? 0.75f : 0.5f, 0.02f, z == 0 ? 0.06f : 0.14f, 0.015f, lamp * 0.80f, 1);
    }

    private void Carpet(FloorRect r, Vector3 color)
    {
        color = Palette.Dark ? color * 0.80f : Vector3.Lerp(color, Vector3.One, 0.25f);
        Solid.Box(Matrix4x4.Identity, r.Center.X, 0.004f, r.Center.Y, r.Width / 2 - 0.07f, 0.008f, r.Depth / 2 - 0.07f, 0, color, -2);
    }

    private void Wall(OfficeWall wall)
    {
        var mid = (wall.From + wall.To) / 2;
        var frame = (wall.AlongX ? Matrix4x4.Identity : Matrix4x4.CreateRotationY(MathF.PI / 2)) * Matrix4x4.CreateTranslation(mid.X, 0, mid.Y);
        var half = wall.Length / 2;
        const float t = OfficeWall.Thickness / 2;
        if (wall.Kind == OfficeWallKind.Solid)
        {
            Walls.Box(frame, 0, WallHeight / 2, 0, half, WallHeight / 2, t, 0, Palette.Wall);
            Walls.Box(frame, 0, 0.05f, 0, half, 0.05f, t + 0.012f, 0.005f, Palette.Metal);
            return;
        }
        var window = wall.Kind == OfficeWallKind.Window;
        var sill = window ? 0.8f : 0.10f;
        var corner = window ? t : 0;
        Walls.Box(frame, 0, sill / 2, 0, half + corner, sill / 2, t, 0, window ? Palette.Wall : Palette.Metal);
        Walls.Box(frame, 0, 2.575f, 0, half + corner, 0.225f, t, 0, Palette.Wall);
        Glass.Box(frame, 0, (sill + 2.35f) / 2, 0, half, (2.35f - sill) / 2, 0.012f, 0, new(0.72f, 0.86f, 0.90f));
        var panes = Math.Max(1, (int)MathF.Round(wall.Length / (window ? 2.4f : 1.3f)));
        for (var i = 0; i <= panes; i++)
            Walls.Box(frame, -half + wall.Length * i / panes, 1.18f, 0, 0.025f, 1.18f, 0.045f, 0.005f, Palette.Metal);
    }

    private static Matrix4x4 At(Vector2 p, float yaw) => Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(p.X, 0, p.Y);

    private void Desk(OfficeSeat seat)
    {
        var f = At(seat.Desk, seat.Yaw);
        Solid.Box(f, 0, 0.735f, 0, 0.84f, 0.022f, 0.39f, 0.018f, Palette.Desk);
        foreach (var x in new[] { -0.76f, 0.76f })
        {
            Solid.Box(f, x, 0.36f, 0, 0.025f, 0.355f, 0.03f, 0.01f, Palette.Metal);
            Solid.Box(f, x, 0.02f, 0, 0.03f, 0.02f, 0.34f, 0.015f, Palette.Metal);
        }
        Solid.Box(f, 0, 0.56f, 0.34f, 0.74f, 0.13f, 0.012f, 0.008f, Vector3.Lerp(Palette.Desk, Palette.Wall, 0.6f));
        if (seat.Agent is null) { Chair(Solid, At(seat.Chair + seat.Forward * 0.16f, seat.Yaw)); return; }

        var seed = Hash(seat.Agent.Id);
        var dark = new Vector3(0.11f, 0.11f, 0.13f);
        var keys = Vector3.Lerp(dark, Palette.Wall, 0.35f);
        Solid.Box(f, 0, 0.765f, 0.20f, 0.13f, 0.008f, 0.09f, 0.006f, Palette.Metal);
        Solid.Box(f, 0, 0.88f, 0.225f, 0.022f, 0.12f, 0.016f, 0.012f, Palette.Metal);
        Solid.Box(f, 0, 1.14f, 0.19f, 0.395f, 0.255f, 0.018f, 0.014f, dark);
        Solid.Box(f, 0, 0.768f, -0.20f, 0.21f, 0.010f, 0.07f, 0.008f, keys);
        Solid.Box(f, -0.31f, 0.770f, -0.19f, 0.03f, 0.014f, 0.045f, 0.013f, keys);
        if (seed % 3 != 0) Solid.Box(f, 0.55f, 0.805f, -0.12f, 0.038f, 0.05f, 0.038f, 0.022f, Skins[seed % 4] * 0.4f + Palette.Accent * 0.6f);
        if (seed / 3 % 3 == 0)
        {
            Solid.Box(f, -0.66f, 0.80f, 0.12f, 0.055f, 0.045f, 0.055f, 0.02f, Palette.Wall);
            foreach (var (x, y, z) in new[] { (-0.66f, 0.90f, 0.12f), (-0.62f, 0.94f, 0.15f), (-0.70f, 0.95f, 0.10f) })
                Solid.Box(f, x, y, z, 0.05f, 0.06f, 0.05f, 0.05f, Palette.Leaf);
        }
        else if (seed / 3 % 3 == 1)
            for (var i = 0; i < 3; i++)
                Solid.Box(Matrix4x4.CreateRotationY(0.12f * (i - 1)) * Matrix4x4.CreateTranslation(-0.62f, 0.772f + i * 0.028f, 0.02f) * f,
                    new(0.12f, 0.013f, 0.085f), 0.005f, Carpets[(seed + (uint)i) % 5]);
    }

    private void Chair(ShapeList o, in Matrix4x4 f)
    {
        var fabric = Vector3.Lerp(Palette.Metal, Palette.Accent, 0.18f);
        o.Box(f, 0, 0.06f, 0, 0.27f, 0.025f, 0.035f, 0.02f, Palette.Metal);
        o.Box(f, 0, 0.06f, 0, 0.035f, 0.025f, 0.27f, 0.02f, Palette.Metal);
        o.Box(f, 0, 0.25f, 0, 0.028f, 0.19f, 0.028f, 0.02f, Palette.Metal);
        o.Box(f, 0, 0.46f, 0.02f, 0.25f, 0.045f, 0.24f, 0.042f, fabric);
        o.Box(Matrix4x4.CreateRotationX(-0.10f) * Matrix4x4.CreateTranslation(0, 0.84f, -0.25f) * f, new(0.225f, 0.29f, 0.035f), 0.033f, fabric);
    }

    private void Furniture(OfficeItem item)
    {
        var f = At(item.Position, item.Yaw);
        switch (item.Kind)
        {
            case OfficeFurniture.Sofa:
                var cloth = Vector3.Lerp(Palette.Accent, new(0.45f, 0.42f, 0.42f), 0.45f);
                Solid.Box(f, 0, 0.24f, 0, 1.12f, 0.15f, 0.45f, 0.08f, cloth * 0.85f);
                Solid.Box(f, 0, 0.56f, -0.33f, 1.12f, 0.30f, 0.13f, 0.11f, cloth);
                foreach (var x in new[] { -1f, 1f })
                {
                    Solid.Box(f, x * 1.02f, 0.43f, 0, 0.12f, 0.20f, 0.45f, 0.10f, cloth);
                    Solid.Box(f, x * 0.45f, 0.42f, 0.07f, 0.44f, 0.09f, 0.36f, 0.07f, cloth * 1.08f);
                }
                break;
            case OfficeFurniture.CoffeeTable:
                Solid.Box(f, 0, 0.38f, 0, 0.60f, 0.025f, 0.32f, 0.024f, Palette.Desk);
                foreach (var x in new[] { -0.45f, 0.45f }) Solid.Box(f, x, 0.18f, 0, 0.025f, 0.18f, 0.22f, 0.02f, Palette.Metal);
                Solid.Box(Matrix4x4.CreateRotationY(0.3f) * Matrix4x4.CreateTranslation(0.15f, 0.42f, 0) * f, new(0.13f, 0.012f, 0.09f), 0.004f, Palette.Accent);
                break;
            case OfficeFurniture.Reception:
                Solid.Box(f, 0, 0.52f, 0.12f, 1.40f, 0.52f, 0.22f, 0.05f, Palette.Wall);
                Solid.Box(f, 0, 1.06f, 0.06f, 1.42f, 0.025f, 0.32f, 0.02f, Palette.Desk);
                Solid.Box(f, 0, 0.30f, 0.345f, 1.30f, 0.02f, 0.01f, 0.008f, Palette.Accent, 0.9f);
                // Le cube de Cubane, posé sur l'accueil.
                Solid.Box(Matrix4x4.CreateRotationY(0.6f) * Matrix4x4.CreateTranslation(0.95f, 1.21f, 0.06f) * f, new(0.12f, 0.12f, 0.12f), 0.025f, Palette.Accent, 0.25f);
                break;
            case OfficeFurniture.CoffeeBar:
                Solid.Box(f, 0, 0.45f, 0, 1.60f, 0.45f, 0.32f, 0.02f, Vector3.Lerp(Palette.Wall, Palette.Desk, 0.4f));
                Solid.Box(f, 0, 0.92f, 0, 1.63f, 0.025f, 0.35f, 0.015f, Palette.Desk);
                Solid.Box(f, -1.0f, 1.16f, -0.02f, 0.20f, 0.22f, 0.20f, 0.04f, Palette.Metal);
                Solid.Box(f, -1.0f, 1.24f, 0.185f, 0.12f, 0.04f, 0.01f, 0.008f, Palette.Accent, 0.8f);
                for (var i = 0; i < 5; i++) Solid.Box(f, -0.45f + i * 0.14f, 0.99f, 0.05f, 0.04f, 0.045f, 0.04f, 0.02f, i % 2 == 0 ? Palette.Wall : Palette.Accent);
                break;
            case OfficeFurniture.Plant:
                Solid.Box(f, 0, 0.20f, 0, 0.19f, 0.20f, 0.19f, 0.07f, Palette.Wall * 0.9f);
                for (var i = 0; i < 7; i++)
                {
                    var angle = i * 2.4f;
                    var lean = 0.12f + 0.05f * (i % 3);
                    var (x, z) = (MathF.Cos(angle) * lean, MathF.Sin(angle) * lean);
                    Solid.Limb(f, new(0, 0.38f, 0), new(x, 0.70f + 0.10f * (i % 4), z), 0.018f, Palette.Leaf * 0.7f);
                    Solid.Box(f, x * 1.4f, 0.82f + 0.11f * (i % 4), z * 1.4f, 0.12f, 0.17f, 0.12f, 0.11f, Palette.Leaf * (0.85f + 0.08f * (i % 3)));
                }
                break;
        }
    }

    private void Trees(FloorRect b)
    {
        for (var i = 0; i < 26; i++)
        {
            var seed = Hash("arbre" + i);
            var along = (i / 2 + seed % 100 / 160f) / 13f;
            var side = i % 2 == 0 ? -1f : 1f;
            var p = new Vector2(float.Lerp(b.MinX - 12, b.MaxX + 12, along), side * (b.MaxZ + 4.5f + seed / 100 % 100 / 14f));
            // Au sud, les arbres sont entre la caméra et le bâtiment : on les garde bas.
            var size = (side < 0 ? 1f : 0.55f) + seed / 10000 % 100 / 260f;
            var f = At(p, seed % 7);
            Solid.Limb(f, new(0, -0.2f, 0), new(0, 1.3f * size, 0), 0.11f * size, new(0.36f, 0.27f, 0.20f));
            var leaf = Palette.Leaf * (0.82f + seed % 5 * 0.06f);
            Solid.Box(f, 0, 2.1f * size, 0, 0.95f * size, 1.05f * size, 0.95f * size, 0.9f * size, leaf);
            Solid.Box(f, 0.5f * size, 1.6f * size, 0.25f * size, 0.62f * size, 0.6f * size, 0.62f * size, 0.6f * size, leaf * 0.94f);
        }
    }

    /// <summary>Place les écrans et les enseignes ; <paramref name="area"/> donne la zone de la planche d'images, ou null.</summary>
    public void PlacePanels(OfficePlan plan, Func<string, Vector4?> area)
    {
        Screens.Clear(); Signs.Clear();
        foreach (var room in plan.Rooms)
        {
            if (area(OfficeBoards.RoomKey(room.Key)) is { } sign)
                Signs.Add(Panel(new Vector3(room.Door.X, 2.56f, room.Door.Y + (room.North ? 0.095f : -0.095f)), room.North ? 0 : MathF.PI, 0.72f, 0.225f, sign));
            foreach (var seat in room.Seats)
                if (seat.Agent is { } agent && area(OfficeBoards.SeatKey(agent.Id)) is { } screen)
                {
                    var at = seat.Desk + seat.Forward * 0.168f;
                    Screens.Add(Panel(new(at.X, 1.14f, at.Y), seat.Yaw + MathF.PI, 0.376f, 0.235f, screen));
                }
        }
    }

    private static ImagePanel Panel(Vector3 at, float yaw, float halfWidth, float halfHeight, Vector4 area)
    {
        var m = Matrix4x4.CreateScale(halfWidth, halfHeight, 1) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
        return new() { Row0 = new(m.M11, m.M21, m.M31, m.M41), Row1 = new(m.M12, m.M22, m.M32, m.M42), Row2 = new(m.M13, m.M23, m.M33, m.M43), Area = area };
    }

    /// <summary>Recalcule la pose de chacun à l'instant donné (en secondes).</summary>
    /// <param name="shirt">Couleur du haut : celle du fournisseur de l'agent.</param>
    public void Animate(OfficePlan plan, float time, Func<string, Vector3> shirt)
    {
        People.Items.Clear();
        foreach (var room in plan.Rooms)
            foreach (var seat in room.Seats)
            {
                if (seat.Agent is not { } agent) continue;
                var seed = Hash(agent.Id);
                var color = shirt(agent.Id);
                Seated(seat, agent.State, seed, color, time + seed % 97);
                for (var i = 0; i < Math.Min(agent.Helpers.Count, OfficeSeat.MaxHelpers); i++)
                {
                    var at = seat.HelperPosition(i);
                    var look = seat.Desk - at;
                    Standing(At(at, MathF.Atan2(look.X, look.Y)), Hash(agent.Helpers[i]), Vector3.Lerp(color, Vector3.One, 0.45f), time + i * 1.7f);
                }
            }
    }

    private void Seated(OfficeSeat seat, OfficeAgentState state, uint seed, Vector3 shirt, float t)
    {
        // Une réponse à lire : la personne se tourne vers l'entrée et lève la main.
        var waiting = state == OfficeAgentState.Waiting;
        var turn = waiting ? (seed % 2 == 0 ? 2.45f : -2.45f) : 0;
        var back = waiting ? 0.18f : state == OfficeAgentState.Idle ? 0.06f : 0;
        var f = At(seat.Chair - seat.Forward * back, seat.Yaw + turn);
        Chair(People, f);
        var trousers = Trousers[seed / 7 % 3];
        foreach (var x in new[] { -0.10f, 0.10f })
        {
            People.Limb(f, new(x, 0.56f, -0.02f), new(x * 1.25f, 0.55f, 0.36f), 0.075f, trousers);
            People.Limb(f, new(x * 1.25f, 0.53f, 0.38f), new(x * 1.3f, 0.12f, 0.36f), 0.058f, trousers);
            People.Box(f, x * 1.3f, 0.05f, 0.42f, 0.052f, 0.045f, 0.115f, 0.04f, Shoe);
        }
        var lean = state switch { OfficeAgentState.Working => 0.10f, OfficeAgentState.Idle => -0.14f, _ => 0f };
        var body = Matrix4x4.CreateRotationX(lean) * Matrix4x4.CreateTranslation(0, 0.55f, 0) * f;
        var beat = t * 7.5f;
        var typing = MathF.Sin(t * 0.7f) > 0.72f ? 0 : 0.016f; // de courtes pauses entre deux rafales de frappe
        var (left, right) = state switch
        {
            OfficeAgentState.Working => (
                (new Vector3(-0.27f, 0.27f, 0.13f), new Vector3(-0.11f, 0.245f + typing * MathF.Sin(beat), 0.47f)),
                (new Vector3(0.27f, 0.27f, 0.13f), new Vector3(0.11f, 0.245f + typing * MathF.Sin(beat + 2.1f), 0.47f))),
            OfficeAgentState.Waiting => (
                (new Vector3(-0.28f, 0.25f, 0.04f), new Vector3(-0.12f, 0.10f, 0.26f)),
                (new Vector3(0.32f, 0.66f, 0.05f), new Vector3(0.32f + 0.07f * MathF.Sin(t * 3.2f), 0.98f, 0.09f))),
            _ => (
                (new Vector3(-0.28f, 0.25f, 0.04f), new Vector3(-0.07f, 0.13f, 0.27f)),
                (new Vector3(0.28f, 0.25f, 0.04f), new Vector3(0.07f, 0.15f, 0.29f))),
        };
        var nod = state == OfficeAgentState.Working ? 0.03f * MathF.Sin(t * 1.3f) : state == OfficeAgentState.Idle ? 0.16f : -0.05f;
        var gaze = state == OfficeAgentState.Working ? 0.10f * MathF.Sin(t * 0.55f) : 0;
        Upper(body, seed, shirt, left, right, nod, gaze);
    }

    private void Standing(in Matrix4x4 f, uint seed, Vector3 shirt, float t)
    {
        var trousers = Trousers[seed / 7 % 3];
        foreach (var x in new[] { -0.09f, 0.09f })
        {
            People.Limb(f, new(x, 0.86f, 0), new(x * 1.1f, 0.12f, 0), 0.07f, trousers);
            People.Box(f, x * 1.1f, 0.05f, 0.05f, 0.052f, 0.045f, 0.115f, 0.04f, Shoe);
        }
        var body = Matrix4x4.CreateRotationZ(0.015f * MathF.Sin(t * 1.1f)) * Matrix4x4.CreateTranslation(0, 0.88f, 0) * f;
        var tap = 0.018f * MathF.Max(0, MathF.Sin(t * 5));
        Upper(body, seed, shirt, (new(-0.27f, 0.25f, 0.06f), new(-0.12f, 0.29f, 0.29f)), (new(0.27f, 0.25f, 0.06f), new(0.07f, 0.34f + tap, 0.27f)), 0.28f, 0);
        var tablet = Matrix4x4.CreateRotationX(0.95f) * Matrix4x4.CreateTranslation(0, 0.31f, 0.33f) * body;
        People.Box(tablet, new(0.13f, 0.09f, 0.008f), 0.007f, new(0.12f, 0.12f, 0.14f));
        People.Box(tablet, 0, 0, -0.009f, 0.115f, 0.075f, 0.003f, 0.002f, Vector3.Lerp(Palette.Accent, Vector3.One, 0.5f), 0.7f);
    }

    /// <summary>Buste, bras et tête ; l'origine est au bassin.</summary>
    private void Upper(in Matrix4x4 f, uint seed, Vector3 shirt, (Vector3 Elbow, Vector3 Hand) left, (Vector3 Elbow, Vector3 Hand) right, float nod, float gaze)
    {
        var skin = Skins[seed / 11 % 4];
        var hair = Hairs[seed / 53 % 5];
        People.Box(f, 0, 0.27f, 0, 0.185f, 0.30f, 0.115f, 0.11f, shirt);
        foreach (var (side, arm) in new[] { (-1f, left), (1f, right) })
        {
            People.Limb(f, new(side * 0.205f, 0.48f, 0), arm.Elbow, 0.055f, shirt);
            People.Limb(f, arm.Elbow, arm.Hand, 0.042f, skin);
            People.Box(f, arm.Hand.X, arm.Hand.Y, arm.Hand.Z, 0.05f, 0.042f, 0.055f, 0.04f, skin);
        }
        People.Limb(f, new(0, 0.55f, 0), new(0, 0.62f, 0.01f), 0.052f, skin);
        var head = Matrix4x4.CreateRotationX(nod) * Matrix4x4.CreateRotationY(gaze) * Matrix4x4.CreateTranslation(0, 0.66f, 0.01f) * f;
        People.Box(head, 0, 0.12f, 0, 0.122f, 0.148f, 0.13f, 0.118f, skin);
        foreach (var x in new[] { -0.047f, 0.047f }) People.Box(head, x, 0.125f, 0.124f, 0.013f, 0.019f, 0.012f, 0.011f, new(0.10f, 0.08f, 0.08f));
        switch (seed / 5 % 4)
        {
            case 0: // court
                People.Box(head, 0, 0.215f, -0.018f, 0.132f, 0.075f, 0.135f, 0.072f, hair);
                People.Box(head, 0, 0.13f, -0.085f, 0.126f, 0.105f, 0.062f, 0.058f, hair);
                break;
            case 1: // long
                People.Box(head, 0, 0.215f, -0.015f, 0.138f, 0.078f, 0.138f, 0.075f, hair);
                People.Box(head, 0, 0.035f, -0.095f, 0.135f, 0.20f, 0.060f, 0.055f, hair);
                break;
            case 2: // chignon
                People.Box(head, 0, 0.21f, -0.02f, 0.130f, 0.078f, 0.135f, 0.075f, hair);
                People.Box(head, 0, 0.13f, -0.085f, 0.124f, 0.10f, 0.060f, 0.055f, hair);
                People.Box(head, 0, 0.32f, -0.07f, 0.062f, 0.058f, 0.062f, 0.056f, hair);
                break;
            default: // frange sur le côté
                People.Box(head, 0.015f, 0.225f, 0.005f, 0.136f, 0.070f, 0.138f, 0.066f, hair);
                People.Box(head, 0, 0.14f, -0.088f, 0.122f, 0.09f, 0.056f, 0.052f, hair);
                People.Box(head, -0.06f, 0.205f, 0.105f, 0.075f, 0.030f, 0.030f, 0.028f, hair);
                break;
        }
    }

    /// <summary>Empreinte stable d'une exécution à l'autre : chacun garde son apparence.</summary>
    public static uint Hash(string text)
    {
        var h = 2166136261u;
        foreach (var c in text) h = (h ^ c) * 16777619u;
        h ^= h >> 15; h *= 0x85EBCA6B; h ^= h >> 13;
        return h;
    }
}
