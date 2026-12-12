// #Cythisiax Added - server side of the robot picker popup
using Content.Server.EUI;
using Content.Shared._Misfits.RobotSlots;
using Content.Shared.Eui;
using Content.Shared.Preferences;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Misfits.RobotSlots;

/// <summary>
/// The popup a faction robot gets after spawning. It lists every robot body on their slot and swaps them once when they click one.
/// </summary>
public sealed class RobotSlotPickerEui : BaseEui
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly RobotSlotSystem _system;
    private readonly string _slotId;
    private readonly int _current;
    private readonly EntityUid _station;
    private readonly HumanoidCharacterProfile _profile;
    private readonly TimeSpan _deadline;
    private EntityUid _mob;
    private bool _picked;

    public RobotSlotPickerEui(RobotSlotSystem system, EntityUid mob, string slotId, int current, EntityUid station, HumanoidCharacterProfile profile, TimeSpan deadline)
    {
        IoCManager.InjectDependencies(this);
        _system = system;
        _mob = mob;
        _slotId = slotId;
        _current = current;
        _station = station;
        _profile = profile;
        _deadline = deadline;
    }

    public override void Opened()
    {
        base.Opened();
        StateDirty();
    }

    public override EuiStateBase GetNewState()
    {
        if (!_proto.TryIndex<RobotSlotPrototype>(_slotId, out var slot))
            return new RobotSlotPickerEuiState(Loc.GetString("robot-slot-picker-title"), new List<RobotSlotPickerEntry>());

        return new RobotSlotPickerEuiState(Loc.GetString("robot-slot-picker-title"), _system.BuildEntries(slot, _current));
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (msg is not RobotSlotPickMessage pick)
            return;

        // One pick only, and only on the body they spawned with while it is still fresh
        if (_picked
            || _timing.CurTime > _deadline
            || !_system.CanSwap(_mob, Player)
            || !_proto.TryIndex<RobotSlotPrototype>(_slotId, out var slot))
        {
            Close();
            return;
        }

        _picked = true;

        // Picking the robot they already are just closes the popup
        if (pick.Index != _current && _system.SwapBody(_mob, slot, pick.Index, _station, _profile) is { } newMob)
            _mob = newMob;

        Close();
    }
}
