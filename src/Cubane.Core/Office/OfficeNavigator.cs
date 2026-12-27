using System.Numerics;

namespace Cubane.Core.Office;

public enum OfficeViewMode { Walk, Overview }

/// <summary>
/// Point de vue dans le bâtiment : à pied, à hauteur d'yeux, ou au-dessus du plan. Les passages de l'un à l'autre et
/// les trajets vers un poste sont adoucis, sauf si les animations sont réduites.
/// </summary>
public sealed class OfficeNavigator
{
    public const float EyeHeight = 1.62f;
    private const float WalkSpeed = 3.1f;
    private const float RunSpeed = 6.2f;
    private const float MaxDistance = 160;
    private const float TravelTime = 0.75f;

    private Vector2 _position;
    private float _yaw = MathF.PI / 2;
    private float _pitch = -0.04f;
    private Vector2 _target;
    private float _orbitYaw = MathF.PI;
    private float _orbitPitch = 0.92f;
    private float _distance = 24;
    private Vector2 _velocity;
    private (Vector3 Eye, Vector3 Look) _from;
    private float _fromOverhead = 1;
    private float _travel = 1;

    public bool ReducedMotion { get; set; }
    public OfficeViewMode Mode { get; private set; } = OfficeViewMode.Overview;
    public Vector2 Position => _position;
    public float Distance => _distance;
    public bool IsMoving => _travel < 1 || _velocity.LengthSquared() > 0.0004f;

    /// <summary>Part de vue du dessus (0 : à pied, 1 : au-dessus), pour abaisser les murs pendant la transition.</summary>
    public float Overhead { get; private set; } = 1;

    public Vector3 Eye { get; private set; }
    public Vector3 Forward { get; private set; } = Vector3.UnitX;

    public void Enter(OfficePlan plan, float aspect)
    {
        _position = plan.Entrance;
        _yaw = MathF.PI / 2;
        Fit(plan, aspect);
        Overhead = Mode == OfficeViewMode.Overview ? 1 : 0;
        _travel = 1;
        Refresh();
    }

    /// <summary>Cadre tout le bâtiment dans la vue du dessus.</summary>
    public void Fit(OfficePlan plan, float aspect)
    {
        _target = plan.Building.Center;
        var tangent = MathF.Tan(FieldOfView(OfficeViewMode.Overview) / 2);
        var (f, r) = Axes(_orbitYaw);
        var needed = 10f;
        foreach (var x in new[] { plan.Building.MinX, plan.Building.MaxX })
            foreach (var z in new[] { plan.Building.MinZ, plan.Building.MaxZ })
            {
                // Le coin entre dans la vue quand son écart à l'axe reste sous l'ouverture, à sa profondeur.
                var d = new Vector2(x, z) - _target;
                var ahead = Vector2.Dot(d, f);
                var depth = ahead * MathF.Cos(_orbitPitch);
                needed = Math.Max(needed, Math.Abs(Vector2.Dot(d, r)) / (tangent * aspect * 0.94f) - depth);
                needed = Math.Max(needed, Math.Abs(ahead) * MathF.Sin(_orbitPitch) / (tangent * 0.8f) - depth);
            }
        _distance = Math.Min(needed, MaxDistance);
        // La perspective grandit le bord proche : la visée recule pour laisser autant d'air en haut qu'en bas.
        var half = Math.Abs(Vector2.Dot(new Vector2(plan.Building.Width, plan.Building.Depth), new(Math.Abs(f.X), Math.Abs(f.Y)))) / 2;
        float Height(float ahead) => ahead * MathF.Sin(_orbitPitch) / (_distance + ahead * MathF.Cos(_orbitPitch));
        float low = 0, high = half;
        for (var i = 0; i < 20; i++)
        {
            var back = (low + high) / 2;
            if (Height(half + back) + Height(-half + back) > 0) high = back; else low = back;
        }
        _target -= f * low;
        Refresh();
    }

    public static float FieldOfView(OfficeViewMode mode) => mode == OfficeViewMode.Walk ? 1.12f : 0.72f;
    public float CurrentFieldOfView => float.Lerp(FieldOfView(OfficeViewMode.Walk), FieldOfView(OfficeViewMode.Overview), Overhead);

    public void SetMode(OfficeViewMode mode, OfficePlan plan)
    {
        if (mode == Mode) return;
        BeginTravel();
        Mode = mode;
        if (mode == OfficeViewMode.Overview)
        {
            _target = _position;
            _distance = Math.Min(_distance, 18);
        }
        else if (Blocked(plan, _target)) _position = Nearest(plan, _target);
        else _position = _target;
        Refresh();
    }

    /// <summary>Se rend auprès d'un poste : derrière l'épaule à pied, au-dessus sinon.</summary>
    public void GoTo(OfficeSeat seat, OfficePlan plan)
    {
        BeginTravel();
        if (Mode == OfficeViewMode.Overview)
        {
            _target = seat.Chair;
            _distance = Math.Min(_distance, 9);
        }
        else
        {
            var right = new Vector2(-seat.Forward.Y, seat.Forward.X);
            _position = Nearest(plan, seat.Chair - seat.Forward * 0.72f + right * 0.72f);
            var toScreen = seat.Chair + seat.Forward * 0.95f - _position;
            // L'écran un peu à gauche du centre : la fiche s'affiche à droite.
            _yaw = MathF.Atan2(toScreen.X, toScreen.Y) - 0.16f;
            _pitch = -0.27f;
        }
        Refresh();
    }

    public void Look(float dx, float dy)
    {
        if (Mode == OfficeViewMode.Walk)
        {
            _yaw = Wrap(_yaw - dx);
            _pitch = Math.Clamp(_pitch - dy, -1.2f, 1.1f);
        }
        else
        {
            _orbitYaw = Wrap(_orbitYaw - dx);
            _orbitPitch = Math.Clamp(_orbitPitch + dy, 0.35f, 1.45f);
        }
        Refresh();
    }

    /// <summary>Fait glisser le plan sous le pointeur, en vue du dessus.</summary>
    public void Pan(float right, float forward, OfficePlan plan)
    {
        var (f, r) = Axes(_orbitYaw);
        _target = Clamp(plan, _target + r * right + f * forward);
        Refresh();
    }

    public void Zoom(float steps, OfficePlan plan)
    {
        if (Mode == OfficeViewMode.Overview) _distance = Math.Clamp(_distance * MathF.Pow(0.88f, steps), 4.5f, MaxDistance);
        else _position = plan.Move(_position, Axes(_yaw).Forward * steps * 0.5f);
        Refresh();
    }

    /// <param name="move">X : vers la droite, Y : vers l'avant, entre -1 et 1.</param>
    /// <param name="turn">Rotation au clavier, positive vers la droite.</param>
    public void Update(float seconds, Vector2 move, float turn, bool run, OfficePlan plan)
    {
        seconds = Math.Clamp(seconds, 0, 0.1f);
        if (_travel < 1) _travel = ReducedMotion ? 1 : Math.Min(1, _travel + seconds / TravelTime);
        Overhead = float.Lerp(_fromOverhead, Mode == OfficeViewMode.Overview ? 1 : 0, Ease(_travel));

        if (move.LengthSquared() > 1) move = Vector2.Normalize(move);
        if (turn != 0) Look(turn * seconds * 1.9f, 0);
        var walking = Mode == OfficeViewMode.Walk;
        var speed = walking ? (run ? RunSpeed : WalkSpeed) : _distance * (run ? 1.3f : 0.7f);
        var (f, r) = Axes(walking ? _yaw : _orbitYaw);
        var wanted = (r * move.X + f * move.Y) * speed;
        _velocity = ReducedMotion ? wanted : Vector2.Lerp(_velocity, wanted, 1 - MathF.Exp(-14 * seconds));
        if (wanted == Vector2.Zero && _velocity.LengthSquared() < 0.0004f) _velocity = Vector2.Zero;
        if (walking) _position = plan.Move(_position, _velocity * seconds);
        else _target = Clamp(plan, _target + _velocity * seconds);
        Refresh();
    }

    private void BeginTravel()
    {
        _from = (Eye, Eye + Forward * 6);
        _travel = ReducedMotion ? 1 : 0;
        _fromOverhead = Overhead;
        _velocity = Vector2.Zero;
    }

    private void Refresh()
    {
        Vector3 eye, look;
        if (Mode == OfficeViewMode.Walk)
        {
            var f = Axes(_yaw).Forward;
            eye = new(_position.X, EyeHeight, _position.Y);
            look = new Vector3(f.X * MathF.Cos(_pitch), MathF.Sin(_pitch), f.Y * MathF.Cos(_pitch));
        }
        else
        {
            var f = Axes(_orbitYaw).Forward;
            look = new Vector3(f.X * MathF.Cos(_orbitPitch), -MathF.Sin(_orbitPitch), f.Y * MathF.Cos(_orbitPitch));
            eye = new Vector3(_target.X, 0.6f, _target.Y) - look * _distance;
        }
        if (_travel < 1)
        {
            var t = Ease(_travel);
            var at = Vector3.Lerp(_from.Look, eye + look * 6, t);
            eye = Vector3.Lerp(_from.Eye, eye, t);
            var direction = at - eye;
            if (direction.LengthSquared() > 0.01f) look = Vector3.Normalize(direction);
        }
        Eye = eye;
        Forward = look;
    }

    /// <summary>Direction du rayon passant par un point de la vue (x et y entre -1 et 1, y vers le haut).</summary>
    public Vector3 Ray(float x, float y, float aspect)
    {
        var right = Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
        var up = Vector3.Cross(right, Forward);
        var tangent = MathF.Tan(CurrentFieldOfView / 2);
        return Vector3.Normalize(Forward + right * (x * tangent * aspect) + up * (y * tangent));
    }

    /// <summary>Position d'un point dans la vue : x et y entre -1 et 1, z la distance devant l'œil ; null s'il est derrière.</summary>
    public Vector3? Project(Vector3 point, float aspect)
    {
        var right = Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
        var up = Vector3.Cross(right, Forward);
        var d = point - Eye;
        var depth = Vector3.Dot(d, Forward);
        if (depth < 0.1f) return null;
        var tangent = MathF.Tan(CurrentFieldOfView / 2);
        return new Vector3(Vector3.Dot(d, right) / (depth * tangent * aspect), Vector3.Dot(d, up) / (depth * tangent), depth);
    }

    private static (Vector2 Forward, Vector2 Right) Axes(float yaw)
    {
        var f = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
        return (f, new Vector2(-f.Y, f.X));
    }

    private static Vector2 Clamp(OfficePlan plan, Vector2 p) =>
        new(Math.Clamp(p.X, plan.Building.MinX, plan.Building.MaxX), Math.Clamp(p.Y, plan.Building.MinZ, plan.Building.MaxZ));

    private static bool Blocked(OfficePlan plan, Vector2 p) =>
        !plan.Building.Grow(-0.4f).Contains(p.X, p.Y) || plan.Obstacles.Any(o => o.Grow(0.3f).Contains(p.X, p.Y));

    /// <summary>Emplacement libre le plus proche, cherché en cercles de plus en plus larges.</summary>
    private static Vector2 Nearest(OfficePlan plan, Vector2 p)
    {
        for (var radius = 0f; radius < 6; radius += 0.2f)
            for (var i = 0; i < 16; i++)
            {
                var angle = i * MathF.Tau / 16;
                var candidate = p + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                if (!Blocked(plan, candidate)) return candidate;
            }
        return plan.Entrance;
    }

    private static float Ease(float t) => t * t * (3 - 2 * t);
    private static float Wrap(float angle) => MathF.IEEERemainder(angle, MathF.Tau);
}
