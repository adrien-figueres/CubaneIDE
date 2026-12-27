using System.Numerics;

namespace Cubane.Core.Office;

/// <summary>État d'un agent à son poste.</summary>
public enum OfficeAgentState
{
    /// <summary>Aucun tour en cours.</summary>
    Idle,
    /// <summary>Un tour tourne.</summary>
    Working,
    /// <summary>Une réponse attend d'être lue.</summary>
    Waiting,
}

/// <summary>Agent à placer : une conversation et les sous-agents qu'elle fait travailler.</summary>
public sealed record OfficeAgent(string Id, OfficeAgentState State, DateTimeOffset Updated)
{
    public IReadOnlyList<string> Helpers { get; init; } = [];
}

/// <summary>Projet à placer : il occupe une pièce.</summary>
public sealed record OfficeProject(string Key, IReadOnlyList<OfficeAgent> Agents);

/// <summary>Rectangle au sol (X vers l'est, Z vers le sud), en mètres.</summary>
public readonly record struct FloorRect(float MinX, float MinZ, float MaxX, float MaxZ)
{
    public float Width => MaxX - MinX;
    public float Depth => MaxZ - MinZ;
    public Vector2 Center => new((MinX + MaxX) / 2, (MinZ + MaxZ) / 2);
    public FloorRect Grow(float by) => new(MinX - by, MinZ - by, MaxX + by, MaxZ + by);
    public bool Contains(float x, float z) => x > MinX && x < MaxX && z > MinZ && z < MaxZ;
    public static FloorRect Around(float x, float z, float width, float depth) =>
        new(x - width / 2, z - depth / 2, x + width / 2, z + depth / 2);
}

public enum OfficeWallKind { Solid, Glass, Window }

/// <summary>Mur parallèle à un axe, entre deux points au sol.</summary>
public readonly record struct OfficeWall(Vector2 From, Vector2 To, OfficeWallKind Kind)
{
    public const float Thickness = 0.14f;
    public bool AlongX => Math.Abs(To.Y - From.Y) < 0.001f;
    public float Length => Vector2.Distance(From, To);
    public FloorRect Footprint => new FloorRect(Math.Min(From.X, To.X), Math.Min(From.Y, To.Y), Math.Max(From.X, To.X), Math.Max(From.Y, To.Y)).Grow(Thickness / 2);
}

public enum OfficeFurniture { Sofa, CoffeeTable, Plant, Reception, CoffeeBar }

public readonly record struct OfficeItem(OfficeFurniture Kind, Vector2 Position, float Yaw, FloorRect Footprint);

/// <summary>Poste de travail. <see cref="Yaw"/> est la direction du regard de la personne assise (0 : sud).</summary>
public sealed record OfficeSeat(int Index, Vector2 Chair, float Yaw, OfficeAgent? Agent)
{
    public const int MaxHelpers = 3;
    public Vector2 Forward => new(MathF.Sin(Yaw), MathF.Cos(Yaw));
    public Vector2 Desk => Chair + Forward * 0.78f;
    public FloorRect DeskFootprint => FloorRect.Around(Desk.X, Desk.Y, 1.7f, 0.8f);

    /// <summary>Place d'un sous-agent : debout autour du poste, sans gêner l'écran.</summary>
    public Vector2 HelperPosition(int index)
    {
        var right = new Vector2(-Forward.Y, Forward.X);
        return index switch
        {
            0 => Chair + right * 0.98f + Forward * 0.1f,
            1 => Chair - right * 0.98f + Forward * 0.1f,
            _ => Chair - right * 0.70f - Forward * 0.72f, // l'autre côté est laissé au visiteur
        };
    }
}

public sealed record OfficeRoom(string Key, FloorRect Area, bool North, Vector2 Door, IReadOnlyList<OfficeSeat> Seats)
{
    /// <summary>Conversations du projet sans poste, faute de place.</summary>
    public int HiddenAgents { get; init; }
}

/// <summary>Bâtiment complet : hall à l'ouest, couloir central, une pièce par projet de part et d'autre.</summary>
public sealed record OfficePlan(FloorRect Building, FloorRect Hall, IReadOnlyList<OfficeRoom> Rooms, IReadOnlyList<FloorRect> Lounges,
    IReadOnlyList<OfficeWall> Walls, IReadOnlyList<OfficeItem> Items, int HiddenProjects)
{
    /// <summary>Arrivée, dans le hall, face au couloir.</summary>
    public Vector2 Entrance => new(Hall.MinX + 2.6f, 0);

    /// <summary>Obstacles au sol : murs, bureaux, mobilier.</summary>
    public IReadOnlyList<FloorRect> Obstacles { get; } =
    [
        .. Walls.Select(w => w.Footprint),
        .. Rooms.SelectMany(r => r.Seats).Select(s => s.DeskFootprint),
        .. Rooms.SelectMany(r => r.Seats).Where(s => s.Agent is not null).Select(s => FloorRect.Around(s.Chair.X, s.Chair.Y, 0.5f, 0.5f)),
        .. Items.Select(i => i.Footprint),
    ];

    public (OfficeRoom Room, OfficeSeat Seat)? Find(string agentId)
    {
        foreach (var room in Rooms)
            foreach (var seat in room.Seats)
                if (seat.Agent?.Id == agentId) return (room, seat);
        return null;
    }

    public OfficeRoom? RoomAt(Vector2 position) => Rooms.FirstOrDefault(r => r.Area.Contains(position.X, position.Y));

    /// <summary>Vrai si aucun mur plein ne sépare deux points (les vitres laissent voir).</summary>
    public bool CanSee(Vector2 from, Vector2 to)
    {
        foreach (var wall in Walls)
            if (wall.Kind == OfficeWallKind.Solid && Crosses(from, to, wall.Footprint)) return false;
        return true;
    }

    /// <summary>Déplace une personne en glissant le long des obstacles.</summary>
    public Vector2 Move(Vector2 from, Vector2 by, float radius = 0.28f)
    {
        // Des pas courts empêchent de traverser un mur quand une image tarde.
        var steps = Math.Max(1, (int)MathF.Ceiling(by.Length() / 0.1f));
        var step = by / steps;
        var at = from;
        for (var i = 0; i < steps; i++)
        {
            if (IsFree(new Vector2(at.X + step.X, at.Y), at, radius)) at.X += step.X;
            if (IsFree(new Vector2(at.X, at.Y + step.Y), at, radius)) at.Y += step.Y;
        }
        return at;
    }

    // Un obstacle apparu sur place (nouveau poste) ne doit pas immobiliser : on peut toujours en sortir.
    private bool IsFree(Vector2 to, Vector2 from, float radius)
    {
        foreach (var obstacle in Obstacles)
        {
            var grown = obstacle.Grow(radius);
            if (grown.Contains(to.X, to.Y) && !grown.Contains(from.X, from.Y)) return false;
        }
        return true;
    }

    private static bool Crosses(Vector2 a, Vector2 b, FloorRect r)
    {
        float enter = 0, exit = 1;
        return Clip(a.X, b.X - a.X, r.MinX, r.MaxX, ref enter, ref exit) && Clip(a.Y, b.Y - a.Y, r.MinZ, r.MaxZ, ref enter, ref exit);
    }

    internal static bool Clip(float origin, float direction, float min, float max, ref float enter, ref float exit)
    {
        if (Math.Abs(direction) < 1e-6f) return origin >= min && origin <= max;
        var a = (min - origin) / direction;
        var b = (max - origin) / direction;
        if (a > b) (a, b) = (b, a);
        enter = Math.Max(enter, a);
        exit = Math.Min(exit, b);
        return enter <= exit;
    }

    /// <summary>Poste occupé visé par un rayon ; <paramref name="throughWalls"/> pour la vue de dessus, où les murs sont coupés.</summary>
    public OfficeSeat? Pick(Vector3 origin, Vector3 direction, bool throughWalls)
    {
        OfficeSeat? best = null;
        var nearest = float.MaxValue;
        foreach (var seat in Rooms.SelectMany(r => r.Seats))
        {
            if (seat.Agent is null) continue;
            float enter = 0, exit = 200;
            if (!Clip(origin.X, direction.X, seat.Chair.X - 0.5f, seat.Chair.X + 0.5f, ref enter, ref exit)
                || !Clip(origin.Y, direction.Y, 0, 1.65f, ref enter, ref exit)
                || !Clip(origin.Z, direction.Z, seat.Chair.Y - 0.5f, seat.Chair.Y + 0.5f, ref enter, ref exit)
                || enter >= nearest) continue;
            if (!throughWalls && !CanSee(new Vector2(origin.X, origin.Z), seat.Chair)) continue;
            nearest = enter;
            best = seat;
        }
        return best;
    }
}

/// <summary>
/// Attribue les pièces et les postes. Une conversation garde sa place tant qu'elle est affichée, et une pièce ne rétrécit
/// pas : l'activité des agents ne fait pas bouger le bâtiment autour de la personne qui s'y promène.
/// </summary>
public sealed class OfficePlanner
{
    public const int MaxRooms = 16;
    public const int MaxSeats = 12;
    public const float CorridorHalf = 1.7f;
    public const float RoomDepth = 7.8f;
    public const float HallWidth = 9f;
    private const float SeatPitch = 2.9f;
    private const float DoorHalf = 0.75f;

    private readonly Dictionary<string, string?[]> _seats = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    public OfficePlan Update(IReadOnlyList<OfficeProject> projects)
    {
        var occupied = projects.Where(p => p.Agents.Count > 0).ToList();
        var byKey = occupied.ToDictionary(p => p.Key, StringComparer.Ordinal);
        foreach (var gone in _order.Where(k => !byKey.ContainsKey(k)).ToList()) Release(gone);
        // Une pièce est prise au projet le moins actif seulement si un projet qui travaille n'en a pas.
        foreach (var project in occupied.Where(p => !_seats.ContainsKey(p.Key)).OrderByDescending(Rank))
        {
            if (_order.Count >= MaxRooms)
            {
                var least = _order.MinBy(k => Rank(byKey[k]))!;
                if (Rank(byKey[least]).Item1 >= Rank(project).Item1) continue;
                Release(least);
            }
            _seats[project.Key] = [];
            _order.Add(project.Key);
        }
        // À la première ouverture, les pièces suivent l'ordre de la liste des conversations ; ensuite l'ordre ne change plus.
        if (!_arranged)
        {
            var rank = occupied.Select((p, i) => (p.Key, i)).ToDictionary(x => x.Key, x => x.i, StringComparer.Ordinal);
            _order.Sort((a, b) => rank[a].CompareTo(rank[b]));
            _arranged = _order.Count > 0;
        }
        foreach (var key in _order) _seats[key] = AssignSeats(_seats[key], byKey[key].Agents);
        return Build([.. _order.Select(k => byKey[k])], occupied.Count - _order.Count);
    }

    private bool _arranged;

    private void Release(string key)
    {
        _order.Remove(key);
        _seats.Remove(key);
    }

    private static (int, DateTimeOffset) Rank(OfficeProject p) => (p.Agents.Max(a => Priority(a.State)), p.Agents.Max(a => a.Updated));
    private static int Priority(OfficeAgentState state) => state switch { OfficeAgentState.Working => 2, OfficeAgentState.Waiting => 1, _ => 0 };

    private static string?[] AssignSeats(string?[] seats, IReadOnlyList<OfficeAgent> agents)
    {
        var known = agents.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var next = seats.Select(id => id is not null && known.ContainsKey(id) ? id : null).ToList();
        foreach (var agent in agents.Where(a => !next.Contains(a.Id)).OrderByDescending(a => Priority(a.State)).ThenByDescending(a => a.Updated))
        {
            var free = next.IndexOf(null);
            if (free >= 0) next[free] = agent.Id;
            else if (next.Count < MaxSeats) next.Add(agent.Id);
            else
            {
                var least = next.MinBy(id => (Priority(known[id!].State), known[id!].Updated))!;
                if (Priority(known[least].State) >= Priority(agent.State)) continue;
                next[next.IndexOf(least)] = agent.Id;
            }
        }
        // Deux rangées : nombre pair de postes.
        while (next.Count < 2 || next.Count % 2 != 0) next.Add(null);
        return [.. next];
    }

    private OfficePlan Build(IReadOnlyList<OfficeProject> projects, int hiddenProjects)
    {
        const float outer = CorridorHalf + RoomDepth;
        float north = HallWidth, south = HallWidth;
        var slots = new List<(OfficeProject Project, bool North, float From, float To)>();
        foreach (var project in projects)
        {
            var width = Math.Max(5f, _seats[project.Key].Length / 2 * SeatPitch + 0.9f);
            var toNorth = north <= south;
            var from = toNorth ? north : south;
            slots.Add((project, toNorth, from, from + width));
            if (toNorth) north += width; else south += width;
        }

        var end = Math.Max(north, south);
        var lounges = new List<FloorRect>();
        foreach (var isNorth in new[] { true, false })
        {
            var side = isNorth ? north : south;
            if (end - side < 0.01f) continue;
            var last = slots.FindLastIndex(s => s.North == isNorth);
            // Un reste trop étroit agrandit la dernière pièce ; sinon il devient un salon ouvert sur le couloir.
            if (end - side < 3.6f && last >= 0) slots[last] = slots[last] with { To = end };
            else lounges.Add(isNorth ? new(side, -outer, end, -CorridorHalf) : new(side, CorridorHalf, end, outer));
        }

        var building = new FloorRect(0, -outer, end, outer);
        var hall = new FloorRect(0, -outer, HallWidth, outer);
        var walls = new List<OfficeWall>
        {
            new(new(0, -outer), new(end, -outer), OfficeWallKind.Window),
            new(new(0, outer), new(end, outer), OfficeWallKind.Window),
            new(new(0, -outer), new(0, outer), OfficeWallKind.Window),
            new(new(end, -outer), new(end, outer), OfficeWallKind.Window),
        };
        var rooms = new List<OfficeRoom>();
        foreach (var (project, isNorth, from, to) in slots)
        {
            var sign = isNorth ? -1f : 1f;
            var near = sign * CorridorHalf;
            var far = sign * outer;
            var door = new Vector2((from + to) / 2, near);
            if (from <= HallWidth) walls.Add(new(new(from, near), new(from, far), OfficeWallKind.Solid));
            if (to < end - 0.01f) walls.Add(new(new(to, near), new(to, far), OfficeWallKind.Solid));
            walls.Add(new(new(from, near), new(door.X - DoorHalf, near), OfficeWallKind.Glass));
            walls.Add(new(new(door.X + DoorHalf, near), new(to, near), OfficeWallKind.Glass));

            var agents = project.Agents.ToDictionary(a => a.Id, StringComparer.Ordinal);
            var ids = _seats[project.Key];
            var columns = ids.Length / 2;
            var margin = (to - from - columns * SeatPitch) / 2;
            var seats = new List<OfficeSeat>(ids.Length);
            for (var i = 0; i < ids.Length; i++)
            {
                // Dos au couloir : en entrant, on voit les écrans par-dessus les épaules.
                var x = from + margin + (i / 2 + 0.5f) * SeatPitch;
                var z = near + sign * (i % 2 == 0 ? 2.5f : 5.7f);
                seats.Add(new OfficeSeat(i, new Vector2(x, z), isNorth ? MathF.PI : 0, ids[i] is { } id ? agents[id] : null));
            }
            rooms.Add(new OfficeRoom(project.Key, new(from, Math.Min(near, far), to, Math.Max(near, far)), isNorth, door, seats)
            {
                HiddenAgents = project.Agents.Count - ids.Count(id => id is not null),
            });
        }
        return new OfficePlan(building, hall, rooms, lounges, walls, Furnish(rooms, lounges, outer), hiddenProjects);
    }

    private static List<OfficeItem> Furnish(IReadOnlyList<OfficeRoom> rooms, IReadOnlyList<FloorRect> lounges, float outer)
    {
        var items = new List<OfficeItem>();
        void Add(OfficeFurniture kind, float x, float z, float yaw, float width, float depth) =>
            items.Add(new(kind, new(x, z), yaw, FloorRect.Around(x, z, width, depth)));
        void Plant(float x, float z) => Add(OfficeFurniture.Plant, x, z, x * 1.7f + z, 0.5f, 0.5f);

        Add(OfficeFurniture.Reception, 5.6f, -4.4f, 0, 2.8f, 0.8f);
        Add(OfficeFurniture.CoffeeBar, 5.4f, -outer + 0.55f, 0, 3.2f, 0.7f);
        Add(OfficeFurniture.Sofa, 4.4f, outer - 1.1f, MathF.PI, 2.3f, 0.95f);
        Add(OfficeFurniture.Sofa, 4.4f, outer - 4.6f, 0, 2.3f, 0.95f);
        Add(OfficeFurniture.CoffeeTable, 4.4f, outer - 2.85f, 0, 1.2f, 0.65f);
        Plant(0.8f, -outer + 0.8f); Plant(0.8f, outer - 0.8f); Plant(HallWidth - 0.7f, -2.6f); Plant(HallWidth - 0.7f, 2.6f);
        foreach (var area in lounges)
        {
            var c = area.Center;
            var inward = c.Y < 0 ? 0 : MathF.PI;
            var wall = c.Y < 0 ? area.MinZ + 1.1f : area.MaxZ - 1.1f;
            var sign = c.Y < 0 ? 1 : -1;
            Add(OfficeFurniture.Sofa, c.X, wall, inward, 2.3f, 0.95f);
            Add(OfficeFurniture.CoffeeTable, c.X, wall + sign * 1.6f, 0, 1.2f, 0.65f);
            Plant(area.MinX + 0.7f, wall); Plant(area.MaxX - 0.7f, wall);
        }
        foreach (var room in rooms)
        {
            var z = room.North ? room.Area.MaxZ - 0.55f : room.Area.MinZ + 0.55f;
            Plant(room.Area.MinX + 0.55f, z);
        }
        return items;
    }
}
