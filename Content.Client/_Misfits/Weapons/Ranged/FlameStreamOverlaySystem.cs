// #Cythisiax Added - draws flamer fire as one flowing jet instead of a row of fireballs
// every flame projectile is still a real projectile doing the damage, we just hide its sprite and thread a ribbon
// of shader fire from the nozzle through all of one shooter's live beads, newest to oldest, so the stream bends
// and lags when you sweep and breaks off when you let go

using System.Numerics;
using Content.Shared._Misfits.Weapons.Ranged;
using Content.Shared._Misfits.Weapons.Ranged.Flamer;
using Content.Shared.Hands.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Weapons.Ranged;

public sealed class FlameStreamOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    // when the client first saw each bead, used for how old it is
    private readonly Dictionary<EntityUid, float> _born = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FlameStreamParticleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<FlameStreamParticleComponent, ComponentShutdown>(OnShutdown);
        _overlay.AddOverlay(new FlameStreamOverlay(EntityManager, _timing, _born));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<FlameStreamOverlay>();
        _born.Clear();
    }

    private void OnStartup(Entity<FlameStreamParticleComponent> ent, ref ComponentStartup args)
    {
        _born[ent.Owner] = (float) _timing.RealTime.TotalSeconds;

        // the old fireball sprite is hidden, the stream is drawn instead
        _sprite.SetVisible(ent.Owner, false);
    }

    private void OnShutdown(Entity<FlameStreamParticleComponent> ent, ref ComponentShutdown args)
    {
        _born.Remove(ent.Owner);
    }
}

internal sealed class FlameStreamOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> StreamShader = "FlameStream";

    // the stream only hooks onto the nozzle while beads keep coming, after this it breaks off and flies
    private const float AttachTime = 0.2f;

    // how many little steps each gap between beads gets so the curve is smooth
    private const int SubSteps = 4;

    private const int MaxVerts = 6 * 1024;

    private readonly IEntityManager _entMan;
    private readonly IGameTiming _timing;
    private readonly Dictionary<EntityUid, float> _born;
    private readonly SharedTransformSystem _xform;
    private readonly MuzzleTipSystem _muzzleTip;
    private readonly IEyeManager _eye;

    private readonly Dictionary<string, ShaderInstance> _shaders = new();
    private readonly Dictionary<EntityUid, List<Bead>> _groups = new();
    private readonly List<List<Bead>> _spareLists = new();
    private readonly List<Vector2> _pts = new();
    private readonly List<float> _ages = new();
    private readonly List<Sample> _samples = new();
    private readonly DrawVertexUV2DColor[] _verts = new DrawVertexUV2DColor[MaxVerts];
    private int _vertCount;

    private struct Bead
    {
        public Vector2 Pos;
        public Vector2 Vel;
        public float Age;        // 0 to 1 through its life
        public float Seconds;    // how long it has been flying
        public float Width;
        public string Palette;
    }

    private struct Sample
    {
        public Vector2 Pos;
        public float Age;
        public float Dist;       // how far along the stream from the nozzle
        public float Cap;        // 1 at the rounded tail end
    }

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public FlameStreamOverlay(IEntityManager entMan, IGameTiming timing, Dictionary<EntityUid, float> born)
    {
        _entMan = entMan;
        _timing = timing;
        _born = born;
        _xform = entMan.System<SharedTransformSystem>();
        _muzzleTip = entMan.System<MuzzleTipSystem>();
        _eye = IoCManager.Resolve<IEyeManager>();
        ZIndex = 105;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_born.Count == 0)
            return;

        var now = (float) _timing.RealTime.TotalSeconds;
        var view = args.WorldAABB.Enlarged(12f);

        foreach (var list in _groups.Values)
        {
            list.Clear();
            _spareLists.Add(list);
        }

        _groups.Clear();

        // gather every bead on this map, grouped by who shot it
        var query = _entMan.EntityQueryEnumerator<FlameStreamParticleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var look, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var pos = _xform.GetWorldPosition(xform);
            if (!view.Contains(pos))
                continue;

            var life = 0.5f;
            if (_entMan.TryGetComponent(uid, out TimedDespawnComponent? despawn))
                life = MathF.Max(despawn.Lifetime, 0.05f);

            var seconds = 0f;
            if (_born.TryGetValue(uid, out var born))
                seconds = MathF.Max(now - born, 0f);
            var age = Math.Clamp(seconds / life, 0f, 1f);

            var vel = Vector2.Zero;
            if (_entMan.TryGetComponent(uid, out PhysicsComponent? body))
                vel = body.LinearVelocity;

            var key = uid;
            if (_entMan.TryGetComponent(uid, out ProjectileComponent? proj) && proj.Shooter is { } shooter && _entMan.EntityExists(shooter))
                key = shooter;

            if (!_groups.TryGetValue(key, out var group))
            {
                if (_spareLists.Count > 0)
                {
                    group = _spareLists[^1];
                    _spareLists.RemoveAt(_spareLists.Count - 1);
                }
                else
                {
                    group = new List<Bead>();
                }

                _groups[key] = group;
            }

            group.Add(new Bead
            {
                Pos = pos,
                Vel = vel,
                Age = age,
                Seconds = seconds,
                Width = look.Width,
                Palette = look.Palette,
            });
        }

        if (_groups.Count == 0)
            return;

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        var eyeRot = _eye.CurrentEye.Rotation;

        foreach (var (shooter, beads) in _groups)
        {
            if (beads.Count == 0)
                continue;

            // newest first so the chain runs from the nozzle outward
            beads.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));

            BuildChain(shooter, beads, eyeRot);
            if (_pts.Count < 2)
                continue;

            BuildSamples(beads[0].Width);

            var shader = GetShader(beads[0].Palette);
            handle.UseShader(shader);
            EmitRibbon(handle, beads[0].Width);
        }

        handle.UseShader(null);
    }

    private void BuildChain(EntityUid shooter, List<Bead> beads, Angle eyeRot)
    {
        _pts.Clear();
        _ages.Clear();

        var newest = beads[0];

        // still firing, so hook the start of the stream onto the nozzle
        if (newest.Seconds < AttachTime && _entMan.TryGetComponent(shooter, out TransformComponent? sx))
        {
            var shooterPos = _xform.GetWorldPosition(sx);
            var toBead = newest.Pos - shooterPos;
            var aim = toBead.LengthSquared() > 0.0001f ? toBead.ToAngle() : newest.Vel.ToAngle();

            Vector2 nozzle;
            if (_entMan.TryGetComponent(shooter, out HandsComponent? hands) &&
                hands.ActiveHandEntity is { } gun && _entMan.HasComponent<GunComponent>(gun) &&
                _muzzleTip.TryGetTip(gun, aim, eyeRot, out _, out var tip, out _, out _))
            {
                nozzle = shooterPos + tip;
            }
            else
            {
                nozzle = shooterPos + aim.ToVec() * 0.45f;
            }

            _pts.Add(nozzle);
            _ages.Add(0f);
        }

        foreach (var bead in beads)
        {
            _pts.Add(bead.Pos);
            _ages.Add(bead.Age);
        }

        // a lone bead that broke off gets a short tail behind it along its flight
        if (_pts.Count == 1)
        {
            var dir = newest.Vel.LengthSquared() > 0.0001f ? Vector2.Normalize(newest.Vel) : Vector2.UnitX;
            _pts.Insert(0, newest.Pos - dir * 0.6f);
            _ages.Insert(0, newest.Age);
        }

        // soften the zigzag the spread puts in the beads
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 1; i < _pts.Count - 1; i++)
            {
                _pts[i] = _pts[i - 1] * 0.25f + _pts[i] * 0.5f + _pts[i + 1] * 0.25f;
            }
        }
    }

    private void BuildSamples(float widthScale)
    {
        _samples.Clear();
        var dist = 0f;
        var last = _pts[0];

        for (var i = 0; i < _pts.Count - 1; i++)
        {
            var p0 = _pts[Math.Max(i - 1, 0)];
            var p1 = _pts[i];
            var p2 = _pts[i + 1];
            var p3 = _pts[Math.Min(i + 2, _pts.Count - 1)];

            for (var k = 0; k < SubSteps; k++)
            {
                var t = k / (float) SubSteps;
                var pos = CatmullRom(p0, p1, p2, p3, t);
                dist += (pos - last).Length();
                last = pos;

                _samples.Add(new Sample
                {
                    Pos = pos,
                    Age = _ages[i] + (_ages[i + 1] - _ages[i]) * t,
                    Dist = dist,
                });
            }
        }

        var end = _pts[^1];
        dist += (end - last).Length();
        _samples.Add(new Sample { Pos = end, Age = _ages[^1], Dist = dist });

        // round billowing cap past the last bead
        var n = _samples.Count;
        var tail = _samples[n - 1].Pos - _samples[n - 2].Pos;
        tail = tail.LengthSquared() > 0.00001f ? Vector2.Normalize(tail) : Vector2.UnitX;
        var endWidth = Width(dist, _ages[^1], widthScale);
        _samples.Add(new Sample
        {
            Pos = end + tail * endWidth * 1.1f,
            Age = _ages[^1],
            Dist = dist + endWidth * 1.1f,
            Cap = 1f,
        });
    }

    // thin at the nozzle, spreads out quickly, and swells as it gets old
    private static float Width(float dist, float age, float scale)
    {
        var spread = Math.Clamp(dist / 3f, 0f, 1f);
        spread = spread * (2f - spread);
        return (0.08f + 0.5f * spread) * (1f + 0.45f * age) * scale;
    }

    private void EmitRibbon(DrawingHandleWorld handle, float widthScale)
    {
        _vertCount = 0;

        for (var i = 0; i < _samples.Count - 1; i++)
        {
            var a = _samples[i];
            var b = _samples[i + 1];

            var na = Normal(i);
            var nb = Normal(i + 1);

            var wa = Width(a.Dist, a.Age, widthScale) * (1f - a.Cap * 0.2f);
            var wb = Width(b.Dist, b.Age, widthScale) * (1f - b.Cap * 0.2f);

            var aL = Vert(a.Pos + na * wa, a, 1f, wa);
            var aR = Vert(a.Pos - na * wa, a, -1f, wa);
            var bL = Vert(b.Pos + nb * wb, b, 1f, wb);
            var bR = Vert(b.Pos - nb * wb, b, -1f, wb);

            if (_vertCount + 6 > _verts.Length)
                Flush(handle);

            _verts[_vertCount++] = aL;
            _verts[_vertCount++] = aR;
            _verts[_vertCount++] = bR;
            _verts[_vertCount++] = aL;
            _verts[_vertCount++] = bR;
            _verts[_vertCount++] = bL;
        }

        Flush(handle);
    }

    private Vector2 Normal(int i)
    {
        var prev = _samples[Math.Max(i - 1, 0)].Pos;
        var next = _samples[Math.Min(i + 1, _samples.Count - 1)].Pos;
        var dir = next - prev;
        if (dir.LengthSquared() < 0.000001f)
            return Vector2.UnitY;

        dir = Vector2.Normalize(dir);
        return new Vector2(-dir.Y, dir.X);
    }

    private static DrawVertexUV2DColor Vert(Vector2 pos, Sample s, float side, float width)
    {
        // uv is how far along and which side, the colour carries age, width and the tail cap
        // the engine treats vertex colours as srgb so we pre encode them to land exact in the shader
        return new DrawVertexUV2DColor
        {
            Position = pos,
            UV = new Vector2(s.Dist, side),
            UV2 = pos,
            Color = Color.ToSrgb(new Color(Math.Clamp(s.Age, 0f, 1f), Math.Clamp(width / 1.5f, 0f, 1f), s.Cap, 1f)),
        };
    }

    private void Flush(DrawingHandleWorld handle)
    {
        if (_vertCount == 0)
            return;

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White,
            new ReadOnlySpan<DrawVertexUV2DColor>(_verts, 0, _vertCount));
        _vertCount = 0;
    }

    private ShaderInstance GetShader(string palette)
    {
        if (_shaders.TryGetValue(palette, out var shader))
            return shader;

        shader = IoCManager.Resolve<IPrototypeManager>().Index(StreamShader).InstanceUnique();

        // hot core, bright, mid, dim edge, then the smoke it turns into
        var (hot, bright, mid, dim) = palette switch
        {
            "green" => (new Vector3(0.9f, 1f, 0.85f), new Vector3(0.55f, 1f, 0.55f), new Vector3(0.2f, 0.85f, 0.35f), new Vector3(0.08f, 0.45f, 0.18f)),
            "blue" => (new Vector3(0.9f, 0.97f, 1f), new Vector3(0.55f, 0.8f, 1f), new Vector3(0.25f, 0.5f, 1f), new Vector3(0.1f, 0.2f, 0.6f)),
            _ => (new Vector3(1f, 0.97f, 0.75f), new Vector3(1f, 0.8f, 0.25f), new Vector3(1f, 0.48f, 0.08f), new Vector3(0.75f, 0.18f, 0.05f)),
        };

        shader.SetParameter("hotColor", hot);
        shader.SetParameter("brightColor", bright);
        shader.SetParameter("midColor", mid);
        shader.SetParameter("dimColor", dim);
        shader.SetParameter("smokeColor", new Vector3(0.16f, 0.14f, 0.13f));
        _shaders[palette] = shader;
        return shader;
    }

    private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}
