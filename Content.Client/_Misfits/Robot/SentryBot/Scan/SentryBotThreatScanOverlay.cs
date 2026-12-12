// #Cythisiax Added - draws a growing ring from the scanning bot and red rings on each hidden mob it found

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Robot.SentryBot.Scan;

internal sealed class SentryBotThreatScanOverlay : Overlay
{
    private readonly IEntityManager _entMan;
    private readonly IGameTiming _timing;
    private readonly SharedTransformSystem _transform;
    private readonly NetEntity _origin;
    private readonly List<NetEntity> _contacts;
    private readonly TimeSpan _start;
    private readonly TimeSpan _end;
    private readonly float _range;

    // how long the outgoing ring takes to reach full size
    private const float RingSeconds = 0.8f;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public bool Expired => _timing.RealTime >= _end;

    public SentryBotThreatScanOverlay(
        IEntityManager entMan,
        IGameTiming timing,
        SharedTransformSystem transform,
        NetEntity origin,
        List<NetEntity> contacts,
        float seconds,
        float range)
    {
        _entMan = entMan;
        _timing = timing;
        _transform = transform;
        _origin = origin;
        _contacts = contacts;
        _start = timing.RealTime;
        _end = _start + TimeSpan.FromSeconds(seconds);
        _range = range;

        ZIndex = 200;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = _timing.RealTime;
        if (now >= _end)
            return;

        var elapsed = (float) (now - _start).TotalSeconds;
        var total = (float) (_end - _start).TotalSeconds;
        var handle = args.WorldHandle;

        // outgoing ring from the bot
        if (elapsed < RingSeconds && _entMan.TryGetEntity(_origin, out var originUid)
            && _entMan.EntityExists(originUid.Value))
        {
            var originPos = _transform.GetMapCoordinates(originUid.Value);
            if (originPos.MapId == args.MapId)
            {
                var t = elapsed / RingSeconds;
                var ringColor = new Color(1f, 0.2f, 0.2f, 1f - t);
                handle.DrawCircle(originPos.Position, _range * t, ringColor, false);
            }
        }

        // fade out over the last second
        var fade = MathF.Min(1f, (total - elapsed) / 1f);
        // gentle throb so the marks catch the eye
        var pulse = 0.5f + 0.5f * MathF.Sin(elapsed * 8f);

        foreach (var contact in _contacts)
        {
            if (!_entMan.TryGetEntity(contact, out var uid) || !_entMan.EntityExists(uid.Value))
                continue;

            var pos = _transform.GetMapCoordinates(uid.Value);
            if (pos.MapId != args.MapId)
                continue;

            var radius = 0.55f + 0.1f * pulse;
            handle.DrawCircle(pos.Position, radius, new Color(1f, 0.1f, 0.1f, 0.25f * fade), true);
            handle.DrawCircle(pos.Position, radius, new Color(1f, 0.2f, 0.2f, fade), false);
            handle.DrawCircle(pos.Position, radius + 0.15f, new Color(1f, 0.6f, 0.2f, 0.7f * fade), false);
        }
    }
}
