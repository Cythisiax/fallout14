// #Cythisiax Added - lets a player Sentry Bot send out a scan pulse that shows hidden mobs for a few seconds

using Content.Shared.Actions;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Misfits.Robot.SentryBot.Scan;

/// <summary>
/// Put this on a Sentry Bot to give it the threat scan action.
/// The scan shows hidden mobs near the bot to the bot and to friendly players close by.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotThreatScanComponent : Component
{
    /// <summary>
    /// How far the pulse reaches, in tiles. Used both for finding hidden mobs and for finding friends to tell.
    /// </summary>
    [DataField]
    public float Range = 8f;

    /// <summary>
    /// How long the hidden mobs stay marked on the screens of the people who got the pulse.
    /// </summary>
    [DataField]
    public float RevealSeconds = 6f;

    /// <summary>
    /// Players with this faction who are in range also see the marks.
    /// </summary>
    [DataField]
    public ProtoId<NpcFactionPrototype> AlliedFaction = "Enclave";

    /// <summary>
    /// The action entity that was handed out on spawn.
    /// </summary>
    [ViewVariables]
    public EntityUid? ActionEntity;
}

/// <summary>
/// Raised when the pilot presses the threat scan action.
/// </summary>
public sealed partial class SentryBotThreatScanEvent : InstantActionEvent { }

/// <summary>
/// Sent only to the players who should see the marks. Holds who to mark and for how long.
/// </summary>
[Serializable, NetSerializable]
public sealed class SentryBotThreatScanPulseEvent : EntityEventArgs
{
    /// <summary>The bot that sent the pulse, used to draw the ring.</summary>
    public NetEntity Origin;

    /// <summary>The hidden mobs that were found.</summary>
    public List<NetEntity> Contacts = new();

    /// <summary>How long to keep the marks up.</summary>
    public float Seconds;

    /// <summary>How far the ring grows out to, in tiles.</summary>
    public float Range;
}
