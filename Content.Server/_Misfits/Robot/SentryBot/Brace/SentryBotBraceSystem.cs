// #Cythisiax Added - the server half of brace mode, handles the action, the timers and the reflect change
using Content.Server.Chat.Systems;
using Content.Shared._Misfits.Robot;
using Content.Shared._Misfits.Robot.SentryBot.Brace;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.Robot.SentryBot.Brace;

public sealed class SentryBotBraceSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;

    private const string ActionPrototype = "ActionSentryBotBrace";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotBraceComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<SentryBotBraceComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SentryBotBraceComponent, SentryBotBraceToggleEvent>(OnToggle);
        SubscribeLocalEvent<SentryBotBraceComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<SentryBotBraceComponent, KnockedDownEvent>(OnKnockedDown);
    }

    private void OnInit(EntityUid uid, SentryBotBraceComponent comp, ComponentInit args)
    {
        _actions.AddAction(uid, ref comp.ActionEntity, ActionPrototype);
    }

    private void OnShutdown(EntityUid uid, SentryBotBraceComponent comp, ComponentShutdown args)
    {
        // Make sure the reflect chance goes back if the component is pulled off mid brace
        RestoreReflect(uid, comp);
        _actions.RemoveAction(uid, comp.ActionEntity);
    }

    private void OnToggle(EntityUid uid, SentryBotBraceComponent comp, SentryBotBraceToggleEvent args)
    {
        if (args.Handled)
            return;

        // Clicks during the bracing or unbracing wait do nothing
        if (comp.State == SentryBotBraceState.Bracing || comp.State == SentryBotBraceState.Unbracing)
        {
            args.Handled = true;
            return;
        }

        // A dead or knocked down bot cannot brace
        if (_mobState.IsIncapacitated(uid) || HasComp<KnockedDownComponent>(uid))
            return;

        args.Handled = true;

        if (comp.State == SentryBotBraceState.Idle)
        {
            comp.State = SentryBotBraceState.Bracing;
            comp.StateEndTime = _timing.CurTime + TimeSpan.FromSeconds(comp.BraceTime);
            _actions.SetToggled(comp.ActionEntity, true);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("sentrybot-brace-start-emote"),
                InGameICChatType.Emote, ChatTransmitRange.Normal, ignoreActionBlocker: true);
        }
        else
        {
            // Braced, so start letting go. The reflect bonus goes away right away.
            RestoreReflect(uid, comp);
            comp.State = SentryBotBraceState.Unbracing;
            comp.StateEndTime = _timing.CurTime + TimeSpan.FromSeconds(comp.UnbraceTime);
            _gun.RefreshModifiers(uid);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("sentrybot-brace-release-emote"),
                InGameICChatType.Emote, ChatTransmitRange.Normal, ignoreActionBlocker: true);
        }

        Dirty(uid, comp);
        _blocker.UpdateCanMove(uid);
    }

    private void OnMobStateChanged(EntityUid uid, SentryBotBraceComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            DropBrace(uid, comp);
    }

    private void OnKnockedDown(EntityUid uid, SentryBotBraceComponent comp, ref KnockedDownEvent args)
    {
        DropBrace(uid, comp);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Only bots in the middle of bracing or unbracing do any work here
        var query = EntityQueryEnumerator<SentryBotBraceComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.State != SentryBotBraceState.Bracing && comp.State != SentryBotBraceState.Unbracing)
                continue;

            if (_timing.CurTime < comp.StateEndTime)
                continue;

            if (comp.State == SentryBotBraceState.Bracing)
            {
                comp.State = SentryBotBraceState.Braced;
                ApplyReflect(uid, comp);
                _gun.RefreshModifiers(uid);
            }
            else
            {
                comp.State = SentryBotBraceState.Idle;
                _actions.SetToggled(comp.ActionEntity, false);
            }

            Dirty(uid, comp);
            _blocker.UpdateCanMove(uid);
        }
    }

    /// <summary>
    /// Instantly leaves brace mode with no waiting, used when the bot dies or is knocked down.
    /// </summary>
    private void DropBrace(EntityUid uid, SentryBotBraceComponent comp)
    {
        if (comp.State == SentryBotBraceState.Idle)
            return;

        RestoreReflect(uid, comp);
        comp.State = SentryBotBraceState.Idle;
        _actions.SetToggled(comp.ActionEntity, false);
        Dirty(uid, comp);
        _gun.RefreshModifiers(uid);
        _blocker.UpdateCanMove(uid);
    }

    private void ApplyReflect(EntityUid uid, SentryBotBraceComponent comp)
    {
        if (!TryComp<ReflectComponent>(uid, out var reflect))
            return;

        // Only save the original once so a repeat can never overwrite it with the boosted value
        comp.OriginalReflectProb ??= reflect.ReflectProb;
        reflect.ReflectProb = comp.BracedReflectProb;
        Dirty(uid, reflect);
    }

    private void RestoreReflect(EntityUid uid, SentryBotBraceComponent comp)
    {
        if (comp.OriginalReflectProb is not { } original)
            return;

        comp.OriginalReflectProb = null;

        if (TryComp<ReflectComponent>(uid, out var reflect))
        {
            reflect.ReflectProb = original;
            Dirty(uid, reflect);
        }
    }
}
