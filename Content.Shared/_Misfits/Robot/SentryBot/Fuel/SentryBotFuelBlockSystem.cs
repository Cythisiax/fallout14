// #Cythisiax Added - stops the Sentry Bot firing and slows it down while its fusion core is empty
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Shared._Misfits.Robot.SentryBot.Fuel;

public sealed class SentryBotFuelBlockSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotFuelComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<SentryBotFuelComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnAttemptShoot(EntityUid uid, SentryBotFuelComponent comp, ref AttemptShootEvent args)
    {
        if (!comp.Empty)
            return;

        args.Cancelled = true;
        args.Message = Loc.GetString("sentrybot-fuel-cannot-fire");
    }

    private void OnRefreshSpeed(EntityUid uid, SentryBotFuelComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        if (!comp.Empty)
            return;

        args.ModifySpeed(comp.EmptySpeedMultiplier);
    }
}
