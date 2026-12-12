// #Cythisiax Added - this whole file. Bunker saves leave out banned items and anything not in the bunker. When a
// shelf, dresser or box held two or more of those, or a lever was linked to two or more of them, each one got
// written down as "invalid", and the second "invalid" crashed the save. The whole bunker save then failed every
// time, so nothing put in the bunker since its last good save was kept and stuff looked like it vanished.
// This takes those dead references off just for the save and puts them right back after
using System.Linq;
using Content.Shared.DeviceLinking;
using Content.Shared.Storage;
using Robust.Shared.Prototypes;

namespace Content.Server._f14.Bunkers;

public sealed partial class PersonalBunkerSystem
{
    // bunkers whose last save didn't work. They stay loaded so nothing in them is lost
    private readonly HashSet<Room> _failedSaves = new();

    [Dependency] private readonly SharedDeviceLinkSystem _deviceLinks = default!;

    /// <summary>
    /// Takes off every storage slot and device link that points at something this save leaves out. Call what it
    /// hands back once the save is done to put them all back
    /// </summary>
    private Action DropMissingReferences(List<EntityUid> belongings, EntityUid grid)
    {
        // the same check the save itself uses to decide what gets kept
        var kept = new HashSet<EntityUid>();
        foreach (var uid in belongings)
        {
            if (IsRoomBelonging(uid, grid) && !BannedOrInsideBanned(uid, grid))
                kept.Add(uid);
        }

        var slots = new List<(StorageComponent Storage, EntityUid Item, ItemStorageLocation Spot)>();
        var outputs = new List<(DeviceLinkSourceComponent Source, EntityUid Sink,
            HashSet<(ProtoId<SourcePortPrototype> source, ProtoId<SinkPortPrototype> sink)> Ports)>();
        var inputs = new List<(DeviceLinkSinkComponent Sink, EntityUid Source)>();

        foreach (var uid in kept)
        {
            if (TryComp<StorageComponent>(uid, out var storage))
            {
                foreach (var (item, spot) in storage.StoredItems.ToArray())
                {
                    if (kept.Contains(item))
                        continue;
                    storage.StoredItems.Remove(item);
                    slots.Add((storage, item, spot));
                }
            }

            if (TryComp<DeviceLinkSourceComponent>(uid, out var source))
            {
                foreach (var sink in _deviceLinks.GetLinkedSinks(source))
                {
                    if (kept.Contains(sink))
                        continue;
                    if (_deviceLinks.DetachSinkQuietly(source, sink) is { } ports)
                        outputs.Add((source, sink, ports));
                }
            }

            if (TryComp<DeviceLinkSinkComponent>(uid, out var input))
            {
                foreach (var linked in _deviceLinks.GetLinkedSources(input))
                {
                    if (kept.Contains(linked))
                        continue;
                    if (_deviceLinks.DetachSourceQuietly(input, linked))
                        inputs.Add((input, linked));
                }
            }
        }

        return () =>
        {
            foreach (var (storage, item, spot) in slots)
                storage.StoredItems[item] = spot;
            foreach (var (source, sink, ports) in outputs)
                _deviceLinks.ReattachSinkQuietly(source, sink, ports);
            foreach (var (input, linked) in inputs)
                _deviceLinks.ReattachSourceQuietly(input, linked);
        };
    }
}
