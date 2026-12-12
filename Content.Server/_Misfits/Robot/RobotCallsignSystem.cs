// #Cythisiax Added - gives a robot a random military callsign like 129-TANGO-01 when it spawns

using System.Text;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Misfits.Robot;

/// <summary>
/// Builds the callsign from the format on <see cref="RobotCallsignComponent"/> and puts it on the robot as its name.
/// Job specials add the component after the character name is set, so the callsign wins.
/// </summary>
public sealed class RobotCallsignSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RobotCallsignComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<RobotCallsignComponent> ent, ref ComponentStartup args)
    {
        if (!_proto.TryIndex(ent.Comp.Words, out var words) || words.Values.Count == 0)
            return;

        _meta.SetEntityName(ent, MakeCallsign(ent.Comp.Format, words.Values));
    }

    /// <summary>
    /// Turns each # into a digit and each @ into a word in capitals, and leaves the rest alone.
    /// </summary>
    public string MakeCallsign(string format, IReadOnlyList<string> words)
    {
        var name = new StringBuilder();
        foreach (var c in format)
        {
            switch (c)
            {
                case '#':
                    name.Append(_random.Next(10));
                    break;
                case '@':
                    name.Append(_random.Pick(words).ToUpperInvariant());
                    break;
                default:
                    name.Append(c);
                    break;
            }
        }

        return name.ToString();
    }
}
