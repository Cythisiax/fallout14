// #Cythisiax Added - this whole file. Picking Bunker as your spawn puts you in your bunker when you join, and
// your bunker remembers the last hatch you went in by so you always climb back out there, even in a later round
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Content.Server.GameTicking;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Preferences;
using Content.Shared._f14.Bunkers;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.Server._f14.Bunkers;

public sealed partial class PersonalBunkerSystem
{
    // people who picked Bunker as their spawn, waiting on their character record before they get moved in.
    // If the record takes longer than this they just stay at their job spawn
    private readonly Dictionary<EntityUid, TimeSpan> _bunkerSpawns = new();
    private static readonly TimeSpan BunkerSpawnTimeout = TimeSpan.FromSeconds(30);

    // the last hatch each bunker was entered by, kept by the same character key the bunker save uses.
    // Loaded from disk the first time it's needed
    private Dictionary<string, string>? _savedHatches;
    private string HatchFile => Path.Combine(Folder, "hatches.json");

    private void QueueBunkerSpawn(PlayerSpawnCompleteEvent args)
    {
        if (args.Profile.SpawnPriority == SpawnPriorityPreference.Bunker)
            _bunkerSpawns[args.Mob] = _time.CurTime + BunkerSpawnTimeout;
    }

    // moves at most one person into their bunker per tick, same as the hatch does, so a round start full of
    // bunker spawns doesn't load every bunker in one go
    private void ProcessBunkerSpawns()
    {
        if (_bunkerSpawns.Count == 0 || _stopping)
            return;

        foreach (var (mob, giveUp) in _bunkerSpawns.ToArray())
        {
            if (!Exists(mob) || !_identities.TryGetValue(mob, out var identity) || _time.CurTime > giveUp)
            {
                _bunkerSpawns.Remove(mob);
                continue;
            }

            // still waiting on the database
            if (!identity.Profile.IsCompleted)
                continue;

            _bunkerSpawns.Remove(mob);
            if (!identity.Profile.IsCompletedSuccessfully || !_mobState.IsAlive(mob)
                || !HasComp<ActorComponent>(mob) || !HasComp<CanEnterCryostorageComponent>(mob))
                continue;

            // job spawns like cryo pods put you in a container, so get out of it first
            _containers.TryRemoveFromContainer(mob, force: true);
            Enter(null, mob);
            return;
        }
    }

    // a name for a hatch that stays the same from round to round, made from where it sits on the map
    private string? HatchKey(EntityUid hatch)
    {
        var xform = Transform(hatch);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return null;

        var tile = _maps.CoordinatesToTile(grid, gridComp, xform.Coordinates);
        var mapName = xform.MapUid is { } map ? MetaData(map).EntityName : string.Empty;
        var proto = MetaData(hatch).EntityPrototype?.ID ?? string.Empty;
        return $"{mapName}|{MetaData(grid).EntityName}|{proto}|{tile.X},{tile.Y}";
    }

    private Dictionary<string, string> SavedHatches()
    {
        if (_savedHatches != null)
            return _savedHatches;

        try
        {
            _savedHatches = File.Exists(HatchFile)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(HatchFile)) ?? new()
                : new();
        }
        catch (Exception e)
        {
            // a broken file only means people come out at the usual hatch, it never stops a bunker opening
            Log.Error($"Could not read saved bunker hatches, starting fresh: {e}");
            _savedHatches = new();
        }

        return _savedHatches;
    }

    // writes down the hatch the owner just went in by
    private void RememberHatch(string roomKey, EntityUid hatch)
    {
        if (HatchKey(hatch) is not { } hatchKey)
            return;

        var hatches = SavedHatches();
        if (hatches.TryGetValue(roomKey, out var old) && old == hatchKey)
            return;

        hatches[roomKey] = hatchKey;
        try
        {
            Directory.CreateDirectory(Folder);
            var temporary = Path.Combine(Folder, "hatches.tmp");
            File.WriteAllText(temporary, JsonSerializer.Serialize(hatches), Encoding.UTF8);
            File.Move(temporary, HatchFile, true);
        }
        catch (Exception e)
        {
            Log.Error($"Could not save the last bunker hatch for {roomKey}: {e}");
        }
    }

    // finds the hatch this bunker was last entered by, if it's still on the map this round
    private EntityUid? FindSavedHatch(string roomKey)
    {
        if (!SavedHatches().TryGetValue(roomKey, out var wanted))
            return null;

        var query = EntityQueryEnumerator<PersonalBunkerEntranceComponent>();
        while (query.MoveNext(out var hatch, out _))
        {
            if (HatchKey(hatch) == wanted)
                return hatch;
        }

        return null;
    }
}
