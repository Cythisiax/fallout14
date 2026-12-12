// #Cythisiax Added - takes aim updates from players and stores them so other players see the gun swing

using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Misfits.Weapons.Ranged;

public sealed class GunAimSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;

    // never take more than this many updates a second from one player
    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(0.05);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RequestGunAimEvent>(OnRequestAim);
    }

    private void OnRequestAim(RequestGunAimEvent msg, EntitySessionEventArgs args)
    {
        if (_net.IsClient)
            return;

        if (args.SenderSession.AttachedEntity is not { } ent || TerminatingOrDeleted(ent))
            return;

        // only bother keeping it for things that can hold stuff
        if (!HasComp<Content.Shared.Hands.Components.HandsComponent>(ent))
            return;

        var aim = EnsureComp<GunAimComponent>(ent);
        var now = _timing.CurTime;

        // switching off always goes through so a gun never gets stuck pointing somewhere
        if (msg.Active && now < aim.NextAccept)
            return;

        var angle = msg.Aim.Reduced();
        if (!double.IsFinite(angle.Theta))
            return;

        aim.NextAccept = now + MinGap;

        if (aim.Active == msg.Active && Math.Abs(Angle.ShortestDistance(aim.Aim, angle).Theta) < 0.01)
            return;

        aim.Aim = angle;
        aim.Active = msg.Active;
        Dirty(ent, aim);
    }
}
