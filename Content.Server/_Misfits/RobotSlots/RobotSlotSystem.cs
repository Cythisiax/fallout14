// #Cythisiax Added - faction robot slots, spawns the player as a robot and lets them swap to another robot body once
using System.Diagnostics.CodeAnalysis;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.Mind.Commands;
using Content.Server.Station.Systems;
using Content.Shared._Misfits.RobotSlots;
using Content.Shared.Damage;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.RobotSlots;

/// <summary>
/// Handles the faction robot jobs. When a player spawns into one they come out as the first robot on the list,
/// then a popup lets them swap to any other robot on that list one time, as long as they do it soon after spawning.
/// </summary>
public sealed class RobotSlotSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EuiManager _eui = default!;
    [Dependency] private readonly StationSpawningSystem _spawning = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    /// <summary>
    /// How long after spawning the player can still swap bodies, so nobody swaps mid fight to heal up.
    /// </summary>
    public static readonly TimeSpan PickWindow = TimeSpan.FromMinutes(5);

    private readonly Dictionary<ProtoId<JobPrototype>, RobotSlotPrototype> _byJob = new();

    // Bodies that still need swapping to their first robot, for slots whose list has no species to spawn as straight away
    private readonly List<(EntityUid Mob, RobotSlotPrototype Slot, EntityUid Station, HumanoidCharacterProfile Profile, ICommonSession Player)> _queued = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawnComplete);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        RebuildLookup();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<RobotSlotPrototype>())
            RebuildLookup();
    }

    private void RebuildLookup()
    {
        _byJob.Clear();
        foreach (var slot in _proto.EnumeratePrototypes<RobotSlotPrototype>())
        {
            if (slot.Abstract || slot.Job is not { } job || slot.AllChoices.Count == 0)
                continue;

            _byJob[job] = slot;
        }
    }

    public bool TryGetSlot(string? jobId, [NotNullWhen(true)] out RobotSlotPrototype? slot)
    {
        slot = null;
        return jobId != null && _byJob.TryGetValue(jobId, out slot);
    }

    /// <summary>
    /// Called by the game ticker right before it spawns someone. For a robot job this swaps their character's
    /// species to the first robot on the list, so they spawn straight in as a robot with their nav card and all.
    /// </summary>
    public HumanoidCharacterProfile GetSpawnProfile(string jobId, HumanoidCharacterProfile character)
    {
        if (!TryGetSlot(jobId, out var slot))
            return character;

        var first = slot.AllChoices[0];
        if (first.Species is not { } species || !_proto.HasIndex(species))
            return character;

        return MakeRobotProfile(character, species, first);
    }

    private void OnSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        if (!TryGetSlot(args.JobId, out var slot))
            return;

        var first = slot.AllChoices[0];
        if (first.Species is { } species && _proto.HasIndex(species))
        {
            // Already spawned as the first robot, it just needs its badge and any per body extras
            ApplyChoiceExtras(args.Mob, slot, first);
            OpenPicker(args.Player, args.Mob, slot, 0, args.Station, args.Profile);
            return;
        }

        // The job already spawned them as the first robot through its own fixed body, so just finish it off
        if (first.Entity is { } entity && MetaData(args.Mob).EntityPrototype?.ID == entity.Id)
        {
            ApplyChoiceExtras(args.Mob, slot, first);
            OpenPicker(args.Player, args.Mob, slot, 0, args.Station, args.Profile);
            return;
        }

        // The first robot isn't a species so they came out as their normal character. Swap them next tick
        // since we can't delete the body while it is still being set up
        _queued.Add((args.Mob, slot, args.Station, args.Profile, args.Player));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_queued.Count == 0)
            return;

        var queued = _queued.ToArray();
        _queued.Clear();
        foreach (var (mob, slot, station, profile, player) in queued)
        {
            if (SwapBody(mob, slot, 0, station, profile) is { } newMob)
                OpenPicker(player, newMob, slot, 0, station, profile);
        }
    }

    private void OpenPicker(ICommonSession player, EntityUid mob, RobotSlotPrototype slot, int current, EntityUid station, HumanoidCharacterProfile profile)
    {
        // Only worth a popup if there is something else to pick
        if (slot.AllChoices.Count < 2)
            return;

        var deadline = _timing.CurTime + PickWindow;
        _eui.OpenEui(new RobotSlotPickerEui(this, mob, slot.ID, current, station, profile, deadline), player);
    }

    /// <summary>
    /// Builds the popup buttons for a slot.
    /// </summary>
    public List<RobotSlotPickerEntry> BuildEntries(RobotSlotPrototype slot, int current)
    {
        var entries = new List<RobotSlotPickerEntry>();
        for (var i = 0; i < slot.AllChoices.Count; i++)
        {
            var choice = slot.AllChoices[i];
            string? preview = null;
            string label;

            if (choice.Species is { } speciesId && _proto.TryIndex(speciesId, out var species))
            {
                preview = species.Prototype.Id;
                label = Loc.GetString(species.Name);
            }
            else if (choice.Entity is { } entId && _proto.TryIndex(entId, out var entProto))
            {
                preview = entId.Id;
                label = entProto.Name;
            }
            else
            {
                // Broken entry in the yaml, leave it off the popup
                continue;
            }

            if (choice.Name is { } name)
                label = Loc.GetString(name);

            entries.Add(new RobotSlotPickerEntry(i, label, preview, i == current));
        }

        return entries;
    }

    /// <summary>
    /// True if the player is still allowed to swap this body, meaning it is still theirs, alive and not hurt at all.
    /// A scratched robot can't swap, so nobody uses the popup to dodge a fight or heal up.
    /// </summary>
    public bool CanSwap(EntityUid mob, ICommonSession player)
    {
        if (Deleted(mob) || player.AttachedEntity != mob || !_mobState.IsAlive(mob))
            return false;

        return !TryComp<DamageableComponent>(mob, out var damage) || damage.TotalDamage <= 0;
    }

    /// <summary>
    /// Swaps the player's robot body for another one on the slot's list, keeping their mind and job.
    /// Hands back the new body, or nothing if the swap couldn't happen.
    /// </summary>
    public EntityUid? SwapBody(EntityUid oldMob, RobotSlotPrototype slot, int index, EntityUid station, HumanoidCharacterProfile profile)
    {
        if (Deleted(oldMob) || index < 0 || index >= slot.AllChoices.Count || slot.Job is not { } jobId)
            return null;

        var choice = slot.AllChoices[index];
        var coords = Transform(oldMob).Coordinates;
        var job = new JobComponent { Prototype = jobId };
        EntityUid newMob;

        if (choice.Species is { } species && _proto.HasIndex(species))
        {
            // Runs the same spawn the round start uses so they get their nav card, faction and job extras
            newMob = _spawning.SpawnPlayerMob(coords, job, MakeRobotProfile(profile, species, choice), station);
        }
        else if (choice.Entity is { } entity && _proto.HasIndex(entity))
        {
            newMob = Spawn(entity, coords);
            MakeSentientCommand.MakeSentient(newMob, EntityManager);
            _meta.SetEntityName(newMob, PickName(profile, choice));

            // Plain mobs skip the normal job spawn so give them the job extras like the faction by hand
            if (_proto.TryIndex(jobId, out var jobProto))
            {
                foreach (var special in jobProto.Special)
                    special.AfterEquip(newMob);
            }
        }
        else
        {
            Log.Warning($"Robot slot {slot.ID} has a choice at {index} with no valid species or mob");
            return null;
        }

        ApplyChoiceExtras(newMob, slot, choice);

        if (_mind.TryGetMind(oldMob, out var mindId, out var mind))
            _mind.TransferTo(mindId, newMob, mind: mind);

        QueueDel(oldMob);
        return newMob;
    }

    private HumanoidCharacterProfile MakeRobotProfile(HumanoidCharacterProfile character, ProtoId<SpeciesPrototype> species, RobotSlotChoice choice)
    {
        // Faction robots are stock bodies, the only personal thing they keep is the character's name.
        // Their look, size, flavor text and custom species name all reset to the robot's defaults.
        // Personal robot looks are only for the wastelander robot jobs picked in character setup.
        var robotDefaults = HumanoidCharacterProfile.DefaultWithSpecies(species);
        return character
            .WithSpecies(species)
            .WithCharacterAppearance(robotDefaults.Appearance)
            .WithHeight(robotDefaults.Height)
            .WithWidth(robotDefaults.Width)
            .WithFlavorText(string.Empty)
            .WithCustomSpeciesName(string.Empty)
            .WithName(PickName(character, choice));
    }

    private string PickName(HumanoidCharacterProfile character, RobotSlotChoice choice)
    {
        if (choice.NameDataset is { } datasetId
            && _proto.TryIndex(datasetId, out var dataset)
            && dataset.Values.Count > 0)
        {
            return _random.Pick(dataset.Values);
        }

        return character.Name;
    }

    private void ApplyChoiceExtras(EntityUid mob, RobotSlotPrototype slot, RobotSlotChoice choice)
    {
        // Per body extras go on first, they replace any matching component the job already gave
        if (choice.Components.Count > 0)
            EntityManager.AddComponents(mob, choice.Components);

        if (string.IsNullOrEmpty(slot.MarkRsi) || string.IsNullOrEmpty(slot.MarkState))
            return;

        var mark = EnsureComp<RobotFactionMarkComponent>(mob);
        mark.Rsi = slot.MarkRsi;
        mark.State = slot.MarkState;
        mark.Offset = choice.MarkOffset;
        Dirty(mob, mark);
    }
}
