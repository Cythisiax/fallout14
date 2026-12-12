// #Cythisiax Added - Wendover train. Loads the train car and drives it between route markers.
using System.Numerics;
using Content.Server.Administration.Managers;
using Content.Server.Body.Systems;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Components;
using Content.Shared._Misfits.Warps;
using Content.Shared.Body.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.Train;

/// <summary>
/// What happened when something asked a train to go to the end of round station.
/// </summary>
public enum TrainRoundEndResult
{
    /// <summary>The blackout started and the train is on its way.</summary>
    Sent,
    /// <summary>The train was mid jump, it will head off as soon as it lands.</summary>
    Queued,
    /// <summary>The train is already parked at the end of round station.</summary>
    AlreadyThere,
    /// <summary>No end of round station marker is loaded for this route.</summary>
    NoStation,
}

/// <summary>
/// Runs the trains.
/// The train car is its own little grid. We make it kinematic so it slides over the map without
/// bumping into the ground or walls, then each tick we point its speed at the next marker.
/// Players who step on board get carried along by the normal grid walking code, nothing special needed.
///
/// The Wendover plan goes like this.
/// Load at the west bridge, roll slowly east to the station and wait there a while.
/// Roll on into the east tunnel, black out the riders and pop over to the west edge of the Glowing Sea.
/// Roll east to the Glowing Sea station and wait there a long while. Then keep going east to its far edge,
/// black out again and pop back onto Wendover's west bridge. Roll east to the station and park.
/// When the round end countdown gets close, leave so it reaches the west bridge right as the round ends.
/// When the round end screen shows, black out the riders and pop to the end of round station for good.
/// Anyone standing in front of the moving train gets gibbed.
/// The far maps are side maps that nap while empty, see SideMapSystem. The train wakes them before it jumps.
/// </summary>
public sealed class TrainSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IAdminManager _admin = default!;
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly RoundEndSystem _roundEnd = default!;
    [Dependency] private readonly SideMapSystem _sideMaps = default!;

    /// <summary>
    /// How long the riders' screens stay black before the train pops over. Same as the warp points.
    /// </summary>
    private static readonly TimeSpan BlackoutTime = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Extra seconds the train gives itself when timing the trip to the bridge before the round ends.
    /// </summary>
    private static readonly TimeSpan LaunchSlack = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How often a parked or launching train looks at the round end countdown.
    /// </summary>
    private static readonly TimeSpan LaunchCheckEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How far ahead of the train's nose the kill strip reaches, in tiles.
    /// </summary>
    private const float FrontReach = 0.6f;

    private readonly HashSet<Entity<MobStateComponent>> _hitMobs = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TrainSpawnerComponent, MapInitEvent>(OnSpawnerMapInit);
        SubscribeLocalEvent<RoundEndedEvent>(OnRoundEnded);
    }

    private void OnSpawnerMapInit(Entity<TrainSpawnerComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.SpawnAt = _timing.CurTime + ent.Comp.StartDelay;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        // Load any train that is due. This query skips paused maps, so nothing loads before the round starts.
        var spawners = EntityQueryEnumerator<TrainSpawnerComponent, TrainWaypointComponent>();
        while (spawners.MoveNext(out var uid, out var spawner, out var waypoint))
        {
            if (spawner.SpawnAt is not { } at || now < at)
                continue;

            spawner.SpawnAt = null;
            SpawnTrain((uid, spawner, waypoint));
        }

        var trains = EntityQueryEnumerator<TrainComponent, PhysicsComponent>();
        while (trains.MoveNext(out var uid, out var train, out var body))
        {
            Step((uid, train, body), now, frameTime);
        }
    }

    /// <summary>
    /// True if this spawner already has a live train out.
    /// </summary>
    public bool HasTrain(TrainSpawnerComponent spawner)
    {
        return spawner.Train is { } old && !TerminatingOrDeleted(old);
    }

    /// <summary>
    /// Loads the train car on top of the spawner marker and gets it going. Returns the train, or null if loading failed.
    /// If the spawner already has a train out, that one is returned instead.
    /// </summary>
    public EntityUid? SpawnTrain(Entity<TrainSpawnerComponent, TrainWaypointComponent> spawner)
    {
        if (HasTrain(spawner.Comp1))
            return spawner.Comp1.Train;

        var xform = Transform(spawner);
        var origin = TrainOrigin(_xform.GetWorldPosition(xform), spawner.Comp1.AnchorTile);

        if (!_loader.TryLoadGrid(xform.MapID, spawner.Comp1.GridPath, out var grid, offset: origin))
        {
            Log.Error($"Could not load the train car {spawner.Comp1.GridPath} for {ToPrettyString(spawner.Owner)}");
            return null;
        }

        var uid = grid.Value.Owner;
        MakeKinematic(uid);

        var train = EnsureComp<TrainComponent>(uid);
        train.Route = spawner.Comp2.Route;
        train.Speed = spawner.Comp1.Speed;
        train.Acceleration = spawner.Comp1.Acceleration;
        train.BrakeDistance = spawner.Comp1.BrakeDistance;
        train.MinSpeed = spawner.Comp1.MinSpeed;
        train.AnchorTile = spawner.Comp1.AnchorTile;
        train.DepartSound = spawner.Comp1.DepartSound;
        train.Loop = spawner.Comp1.Loop;
        train.Target = spawner.Owner;
        train.Direction = 1;
        train.DwellUntil = _timing.CurTime + spawner.Comp2.Dwell;

        spawner.Comp1.Train = uid;
        Log.Info($"Train {ToPrettyString(uid)} loaded at {ToPrettyString(spawner.Owner)} on route {train.Route}");
        return uid;
    }

    /// <summary>
    /// Ends the current wait so the train leaves right now. Also gets a held train moving again.
    /// Returns false when there was nothing to skip, for example the train is already rolling.
    /// </summary>
    public bool SkipDwell(Entity<TrainComponent> train)
    {
        if (train.Comp.Finished || train.Comp.JumpTarget != null)
            return false;

        if (train.Comp.Holding)
        {
            // Let it carry on down the line as if it never parked for good.
            train.Comp.Holding = false;
            train.Comp.HeadingHome = false;
            train.Comp.DwellUntil = _timing.CurTime;
            return true;
        }

        if (train.Comp.DwellUntil == null || train.Comp.Launching)
            return false;

        train.Comp.DwellUntil = _timing.CurTime;
        return true;
    }

    /// <summary>
    /// Makes the train wait longer at the stop it is parked at. Returns false if it is not parked at a normal stop.
    /// </summary>
    public bool ExtendDwell(Entity<TrainComponent> train, TimeSpan extra)
    {
        if (train.Comp.Finished || train.Comp.Holding || train.Comp.Launching
            || train.Comp.JumpTarget != null || train.Comp.DwellUntil is not { } until)
            return false;

        var now = _timing.CurTime;
        train.Comp.DwellUntil = (until > now ? until : now) + extra;
        return true;
    }

    /// <summary>
    /// Sends the train to its end of round station, same as when the round ends.
    /// If the train is in the middle of a jump it gets queued and goes right after it lands.
    /// </summary>
    public TrainRoundEndResult SendToRoundEndStation(Entity<TrainComponent> train)
    {
        if (train.Comp.Finished)
            return TrainRoundEndResult.AlreadyThere;

        if (train.Comp.JumpTarget != null)
        {
            if (train.Comp.JumpFinishes)
                return TrainRoundEndResult.Sent;

            train.Comp.RoundEndPending = true;
            return TrainRoundEndResult.Queued;
        }

        if (FindRoundEndStation(train.Comp.Route) is not { } station)
        {
            Log.Warning($"Train {ToPrettyString(train.Owner)} has no end of round station on route {train.Comp.Route}");
            return TrainRoundEndResult.NoStation;
        }

        StartJump(train, station.Owner, station.Comp.Region, true);
        return TrainRoundEndResult.Sent;
    }

    private Entity<TrainRoundEndDestinationComponent>? FindRoundEndStation(string route)
    {
        var query = AllEntityQuery<TrainRoundEndDestinationComponent>();
        while (query.MoveNext(out var uid, out var dest))
        {
            if (dest.Route == route && !TerminatingOrDeleted(uid))
                return (uid, dest);
        }

        return null;
    }

    /// <summary>
    /// Every marker on a route, in order, across every map that is loaded. Ties on order go by entity id
    /// so the order never flips between calls.
    /// </summary>
    public List<Entity<TrainWaypointComponent>> GetRoute(string route)
    {
        var list = new List<Entity<TrainWaypointComponent>>();
        var query = AllEntityQuery<TrainWaypointComponent>();
        while (query.MoveNext(out var uid, out var waypoint))
        {
            if (waypoint.Route == route && !TerminatingOrDeleted(uid))
                list.Add((uid, waypoint));
        }

        return list.OrderBy(w => w.Comp.Order).ThenBy(w => w.Owner).ToList();
    }

    private void OnRoundEnded(RoundEndedEvent ev)
    {
        // The round end screen just went up. Every train still running heads off to the end of round station.
        var query = AllEntityQuery<TrainComponent>();
        while (query.MoveNext(out var uid, out var train))
        {
            SendToRoundEndStation((uid, train));
        }
    }

    private void Step(Entity<TrainComponent, PhysicsComponent> ent, TimeSpan now, float frameTime)
    {
        var uid = ent.Owner;
        var train = ent.Comp1;
        var body = ent.Comp2;

        if (train.Finished)
            return;

        // Screens are black. Pop over once the blackout has had time to kick in.
        if (train.JumpTarget is { } jumpTarget)
        {
            if (train.JumpAt is { } jumpAt && now < jumpAt)
                return;

            FinishJump(ent, jumpTarget, now);
            return;
        }

        // Parked at the station for the rest of the round. Leave when the round end countdown is close
        // enough that the trip to the bridge ends right as the round does.
        if (train.Holding)
        {
            TryLaunchForRoundEnd(ent, now);
            return;
        }

        // Heading for the bridge or waiting there, but an admin called the round end off. Go back and park.
        if (train.Launching && now >= train.NextLaunchCheck)
        {
            train.NextLaunchCheck = now + LaunchCheckEvery;
            if (_roundEnd.ExpectedCountdownEnd == null)
                CancelLaunch(train);
        }

        // Parked at a stop. Wait it out, then pick the next marker and toot the horn.
        if (train.DwellUntil is { } until)
        {
            if (now < until)
                return;

            // Sitting at the launch spot waiting for the round end screen. Nothing to do until then.
            if (train.Launching)
                return;

            train.DwellUntil = null;
            train.Target = NextTarget(train);

            if (train.DepartSound != null && train.Target != null)
                _audio.PlayPvs(train.DepartSound, uid);
        }

        if (train.Target is not { } target
            || TerminatingOrDeleted(target)
            || !TryComp<TrainWaypointComponent>(target, out var waypoint))
        {
            // The marker went away, maybe its map got unloaded. Head for the start of the route instead.
            Stop(uid, body);
            train.Target = null;
            var route = GetRoute(train.Route);
            if (route.Count == 0)
                return;

            train.Target = route[0].Owner;
            train.Direction = 1;
            return;
        }

        var targetXform = Transform(target);
        var trainXform = Transform(uid);
        var dest = TrainOrigin(_xform.GetWorldPosition(targetXform), train.AnchorTile);

        // Next marker is on another map, or it asks for a jump. Black out the riders and pop over.
        if (waypoint.Jump || targetXform.MapID != trainXform.MapID)
        {
            StartJump((uid, train), target, waypoint.Region, false);
            return;
        }

        var delta = dest - _xform.GetWorldPosition(trainXform);
        var distance = delta.Length();

        // Pick this tick's speed. Pick up speed bit by bit after leaving, cruise at the top speed,
        // and ease off once the next stop is close so it rolls in gently.
        var speed = MathF.Min(train.CurrentSpeed + train.Acceleration * frameTime, train.Speed);
        if (StopsAt(train, waypoint))
            speed = MathF.Min(speed, BrakingSpeed(train, distance));

        speed = MathF.Max(speed, train.MinSpeed);
        train.CurrentSpeed = speed;

        // Close enough to get there this tick, so snap onto the spot and stop.
        if (distance <= speed * frameTime)
        {
            Stop(uid, body);
            _xform.SetWorldPosition(uid, dest);
            Arrive(ent, (target, waypoint), now);
            return;
        }

        var direction = delta / distance;
        _physics.SetLinearVelocity(uid, direction * speed, body: body);
        RunOver(uid, trainXform, direction, speed * frameTime);
    }

    /// <summary>
    /// True if the train actually stops at this marker, so it should slow down on the way in.
    /// Markers it rolls straight past, like the Glowing Sea exit, get no slowdown.
    /// </summary>
    private static bool StopsAt(TrainComponent train, TrainWaypointComponent waypoint)
    {
        return waypoint.Dwell > TimeSpan.Zero
               || waypoint.HoldOnReturn
               || train.Launching && waypoint.RoundEndLaunch;
    }

    /// <summary>
    /// The fastest the train may go with this many tiles left to the stop. At the brake distance this is
    /// the top speed, and it drops smoothly to nothing right at the stop.
    /// </summary>
    private static float BrakingSpeed(TrainComponent train, float distance)
    {
        var brakeDistance = MathF.Max(train.BrakeDistance, 1f);
        var decel = train.Speed * train.Speed / (2f * brakeDistance);
        return MathF.Sqrt(2f * decel * MathF.Max(distance, 0f));
    }

    /// <summary>
    /// Roughly how long a trip of this many tiles takes from a standstill to a standstill,
    /// counting the speed up and the slow down.
    /// </summary>
    private static float TripSeconds(TrainComponent train, float distance)
    {
        var top = MathF.Max(train.Speed, 0.1f);
        var accel = MathF.Max(train.Acceleration, 0.01f);
        var decel = top * top / (2f * MathF.Max(train.BrakeDistance, 1f));

        var speedUpDistance = top * top / (2f * accel);
        var slowDownDistance = top * top / (2f * decel);
        if (distance >= speedUpDistance + slowDownDistance)
            return top / accel + top / decel + (distance - speedUpDistance - slowDownDistance) / top;

        // Too short to ever reach top speed. Find the peak where speeding up meets slowing down.
        var peak = MathF.Sqrt(2f * distance * accel * decel / (accel + decel));
        return peak / accel + peak / decel;
    }

    private void Arrive(Entity<TrainComponent, PhysicsComponent> ent, Entity<TrainWaypointComponent> waypoint, TimeSpan now)
    {
        var train = ent.Comp1;

        if (waypoint.Comp.ArriveSound != null)
            _audio.PlayPvs(waypoint.Comp.ArriveSound, ent.Owner);

        // Got to the bridge in time for the round end. Sit tight until the round end screen shows.
        if (train.Launching)
        {
            train.DwellUntil = now;
            return;
        }

        // Back at the station on the way home. Park here for the rest of the round.
        if (waypoint.Comp.HoldOnReturn && (train.Direction < 0 || train.HeadingHome))
        {
            train.Holding = true;
            train.DwellUntil = null;
            train.NextLaunchCheck = now;
            return;
        }

        train.DwellUntil = now + waypoint.Comp.Dwell;
    }

    private void TryLaunchForRoundEnd(Entity<TrainComponent, PhysicsComponent> ent, TimeSpan now)
    {
        var train = ent.Comp1;
        if (now < train.NextLaunchCheck)
            return;

        train.NextLaunchCheck = now + LaunchCheckEvery;

        if (_roundEnd.ExpectedCountdownEnd is not { } end)
            return;

        var launch = GetRoute(train.Route).FirstOrDefault(w => w.Comp.RoundEndLaunch);
        if (launch.Comp == null)
            return;

        var launchXform = Transform(launch.Owner);
        var trainXform = Transform(ent.Owner);
        if (launchXform.MapID != trainXform.MapID)
            return;

        var dest = TrainOrigin(_xform.GetWorldPosition(launchXform), train.AnchorTile);
        var distance = (dest - _xform.GetWorldPosition(trainXform)).Length();
        var tripTime = TimeSpan.FromSeconds(TripSeconds(train, distance));

        if (end - now > tripTime + LaunchSlack)
            return;

        train.Holding = false;
        train.Launching = true;
        train.DwellUntil = null;
        train.Target = launch.Owner;

        if (train.DepartSound != null)
            _audio.PlayPvs(train.DepartSound, ent.Owner);
    }

    /// <summary>
    /// The round end countdown got called off while the train was heading to the bridge or waiting there.
    /// Send it back to the station to park again, as if it just came home.
    /// </summary>
    private void CancelLaunch(TrainComponent train)
    {
        train.Launching = false;
        train.DwellUntil = null;

        var hold = GetRoute(train.Route).FirstOrDefault(w => w.Comp.HoldOnReturn);
        if (hold.Comp == null)
        {
            train.Target = null;
            return;
        }

        // Mark it as coming home so the station parks it on arrival.
        train.Target = hold.Owner;
        if (train.Loop)
            train.HeadingHome = true;
        else
            train.Direction = -1;
    }

    /// <summary>
    /// Blacks out everyone on board, the same way the warp points do, and sets the train to pop over shortly.
    /// </summary>
    private void StartJump(Entity<TrainComponent> train, EntityUid target, LocId? region, bool finishes)
    {
        if (TerminatingOrDeleted(target))
        {
            train.Comp.Target = null;
            return;
        }

        // Make sure the far map is awake before anyone lands there.
        _sideMaps.Wake(Transform(target).MapUid);

        train.Comp.JumpTarget = target;
        train.Comp.JumpAt = _timing.CurTime + BlackoutTime;
        train.Comp.JumpRegion = region;
        train.Comp.JumpFinishes = finishes;

        if (TryComp<PhysicsComponent>(train, out var body))
            Stop(train, body);

        var blackout = new AutoWarperTravelEvent((float) (BlackoutTime + TimeSpan.FromSeconds(0.25)).TotalSeconds);
        foreach (var session in GetRiderSessions(train))
        {
            RaiseNetworkEvent(blackout, session.Channel);
        }
    }

    private void FinishJump(Entity<TrainComponent, PhysicsComponent> ent, EntityUid target, TimeSpan now)
    {
        var train = ent.Comp1;
        var region = train.JumpRegion;
        var finishes = train.JumpFinishes;

        train.JumpTarget = null;
        train.JumpAt = null;
        train.JumpRegion = null;
        train.JumpFinishes = false;

        if (TerminatingOrDeleted(target) || Transform(target).MapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
        {
            // The far map is gone. Forget the target so the next tick falls back to the start of the route
            // instead of blacking everyone out over and over.
            train.Target = null;
            return;
        }

        // Wake it again in case it dozed off during the blackout.
        _sideMaps.Wake(mapUid);

        // Move only the train grid. Riders stay parented to it and come along for free.
        var dest = TrainOrigin(_xform.GetWorldPosition(target), train.AnchorTile);
        Stop(ent.Owner, ent.Comp2);
        _xform.SetCoordinates(ent.Owner, new EntityCoordinates(mapUid, dest));
        _xform.SetLocalRotation(ent.Owner, Angle.Zero);

        if (region != null)
        {
            var arrival = new AutoWarperArrivalEvent(Loc.GetString(region.Value));
            foreach (var session in GetRiderSessions(ent.Owner))
            {
                RaiseNetworkEvent(arrival, session.Channel);
            }
        }

        if (finishes)
        {
            train.Finished = true;
            train.Holding = false;
            train.Launching = false;
            train.RoundEndPending = false;
            train.DwellUntil = null;
            Log.Info($"Train {ToPrettyString(ent.Owner)} docked at the end of round station");
            return;
        }

        if (TryComp<TrainWaypointComponent>(target, out var waypoint))
        {
            train.Target = target;
            Arrive(ent, (target, waypoint), now);
        }

        // The round ended while we were mid jump. Head off to the end of round station now that we landed.
        if (train.RoundEndPending)
        {
            train.RoundEndPending = false;
            SendToRoundEndStation((ent.Owner, train));
        }
    }

    /// <summary>
    /// Gibs any mob standing in a thin strip right in front of the moving train's nose.
    /// Only mobs whose middle is inside the strip count, so people on the platform beside the car are safe.
    /// </summary>
    private void RunOver(EntityUid train, TransformComponent trainXform, Vector2 direction, float stepLength)
    {
        // At full speed the train covers a fair bit each tick, so reach far enough that nobody slips through.
        var reach = MathF.Max(FrontReach, stepLength * 1.5f);
        if (!TryComp<MapGridComponent>(train, out var grid))
            return;

        var box = _xform.GetWorldMatrix(trainXform).TransformBox(grid.LocalAABB);
        Box2 strip;
        if (MathF.Abs(direction.X) >= MathF.Abs(direction.Y))
        {
            strip = direction.X > 0
                ? new Box2(box.Right - 0.25f, box.Bottom, box.Right + reach, box.Top)
                : new Box2(box.Left - reach, box.Bottom, box.Left + 0.25f, box.Top);
        }
        else
        {
            strip = direction.Y > 0
                ? new Box2(box.Left, box.Top - 0.25f, box.Right, box.Top + reach)
                : new Box2(box.Left, box.Bottom - reach, box.Right, box.Bottom + 0.25f);
        }

        _hitMobs.Clear();
        _lookup.GetEntitiesIntersecting(trainXform.MapID, strip, _hitMobs);

        foreach (var mob in _hitMobs)
        {
            // An earlier gib this tick may have already deleted this one, for example something being carried.
            if (TerminatingOrDeleted(mob))
                continue;

            var mobXform = Transform(mob);

            // Riders, and anything tucked inside a locker or bag on board, are safe.
            if (mobXform.GridUid == train || _container.IsEntityInContainer(mob))
                continue;

            if (!strip.Contains(_xform.GetWorldPosition(mobXform)))
                continue;

            // Leave godmode mobs and on duty admins alone.
            if (HasComp<GodmodeComponent>(mob)
                || TryComp<ActorComponent>(mob, out var actor) && _admin.IsAdmin(actor.PlayerSession))
                continue;

            if (HasComp<BodyComponent>(mob))
            {
                _body.GibBody(mob, gibOrgans: true);
                continue;
            }

            // No body to splatter, so just kill it.
            if (!_mobState.IsDead(mob, mob.Comp))
                _mobState.ChangeMobState(mob, MobState.Dead, mob.Comp);
        }
    }

    /// <summary>
    /// Player sessions for everyone standing on the train grid.
    /// </summary>
    private List<ICommonSession> GetRiderSessions(EntityUid train)
    {
        var list = new List<ICommonSession>();
        var query = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (query.MoveNext(out _, out var actor, out var xform))
        {
            if (xform.GridUid == train)
                list.Add(actor.PlayerSession);
        }

        return list;
    }

    /// <summary>
    /// Works out the marker after the current one, turning round when the end of the route is reached.
    /// </summary>
    private EntityUid? NextTarget(TrainComponent train)
    {
        var route = GetRoute(train.Route);
        if (route.Count == 0)
            return null;

        var index = route.FindIndex(w => w.Owner == train.Target);
        if (index < 0 || route.Count == 1)
            return route[0].Owner;

        // One way loop. After the last marker go back to the first, and remember we are on the way home.
        if (train.Loop)
        {
            train.Direction = 1;
            if (index + 1 < route.Count)
                return route[index + 1].Owner;

            train.HeadingHome = true;
            return route[0].Owner;
        }

        var next = index + train.Direction;
        if (next < 0 || next >= route.Count)
        {
            train.Direction = -train.Direction;
            next = index + train.Direction;
        }

        return route[next].Owner;
    }

    /// <summary>
    /// Where the train grid has to sit so its anchor tile lands on the tile under the marker.
    /// </summary>
    private static Vector2 TrainOrigin(Vector2 markerWorld, Vector2i anchorTile)
    {
        var tile = new Vector2(MathF.Floor(markerWorld.X), MathF.Floor(markerWorld.Y));
        return tile - anchorTile;
    }

    private void Stop(EntityUid uid, PhysicsComponent body)
    {
        // Any stop means the next leave starts from a standstill again.
        if (TryComp<TrainComponent>(uid, out var train))
            train.CurrentSpeed = 0f;

        _physics.SetLinearVelocity(uid, Vector2.Zero, body: body);
        _physics.SetAngularVelocity(uid, 0f, body: body);
    }

    /// <summary>
    /// Every loose grid gets a shuttle component that turns it into a normal physics body.
    /// That would crash into the planet grid, so we switch that off and make the train kinematic.
    /// Kinematic bodies only move when told to and slide right over the map without colliding.
    /// </summary>
    private void MakeKinematic(EntityUid uid)
    {
        if (TryComp<ShuttleComponent>(uid, out var shuttle))
            shuttle.Enabled = false;

        if (!TryComp<PhysicsComponent>(uid, out var body))
            return;

        _physics.SetBodyType(uid, BodyType.Kinematic, body: body);
        _physics.SetBodyStatus(uid, body, BodyStatus.OnGround);
        _physics.SetFixedRotation(uid, true, body: body);
        _physics.SetLinearDamping(uid, body, 0f);
        _physics.SetAngularDamping(uid, body, 0f);
        Stop(uid, body);
    }
}
