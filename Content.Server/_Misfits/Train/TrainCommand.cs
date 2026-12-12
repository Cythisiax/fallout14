// #Cythisiax Added - Wendover train. Admin command to check on trains, hurry them along or load one now.
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Misfits.Train;

[AdminCommand(AdminFlags.Admin)]
public sealed class TrainCommand : IConsoleCommand
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    public string Command => "train";
    public string Description => "Lists trains, makes parked ones leave now, makes parked ones wait longer, loads a train at every spawner that has none, or sends trains to the end of round station.";
    public string Help => "train list | train skip | train extend <minutes> | train spawn | train eorg";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _entManager.System<TrainSystem>();
        var timing = IoCManager.Resolve<Robust.Shared.Timing.IGameTiming>();
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        switch (mode)
        {
            case "list":
            {
                var query = _entManager.AllEntityQueryEnumerator<TrainComponent, TransformComponent>();
                var found = false;
                while (query.MoveNext(out var uid, out var train, out var xform))
                {
                    found = true;
                    var target = train.Target is { } t ? _entManager.ToPrettyString(t).ToString() : "nothing";
                    var state = train.Finished ? "done at the end of round station"
                        : train.JumpTarget != null ? "jumping"
                        : train.Holding ? "parked until round end"
                        : train.Launching ? "heading to the round end launch spot"
                        : train.DwellUntil is { } until ? $"parked for {Math.Max(0, (until - timing.CurTime).TotalMinutes):0.#} more minutes"
                        : "moving";
                    shell.WriteLine($"{_entManager.ToPrettyString(uid)} route {train.Route} on map {xform.MapID} {state} heading to {target}");
                }

                if (!found)
                    shell.WriteLine("No trains right now.");
                break;
            }
            case "skip":
            {
                var query = _entManager.AllEntityQueryEnumerator<TrainComponent>();
                var trains = 0;
                var left = 0;
                while (query.MoveNext(out var uid, out var train))
                {
                    trains++;
                    if (system.SkipDwell((uid, train)))
                    {
                        left++;
                        shell.WriteLine($"{_entManager.ToPrettyString(uid)} is leaving its stop now");
                    }
                    else
                    {
                        shell.WriteLine($"{_entManager.ToPrettyString(uid)} was not parked, nothing to skip");
                    }
                }

                if (trains == 0)
                    shell.WriteLine("No trains right now.");
                break;
            }
            case "extend":
            {
                if (args.Length < 2 || !float.TryParse(args[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var minutes) || minutes <= 0)
                {
                    shell.WriteError("Give how many minutes to add, for example train extend 10");
                    break;
                }

                var query = _entManager.AllEntityQueryEnumerator<TrainComponent>();
                var trains = 0;
                while (query.MoveNext(out var uid, out var train))
                {
                    trains++;
                    shell.WriteLine(system.ExtendDwell((uid, train), TimeSpan.FromMinutes(minutes))
                        ? $"{_entManager.ToPrettyString(uid)} will wait {minutes} more minutes"
                        : $"{_entManager.ToPrettyString(uid)} is not parked at a stop, nothing to extend");
                }

                if (trains == 0)
                    shell.WriteLine("No trains right now.");
                break;
            }
            case "spawn":
            {
                var query = _entManager.AllEntityQueryEnumerator<TrainSpawnerComponent, TrainWaypointComponent>();
                var spawners = 0;
                while (query.MoveNext(out var uid, out var spawner, out var waypoint))
                {
                    spawners++;
                    if (system.HasTrain(spawner))
                    {
                        shell.WriteLine($"{_entManager.ToPrettyString(uid)} already has {_entManager.ToPrettyString(spawner.Train!.Value)} out");
                        continue;
                    }

                    var train = system.SpawnTrain((uid, spawner, waypoint));
                    shell.WriteLine(train != null
                        ? $"Loaded {_entManager.ToPrettyString(train.Value)} at {_entManager.ToPrettyString(uid)}"
                        : $"Could not load a train at {_entManager.ToPrettyString(uid)}");
                }

                if (spawners == 0)
                    shell.WriteLine("No train spawners on any loaded map.");
                break;
            }
            case "eorg":
            {
                var query = _entManager.AllEntityQueryEnumerator<TrainComponent>();
                var trains = 0;
                while (query.MoveNext(out var uid, out var train))
                {
                    trains++;
                    var name = _entManager.ToPrettyString(uid);
                    shell.WriteLine(system.SendToRoundEndStation((uid, train)) switch
                    {
                        TrainRoundEndResult.Sent => $"{name} is jumping to the end of round station",
                        TrainRoundEndResult.Queued => $"{name} is mid jump, it will head to the end of round station as soon as it lands",
                        TrainRoundEndResult.AlreadyThere => $"{name} is already parked at the end of round station",
                        _ => $"{name} could not go, no end of round station is loaded for route {train.Route}",
                    });
                }

                if (trains == 0)
                    shell.WriteLine("No trains right now.");
                break;
            }
            default:
                shell.WriteError(Help);
                break;
        }
    }
}
