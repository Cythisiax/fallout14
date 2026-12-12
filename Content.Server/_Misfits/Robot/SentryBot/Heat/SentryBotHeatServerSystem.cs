// #Cythisiax Added - server side heat gauge, cooling, overheat lockout and venting for Sentry Bots
// Replaces the old ammo runs dry then refill overheat. The ammo provider is kept full after every
// shot so heat is the only real limit on the gun.

using Content.Server.Fluids.EntitySystems;
using Content.Shared._Misfits.Robot;
using Content.Shared._Misfits.Robot.SentryBot.Heat;
using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared.Chemistry.Components;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems; // #Cythisiax Fixed - GunShotEvent lives here
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.Robot.SentryBot.Heat;

public sealed class SentryBotHeatServerSystem : EntitySystem
{
    // Swap this one line to change the look of the vent cloud.
    private static readonly EntProtoId SteamProto = "SentryBotSteam";
    private static readonly ProtoId<AlertPrototype> HeatAlert = "SentryBotHeat";
    private static readonly EntProtoId VentAction = "ActionSentryBotVent";

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SmokeSystem _smoke = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    // Heat changes are slow so ten checks a second is plenty.
    private float _accumulator;
    private const float UpdateInterval = 0.1f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotChassisComponent, ComponentStartup>(OnChassisStartup);
        SubscribeLocalEvent<SentryBotHeatComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<SentryBotHeatComponent, SentryBotVentEvent>(OnVent);
        SubscribeLocalEvent<SentryBotHeatComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnChassisStartup(Entity<SentryBotChassisComponent> ent, ref ComponentStartup args)
    {
        var heat = EnsureComp<SentryBotHeatComponent>(ent);
        _actions.AddAction(ent, ref heat.VentActionEntity, VentAction);
    }

    private void OnShutdown(Entity<SentryBotHeatComponent> ent, ref ComponentShutdown args)
    {
        _alerts.ClearAlert(ent, HeatAlert);
    }

    private void OnGunShot(Entity<SentryBotHeatComponent> ent, ref GunShotEvent args)
    {
        var comp = ent.Comp;

        // Keep the magazine full so heat is the real limit.
        if (TryComp<BasicEntityAmmoProviderComponent>(ent, out var ammo) && ammo.Count != ammo.Capacity)
        {
            ammo.Count = ammo.Capacity;
            Dirty(ent, ammo);
        }

        if (_mobState.IsDead(ent))
            return;

        var perShot = comp.HeatPerShot;
        if (perShot <= 0f)
        {
            var rate = TryComp<GunComponent>(ent, out var gun) && gun.FireRateModified > 0f ? gun.FireRateModified : 8f;
            perShot = comp.MaxHeat / (rate * comp.BurstSeconds);
        }

        var shots = Math.Max(1, args.Ammo.Count);
        comp.Heat = Math.Min(comp.MaxHeat, comp.Heat + perShot * shots);
        comp.NextCoolTime = _timing.CurTime + TimeSpan.FromSeconds(comp.CoolDelay);

        if (comp.Heat >= comp.MaxHeat && !comp.Overheated)
        {
            comp.Overheated = true;
            Dirty(ent);
            _popup.PopupEntity(Loc.GetString("sentrybot-overheat-warning"), ent, PopupType.LargeCaution);
        }

        UpdateAlert(ent);
    }

    private void OnVent(Entity<SentryBotHeatComponent> ent, ref SentryBotVentEvent args)
    {
        if (args.Handled || _mobState.IsDead(ent))
            return;

        args.Handled = true;
        var comp = ent.Comp;

        comp.Venting = true;
        Dirty(ent);

        _popup.PopupEntity(Loc.GetString("sentrybot-vent-popup"), ent, PopupType.MediumCaution);
        SpawnSteam(ent);
    }

    private void SpawnSteam(Entity<SentryBotHeatComponent> ent)
    {
        var xform = Transform(ent);
        var mapCoords = _transform.GetMapCoordinates(ent, xform);
        if (!_map.TryFindGridAt(mapCoords, out var gridUid, out var grid))
            return;

        if (!_map.TryGetTileRef(gridUid, grid, xform.Coordinates, out var tileRef) || tileRef.Tile.IsSpace())
            return;

        var coords = _map.MapToGrid(gridUid, mapCoords);
        var steam = Spawn(SteamProto, coords.SnapToGrid());
        if (!TryComp<SmokeComponent>(steam, out var smoke))
        {
            Log.Error($"Steam prototype {SteamProto} was missing SmokeComponent");
            Del(steam);
            return;
        }

        // Empty solution so the cloud is harmless and only blocks sight.
        _smoke.StartSmoke(steam, new Solution(), ent.Comp.SteamDuration, ent.Comp.SteamSpread, smoke);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < UpdateInterval)
            return;
        var dt = _accumulator;
        _accumulator = 0f;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SentryBotHeatComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            // No heat changes while the bot is dead.
            if (_mobState.IsDead(uid))
                continue;

            var changed = false;

            if (comp.Venting)
            {
                comp.Heat = Math.Max(0f, comp.Heat - comp.MaxHeat / comp.VentTime * dt);
                if (comp.Heat <= 0f)
                {
                    comp.Venting = false;
                    changed = true;
                }
            }
            else if (comp.Heat > 0f && now >= comp.NextCoolTime)
            {
                comp.Heat = Math.Max(0f, comp.Heat - comp.CoolRate * dt);
            }

            if (comp.Overheated && comp.Heat <= comp.MaxHeat * comp.SafeFraction)
            {
                comp.Overheated = false;
                changed = true;
                _popup.PopupEntity(Loc.GetString("sentrybot-systems-nominal"), uid, PopupType.Medium);
            }

            if (changed)
                Dirty(uid, comp);

            UpdateAlert((uid, comp));
        }
    }

    private void UpdateAlert(Entity<SentryBotHeatComponent> ent)
    {
        var comp = ent.Comp;
        var fraction = comp.Heat / comp.MaxHeat;

        short level;
        if (comp.Overheated || fraction >= 0.8f)
            level = 3;
        else if (fraction >= 0.5f)
            level = 2;
        else if (fraction >= 0.05f)
            level = 1;
        else
            level = 0;

        if (level == comp.LastAlertLevel)
            return;

        comp.LastAlertLevel = level;
        if (level == 0)
            _alerts.ClearAlert(ent, HeatAlert);
        else
            _alerts.ShowAlert(ent, HeatAlert, level);
    }
}
