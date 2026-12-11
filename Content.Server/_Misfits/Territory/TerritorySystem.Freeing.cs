// #Cythisiax Added - held banners can't be broken anymore. Anyone could walk up and smash one and the
// owner lost the area without ever knowing. Now another faction has to bring 3 people into the banner's
// circle and hold it, the owner gets told right away, and the banner only falls when the timer fills
using System;
using System.Collections.Generic;
using Content.Server.Construction;
using Content.Shared._Misfits.Territory;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage;
using Content.Shared.Interaction;
using Content.Shared.NPC.Components;
using Content.Shared.Popups;
using Content.Shared._Misfits.StealthBoy;
using Content.Shared.Tools.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.Server._Misfits.Territory;

public sealed partial class TerritorySystem
{
    [Dependency] private readonly SharedToolSystem _tool = default!;

    /// <summary>How long another faction has to hold a banner's circle to tear it down.</summary>
    public static readonly TimeSpan FreeTime = TimeSpan.FromMinutes(3);

    // short of people for this long and the attempt is called off, so the owner hears it stopped
    private static readonly TimeSpan FreeGiveUp = TimeSpan.FromSeconds(30);

    private void InitializeFreeing()
    {
        SubscribeLocalEvent<TerritoryBannerComponent, BeforeDamageChangedEvent>(OnBannerDamage);
        SubscribeLocalEvent<TerritoryBannerComponent, InteractUsingEvent>(OnBannerInteractUsing,
            before: new[] { typeof(ConstructionSystem) });
    }

    // a banner that holds an area takes no damage, so guns, fire and bombs can't drop it
    private void OnBannerDamage(Entity<TerritoryBannerComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (IsHeldBanner(ent, out _))
            args.Cancelled = true;
    }

    // and it can't be pried apart with a crowbar either
    private void OnBannerInteractUsing(Entity<TerritoryBannerComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, "Prying") || !IsHeldBanner(ent, out _))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("territory-banner-sturdy", ("needed", MinForce)), ent, args.User, PopupType.MediumCaution);
    }

    private bool IsHeldBanner(EntityUid banner, out Region region)
    {
        region = default!;
        if (!_banners.TryGetValue(banner, out var key) || !_regions.TryGetValue(key, out var found))
            return false;

        region = found;
        return found.Banner == banner
            && found.Owner != null
            && found.State is TerritoryState.Captured or TerritoryState.Contested;
    }

    // runs every second next to the capture check. 3 or more of another faction in a held banner's circle
    // starts the tear down, fewer starts it over, owners matching them pause it
    private void UpdateFreeing()
    {
        foreach (var ((map, index), region) in _regions)
        {
            if (region.Owner is not { } owner
                || region.State is not (TerritoryState.Captured or TerritoryState.Contested)
                || region.Banner == EntityUid.Invalid
                || TerminatingOrDeleted(region.Banner))
            {
                continue;
            }

            if (!TryGetConfig(map, out var config) || index >= config.Regions.Count)
                continue;

            var areaName = config.Regions[index].Name;
            var center = _transform.GetMapCoordinates(region.Banner, Transform(region.Banner));
            var counts = CountFactionsAround(center);
            var owners = counts.GetValueOrDefault(owner);

            if (region.Freer == null)
            {
                // the biggest group of another faction that has enough people
                string? best = null;
                var bestCount = 0;
                foreach (var (faction, count) in counts)
                {
                    if (faction == owner || count < MinForce || count <= bestCount)
                        continue;

                    best = faction;
                    bestCount = count;
                }

                if (best == null)
                    continue;

                StartFreeing(region, owner, best, areaName, config.FactionColors.GetValueOrDefault(best, Color.White));
                continue;
            }

            var freer = region.Freer;
            var freers = counts.GetValueOrDefault(freer);

            TerritoryCaptureStatus status;
            if (freers < MinForce)
            {
                region.FreeHeld = TimeSpan.Zero;
                region.FreeShort += HoldStep;
                status = TerritoryCaptureStatus.Short;

                if (region.FreeShort >= FreeGiveUp)
                {
                    StopFreeing(region);
                    TellFaction(owner, Loc.GetString("territory-radio-free-stopped", ("area", areaName)));
                    continue;
                }
            }
            else if (owners >= freers)
            {
                region.FreeShort = TimeSpan.Zero;
                status = TerritoryCaptureStatus.Paused;
            }
            else
            {
                region.FreeShort = TimeSpan.Zero;
                region.FreeHeld += HoldStep;
                status = TerritoryCaptureStatus.Holding;
            }

            if (region.FreeHeld >= FreeTime)
            {
                TellFaction(owner, Loc.GetString("territory-radio-free-lost", ("faction", FactionName(freer)), ("area", areaName)));
                TellFaction(freer, Loc.GetString("territory-radio-free-done", ("owner", FactionName(owner)), ("area", areaName)));

                // deleting the banner runs the normal shutdown, which frees the area
                var banner = region.Banner;
                StopFreeing(region);
                QueueDel(banner);
                continue;
            }

            if (!TryComp<TerritoryCaptureComponent>(region.Banner, out var capture))
                continue;

            capture.Progress = (float) (region.FreeHeld.TotalSeconds / FreeTime.TotalSeconds);
            capture.Count = freers;
            capture.Status = status;
            Dirty(region.Banner, capture);
        }
    }

    private void StartFreeing(Region region, string owner, string freer, string areaName, Color color)
    {
        region.Freer = freer;
        region.FreeHeld = TimeSpan.Zero;
        region.FreeShort = TimeSpan.Zero;

        // same circle and bar as a capture, in the attacking faction's colour
        var capture = EnsureComp<TerritoryCaptureComponent>(region.Banner);
        capture.Radius = CaptureRadius;
        capture.Color = color;
        capture.Needed = MinForce;
        capture.FactionName = FactionName(freer);
        capture.Progress = 0f;
        capture.Count = 0;
        capture.Status = TerritoryCaptureStatus.Short;
        Dirty(region.Banner, capture);

        var minutes = (int) FreeTime.TotalMinutes;
        _popup.PopupEntity(Loc.GetString("territory-free-started", ("needed", MinForce), ("faction", FactionName(freer)),
            ("minutes", minutes)), region.Banner, PopupType.Medium);
        TellFaction(owner, Loc.GetString("territory-radio-free-alert", ("faction", FactionName(freer)),
            ("area", areaName), ("minutes", minutes)));
        TellFaction(freer, Loc.GetString("territory-radio-free-started", ("owner", FactionName(owner)),
            ("area", areaName), ("needed", MinForce), ("minutes", minutes)));
    }

    private void StopFreeing(Region region)
    {
        region.Freer = null;
        region.FreeHeld = TimeSpan.Zero;
        region.FreeShort = TimeSpan.Zero;

        if (region.Banner != EntityUid.Invalid && !TerminatingOrDeleted(region.Banner))
            RemComp<TerritoryCaptureComponent>(region.Banner);
    }

    // how many of each faction stand in a banner circle. Same rules as the capture count, alive, not cuffed
    // and not stealthed
    private Dictionary<string, int> CountFactionsAround(MapCoordinates center)
    {
        var counts = new Dictionary<string, int>();
        const float rangeSquared = CaptureRadius * CaptureRadius;

        var query = EntityQueryEnumerator<ActorComponent, NpcFactionMemberComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var xform))
        {
            if (xform.MapID != center.MapId || !_mobState.IsAlive(uid))
                continue;

            if (TryComp<CuffableComponent>(uid, out var cuffs) && cuffs.CuffedHandCount > 0)
                continue;

            if (HasComp<StealthBoyActiveComponent>(uid))
                continue;

            if ((_transform.GetMapCoordinates(uid, xform).Position - center.Position).LengthSquared() > rangeSquared)
                continue;

            if (GetFaction(uid) is { } faction)
                counts[faction] = counts.GetValueOrDefault(faction) + 1;
        }

        return counts;
    }
}
