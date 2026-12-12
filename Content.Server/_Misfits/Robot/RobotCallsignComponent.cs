// #Cythisiax Added - gives a robot a random military callsign like 129-TANGO-01 when it spawns

using Content.Shared.Dataset;
using Robust.Shared.Prototypes;

namespace Content.Server._Misfits.Robot;

/// <summary>
/// Renames the robot to a random callsign as soon as this is added to it.
/// In the format every # becomes a random digit and every @ becomes a random word from the word list in capitals.
/// Everything else is kept as it is, so "###-@-##" can come out as 129-TANGO-01.
/// </summary>
[RegisterComponent]
public sealed partial class RobotCallsignComponent : Component
{
    [DataField]
    public string Format = "###-@-##";

    [DataField]
    public ProtoId<DatasetPrototype> Words = "MisfitsPhoneticAlphabet";
}
