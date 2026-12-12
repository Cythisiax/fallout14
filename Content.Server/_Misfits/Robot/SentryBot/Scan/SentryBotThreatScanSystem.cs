// #Cythisiax Added - handles the Sentry Bot threat scan action, finds hidden mobs and tells the right players

using Content.Server.Chat.Systems;
using Content.Shared._Misfits.Robot.SentryBot.Scan;
using Content.Shared.Actions;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.Popups;
using Content.Shared.Stealth.Components;
using Content.Shared.Stealth;
using Robust.Shared.Player;

namespace Content.Server._Misfits.Robot.SentryBot.Scan;

public sealed class SentryBotThreatScanSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    // anything at or under this visibility counts as hidden
    private const float HiddenVisibility = 0.6f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotThreatScanComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<SentryBotThreatScanComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SentryBotThreatScanComponent, SentryBotThreatScanEvent>(OnScan);
    }

    private void OnMapInit(EntityUid uid, SentryBotThreatScanComponent comp, MapInitEvent args)
    {
        _actions.AddAction(uid, ref comp.ActionEntity, "ActionSentryBotThreatScan");
    }

    private void OnShutdown(EntityUid uid, SentryBotThreatScanComponent comp, ComponentShutdown args)
    {
        _actions.RemoveAction(uid, comp.ActionEntity);
    }

    private void OnScan(EntityUid uid, SentryBotThreatScanComponent comp, SentryBotThreatScanEvent args)
    {
        if (args.Handled)
            return;

        // a wrecked bot cannot scan, and the click does not use up the cooldown
        if (_mobState.IsIncapacitated(uid))
            return;

        args.Handled = true;

        var origin = _transform.GetMapCoordinates(uid);
        var rangeSquared = comp.Range * comp.Range;

        var ev = new SentryBotThreatScanPulseEvent
        {
            Origin = GetNetEntity(uid),
            Seconds = comp.RevealSeconds,
            Range = comp.Range,
        };

        // find every hidden mob in range, friends are left out so the count only shows real threats
        var stealthQuery = EntityQueryEnumerator<StealthComponent, TransformComponent>();
        while (stealthQuery.MoveNext(out var target, out var stealth, out var xform))
        {
            if (target == uid || !stealth.Enabled)
                continue;

            if (xform.MapID != origin.MapId)
                continue;

            if (!HasComp<MobStateComponent>(target))
                continue;

            if (_stealth.GetVisibility(target, stealth) > HiddenVisibility)
                continue;

            var pos = _transform.GetMapCoordinates(target, xform);
            if ((pos.Position - origin.Position).LengthSquared() > rangeSquared)
                continue;

            if (TryComp<NpcFactionMemberComponent>(target, out var targetFaction)
                && targetFaction.Factions.Contains(comp.AlliedFaction))
                continue;

            ev.Contacts.Add(GetNetEntity(target));
        }

        // the pilot and any friendly players in range get the marks
        var filter = Filter.Empty();
        if (TryComp<ActorComponent>(uid, out var pilotActor))
            filter.AddPlayer(pilotActor.PlayerSession);

        var friendQuery = EntityQueryEnumerator<NpcFactionMemberComponent, ActorComponent, TransformComponent>();
        while (friendQuery.MoveNext(out var friend, out var faction, out var actor, out var friendXform))
        {
            if (friend == uid || !faction.Factions.Contains(comp.AlliedFaction))
                continue;

            if (friendXform.MapID != origin.MapId)
                continue;

            var friendPos = _transform.GetMapCoordinates(friend, friendXform);
            if ((friendPos.Position - origin.Position).LengthSquared() > rangeSquared)
                continue;

            filter.AddPlayer(actor.PlayerSession);
        }

        // always send it so the ring plays, even when nothing was found
        RaiseNetworkEvent(ev, filter);

        var message = ev.Contacts.Count == 0
            ? Loc.GetString("sentrybot-scan-none")
            : Loc.GetString("sentrybot-scan-contacts", ("count", ev.Contacts.Count));

        _popup.PopupEntity(message, uid, uid, ev.Contacts.Count == 0 ? PopupType.Small : PopupType.MediumCaution);
    }
}
