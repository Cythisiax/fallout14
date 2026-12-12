// #Cythisiax Added - builds an Enclave Sentry Bot from a flatpack bought at the ASRS, then hands the robot
// to whoever comes first, a player joining the job slot or a ghost taking the ghost role

using Content.Server.Administration;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Popups;
using Content.Server.Shuttles.Systems;
using Content.Server.Spawners.EntitySystems;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared._Misfits.Robot;
using Content.Shared.Dataset;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind.Components;
using Content.Shared.Verbs;
using Robust.Server.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Misfits.Robot;

public sealed class SentryBotFlatpackSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly QuickDialogSystem _dialog = default!;
    [Dependency] private readonly RobotCallsignSystem _callsign = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationJobsSystem _jobs = default!;
    [Dependency] private readonly StationSystem _station = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotFlatpackComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<SentryBotFlatpackComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);

        SubscribeLocalEvent<BuiltSentryBotComponent, MindAddedMessage>(OnMindAdded);
        SubscribeLocalEvent<BuiltSentryBotComponent, ComponentShutdown>(OnBotShutdown);

        // runs before every normal spawn point so a player joining the job steps into a built robot
        SubscribeLocalEvent<PlayerSpawningEvent>(OnPlayerSpawning,
            before: new[] { typeof(ContainerSpawnPointSystem), typeof(ArrivalsSystem), typeof(SpawnPointSystem) });
    }

    #region Building

    private void OnUseInHand(Entity<SentryBotFlatpackComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        AskToBuild(ent, args.User);
    }

    private void OnGetVerbs(Entity<SentryBotFlatpackComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("sentrybot-flatpack-verb"),
            Act = () => AskToBuild(ent, user),
        });
    }

    /// <summary>
    /// Shows the pre-war tech warning with a Yes and No button. Only Yes builds it.
    /// </summary>
    private void AskToBuild(Entity<SentryBotFlatpackComponent> ent, EntityUid user)
    {
        if (!_player.TryGetSessionByEntity(user, out var session))
            return;

        _dialog.OpenConfirmationDialog(
            session,
            Loc.GetString(ent.Comp.Warning),
            Loc.GetString("sentrybot-flatpack-yes"),
            Loc.GetString("sentrybot-flatpack-no"),
            () => TryBuild(ent, user),
            () => { });
    }

    private void TryBuild(Entity<SentryBotFlatpackComponent> ent, EntityUid user)
    {
        // the dialog can sit open for a while, so check everything again
        if (TerminatingOrDeleted(ent) || TerminatingOrDeleted(user))
            return;

        var packCoords = _transform.GetMapCoordinates(ent);
        var userCoords = _transform.GetMapCoordinates(user);
        if (packCoords.MapId != userCoords.MapId
            || (packCoords.Position - userCoords.Position).Length() > ent.Comp.Range)
        {
            _popup.PopupEntity(Loc.GetString("sentrybot-flatpack-too-far"), user, user);
            return;
        }

        var station = FindStation(ent, ent.Comp.Job);
        if (station == null)
        {
            _popup.PopupEntity(Loc.GetString("sentrybot-flatpack-no-station"), user, user);
            return;
        }

        // build it where the box is, or at the builder's feet if the box is still in their hands
        var spawnAt = _transform.GetMoverCoordinates(ent);
        var bot = Spawn(ent.Comp.Body, spawnAt);

        if (_proto.TryIndex<DatasetPrototype>("MisfitsPhoneticAlphabet", out var words) && words.Values.Count > 0)
            _meta.SetEntityName(bot, _callsign.MakeCallsign(ent.Comp.CallsignFormat, words.Values));

        var built = EnsureComp<BuiltSentryBotComponent>(bot);
        built.Station = station;
        built.Job = ent.Comp.Job;

        // one built robot means one open job slot
        _jobs.TryAdjustJobSlot(station.Value, ent.Comp.Job, 1, createSlot: true);

        _popup.PopupEntity(Loc.GetString("sentrybot-flatpack-built", ("name", Name(bot))), bot, user);
        QueueDel(ent);
    }

    /// <summary>
    /// The station the flatpack is on, or failing that any station that has the job at all.
    /// The Enclave base sits on a map below Wendover, so it may not count as part of the station itself.
    /// </summary>
    private EntityUid? FindStation(EntityUid uid, string job)
    {
        var owning = _station.GetOwningStation(uid);
        if (owning != null && _jobs.TryGetJobSlot(owning.Value, job, out _))
            return owning;

        var query = EntityQueryEnumerator<StationJobsComponent>();
        while (query.MoveNext(out var station, out _))
        {
            if (_jobs.TryGetJobSlot(station, job, out _))
                return station;
        }

        return owning;
    }

    #endregion

    #region Who gets the robot

    /// <summary>
    /// A player joining the job takes an unclaimed built robot instead of a fresh one, and the ghost role goes quiet.
    /// </summary>
    private void OnPlayerSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null || args.Job?.Prototype is not { } job)
            return;

        var query = EntityQueryEnumerator<BuiltSentryBotComponent>();
        while (query.MoveNext(out var uid, out var built))
        {
            if (built.Claimed || built.Job != job || TerminatingOrDeleted(uid))
                continue;

            if (args.Station != null && built.Station != null && built.Station != args.Station)
                continue;

            // the joining player already used up the slot, so only the ghost role needs shutting
            Claim((uid, built));
            args.SpawnResult = uid;
            return;
        }
    }

    /// <summary>
    /// A ghost took the robot through the ghost role, so its job slot closes.
    /// </summary>
    private void OnMindAdded(Entity<BuiltSentryBotComponent> ent, MindAddedMessage args)
    {
        if (ent.Comp.Claimed)
            return;

        Claim(ent);
        if (ent.Comp.Station is { } station && Exists(station))
            _jobs.TryAdjustJobSlot(station, ent.Comp.Job, -1, clamp: true);
    }

    /// <summary>
    /// A robot wrecked or deleted before anyone took it gives its slot back.
    /// </summary>
    private void OnBotShutdown(Entity<BuiltSentryBotComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Claimed || ent.Comp.Station is not { } station || TerminatingOrDeleted(station))
            return;

        ent.Comp.Claimed = true;
        _jobs.TryAdjustJobSlot(station, ent.Comp.Job, -1, clamp: true);
    }

    private void Claim(Entity<BuiltSentryBotComponent> ent)
    {
        ent.Comp.Claimed = true;

        // deferred because the ghost role system is also handling this same mind change
        RemCompDeferred<GhostTakeoverAvailableComponent>(ent);
        RemCompDeferred<GhostRoleComponent>(ent);
    }

    #endregion
}
