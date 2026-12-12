// #Cythisiax Added - a boxed up Sentry Bot the Enclave buys from its ASRS and builds by hand

using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._Misfits.Robot;

/// <summary>
/// A flatpack that turns into a sleeping robot once someone builds it and says yes to the warning.
/// The robot then opens one slot of its job and a ghost role, and whichever gets used first wins.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotFlatpackComponent : Component
{
    /// <summary>
    /// The sleeping robot body the flatpack turns into.
    /// </summary>
    [DataField]
    public EntProtoId Body = "MisfitsPlayerEnclaveSentryBotBuilt";

    /// <summary>
    /// The job that gets one extra slot for every built robot.
    /// </summary>
    [DataField]
    public ProtoId<JobPrototype> Job = "EnclaveRoboticsSentryBot";

    /// <summary>
    /// The callsign pattern for the built robot. # is a digit and @ is a phonetic word.
    /// </summary>
    [DataField]
    public string CallsignFormat = "###-@-##";

    /// <summary>
    /// Locale key for the warning shown before building.
    /// </summary>
    [DataField]
    public LocId Warning = "sentrybot-flatpack-warning";

    /// <summary>
    /// How far away someone can be and still finish building it.
    /// </summary>
    [DataField]
    public float Range = 2f;
}

/// <summary>
/// Sits on a robot built from a flatpack until a player takes it, through the job slot or the ghost role.
/// </summary>
[RegisterComponent]
public sealed partial class BuiltSentryBotComponent : Component
{
    /// <summary>
    /// The station whose job slot this robot opened.
    /// </summary>
    [ViewVariables]
    public EntityUid? Station;

    /// <summary>
    /// The job slot this robot opened.
    /// </summary>
    [DataField]
    public ProtoId<JobPrototype> Job = "EnclaveRoboticsSentryBot";

    /// <summary>
    /// True once a player is in it, so the slot and the ghost role are both done.
    /// </summary>
    [ViewVariables]
    public bool Claimed;
}
