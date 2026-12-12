using Content.Server.EUI;
using Content.Shared.Eui;
using Content.Shared.Ghost;
using Content.Shared.Mind;

namespace Content.Server.Ghost;

public sealed class ReturnToBodyEui : BaseEui
{
    private readonly SharedMindSystem _mindSystem;

    private readonly MindComponent _mind;

    // #Misfits Add - Optional callback invoked when the player accepts. Used by the
    // resuscitation flow so the body is only revived after the ghost consents — denying
    // the prompt now leaves the corpse dead instead of silently reviving it.
    private readonly Action? _onAccept;

    // #Cythisiax Added - runs once the prompt closes for any reason, true if they said yes. Lets the revive code know nobody is being asked anymore
    private readonly Action<bool>? _onClosed;
    private bool _accepted;

    public ReturnToBodyEui(MindComponent mind, SharedMindSystem mindSystem)
        : this(mind, mindSystem, null)
    {
    }

    // #Misfits Add - Overload that runs an action on Accept (e.g. perform the actual revive).
    public ReturnToBodyEui(MindComponent mind, SharedMindSystem mindSystem, Action? onAccept)
        : this(mind, mindSystem, onAccept, null)
    {
    }

    // #Cythisiax Added - same as above but also says when the prompt closes and how
    public ReturnToBodyEui(MindComponent mind, SharedMindSystem mindSystem, Action? onAccept, Action<bool>? onClosed)
    {
        _mind = mind;
        _mindSystem = mindSystem;
        _onAccept = onAccept;
        _onClosed = onClosed;
    }

    public override void Closed()
    {
        base.Closed();
        _onClosed?.Invoke(_accepted); // #Cythisiax Added
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (msg is not ReturnToBodyMessage choice ||
            !choice.Accepted)
        {
            Close();
            return;
        }

        // #Misfits Change - Run the consent-gated revive (if any) before transferring
        // the mind back, so the body is alive the moment the player re-enters it.
        _accepted = true; // #Cythisiax Added
        _onAccept?.Invoke();

        _mindSystem.UnVisit(_mind.Session);

        Close();
    }
}
