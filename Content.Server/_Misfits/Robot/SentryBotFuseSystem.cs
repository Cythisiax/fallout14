// #Cythisiax Added - a Sentry Bot that gets repaired back to life stops its death countdown

using Content.Server.Popups;
using Content.Shared._Misfits.Robot;
using Content.Shared._Misfits.Robot.SentryBot.Overload;
using Content.Shared.Explosion.Components;
using Content.Shared.Mobs;
using Content.Shared.Popups;

namespace Content.Server._Misfits.Robot;

/// <summary>
/// Death starts an 8 second fuse on the Sentry Bot. If someone brings it back before the fuse runs out,
/// this pulls the fuse so the repaired bot does not blow up anyway.
/// </summary>
public sealed class SentryBotFuseSystem : EntitySystem
{
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SentryBotChassisComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnMobStateChanged(Entity<SentryBotChassisComponent> ent, ref MobStateChangedEvent args)
    {
        // a bot that started its own last stand overload keeps counting down even if repaired
        if (args.NewMobState != MobState.Alive || !HasComp<ActiveTimerTriggerComponent>(ent)
            || HasComp<SentryBotOverloadedComponent>(ent))
            return;

        RemComp<ActiveTimerTriggerComponent>(ent);
        _popup.PopupEntity(Loc.GetString("sentrybot-fuse-cancelled"), ent, PopupType.Medium);
    }
}
