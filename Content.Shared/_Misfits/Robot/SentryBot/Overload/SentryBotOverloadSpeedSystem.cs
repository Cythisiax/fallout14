// #Cythisiax Added - the speed boost during a last stand overload, run on both sides so movement does not stutter

using Content.Shared.Movement.Systems;

namespace Content.Shared._Misfits.Robot.SentryBot.Overload;

/// <summary>
/// An overloaded sentry bot moves faster so it can charge at the enemy before it blows.
/// </summary>
public sealed class SentryBotOverloadSpeedSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SentryBotOverloadedComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnRefreshSpeed(EntityUid uid, SentryBotOverloadedComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        var mult = 2f;
        if (TryComp<SentryBotLastStandComponent>(uid, out var last))
            mult = last.SpeedMultiplier;

        args.ModifySpeed(mult, mult);
    }
}
