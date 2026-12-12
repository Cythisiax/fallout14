// #Cythisiax Added - the shared half of brace mode, stops movement and tightens the gun spread
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Shared._Misfits.Robot.SentryBot.Brace;

/// <summary>
/// Runs on both sides so the client can predict that the bot is rooted and shoots tighter.
/// The timers and the reflect change live in the server system.
/// </summary>
public sealed class SharedSentryBotBraceSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotBraceComponent, UpdateCanMoveEvent>(OnUpdateCanMove);
        SubscribeLocalEvent<SentryBotBraceComponent, GunRefreshModifiersEvent>(OnGunRefresh);
    }

    private void OnUpdateCanMove(EntityUid uid, SentryBotBraceComponent comp, UpdateCanMoveEvent args)
    {
        // Rooted for the whole cycle, including the bracing and unbracing waits
        if (comp.State != SentryBotBraceState.Idle)
            args.Cancel();
    }

    private void OnGunRefresh(Entity<SentryBotBraceComponent> ent, ref GunRefreshModifiersEvent args)
    {
        if (ent.Comp.State != SentryBotBraceState.Braced)
            return;

        var mult = ent.Comp.SpreadMultiplier;
        args.MinAngle = new Angle(args.MinAngle.Theta * mult);
        args.MaxAngle = new Angle(args.MaxAngle.Theta * mult);
        args.AngleIncrease = new Angle(args.AngleIncrease.Theta * mult);
    }
}
