// #Cythisiax Added - Loads side maps at round start and pauses them while nobody is there.
using Content.Server.GameTicking;
using Content.Shared._Misfits.Train;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.Train;

/// <summary>
/// Loads the side maps listed in sideMap prototypes when their game map loads, each on its own map.
/// They are NOT added to the station, so the station's biggest grid, shuttles, round end docking and
/// event spawns all stay on the main map.
///
/// Every couple of seconds it checks each side map. If no player is on it, no train is on it and no
/// train is jumping to it, and the grace time has run out, the map gets paused. The moment a player
/// shows up by any means, or a train heads its way, the map gets woken back up.
/// </summary>
public sealed class SideMapSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
    private TimeSpan _nextCheck;

    private readonly HashSet<EntityUid> _busyMaps = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnPostGameMapLoad);
        // The player specific version of this event is already taken by MZPvsSystem, and the engine allows only one,
        // so listen to the general one and filter down to players that changed maps.
        SubscribeLocalEvent<EntParentChangedMessage>(OnParentChanged);
        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
    }

    private void OnPostGameMapLoad(PostGameMapLoad ev)
    {
        foreach (var side in _proto.EnumeratePrototypes<SideMapPrototype>())
        {
            if (!side.GameMaps.Contains(ev.GameMap.ID))
                continue;

            if (!_loader.TryLoadMap(side.Path, out var map, out _))
            {
                Log.Error($"Could not load side map {side.ID} from {side.Path}");
                continue;
            }

            _map.InitializeMap(map.Value.Comp.MapId);

            var comp = EnsureComp<SideMapComponent>(map.Value);
            comp.Prototype = side.ID;
            comp.PauseWhenEmpty = side.PauseWhenEmpty;
            comp.Grace = side.Grace;
            comp.LastBusy = _timing.CurTime;
            Log.Info($"Loaded side map {side.ID} for {ev.GameMap.ID} as map {map.Value.Comp.MapId}");
        }
    }

    /// <summary>
    /// Wakes a side map up right now and resets its grace time. Does nothing for maps that are not side maps.
    /// </summary>
    public void Wake(EntityUid? mapUid)
    {
        if (mapUid is not { } uid || !TryComp<SideMapComponent>(uid, out var side))
            return;

        side.LastBusy = _timing.CurTime;
        if (_map.IsPaused(uid))
            _map.SetPaused(uid, false);
    }

    /// <summary>
    /// Same as the other Wake, for callers that only have a map id.
    /// </summary>
    public void Wake(MapId mapId)
    {
        if (_map.TryGetMap(mapId, out var mapUid))
            Wake(mapUid);
    }

    public bool IsSideMap(MapId mapId)
    {
        return _map.TryGetMap(mapId, out var mapUid) && HasComp<SideMapComponent>(mapUid);
    }

    private void OnParentChanged(ref EntParentChangedMessage args)
    {
        // Only care about something hopping onto a different map, and only if it is a player.
        if (args.Transform.MapUid is not { } newMap || newMap == args.OldMapId)
            return;

        if (!HasComp<SideMapComponent>(newMap) || !HasComp<ActorComponent>(args.Entity))
            return;

        Wake(newMap);
    }

    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        Wake(Transform(ev.Entity).MapUid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckEvery;

        // Work out which maps have someone on them, once per check.
        _busyMaps.Clear();
        var actors = AllEntityQuery<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid is { } mapUid)
                _busyMaps.Add(mapUid);
        }

        var trains = AllEntityQuery<TrainComponent, TransformComponent>();
        while (trains.MoveNext(out _, out var train, out var xform))
        {
            if (xform.MapUid is { } mapUid)
                _busyMaps.Add(mapUid);

            if (train.JumpTarget is { } target && !TerminatingOrDeleted(target) && Transform(target).MapUid is { } targetMap)
                _busyMaps.Add(targetMap);
        }

        var sides = AllEntityQuery<SideMapComponent, MapComponent>();
        while (sides.MoveNext(out var uid, out var side, out _))
        {
            if (_busyMaps.Contains(uid))
            {
                side.LastBusy = now;
                if (_map.IsPaused(uid))
                    _map.SetPaused(uid, false);
                continue;
            }

            if (!side.PauseWhenEmpty || _map.IsPaused(uid) || now - side.LastBusy < side.Grace)
                continue;

            _map.SetPaused(uid, true);
        }
    }
}
