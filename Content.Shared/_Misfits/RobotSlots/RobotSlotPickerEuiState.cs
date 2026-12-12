// #Cythisiax Added - what the robot picker popup shows and what it sends back
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.RobotSlots;

/// <summary>
/// The list of robot bodies the popup shows.
/// </summary>
[Serializable, NetSerializable]
public sealed class RobotSlotPickerEuiState : EuiStateBase
{
    public string Title;
    public List<RobotSlotPickerEntry> Entries;

    public RobotSlotPickerEuiState(string title, List<RobotSlotPickerEntry> entries)
    {
        Title = title;
        Entries = entries;
    }
}

/// <summary>
/// One button on the popup, with the mob used for its little preview picture.
/// </summary>
[Serializable, NetSerializable]
public sealed class RobotSlotPickerEntry
{
    public int Index;
    public string Label;
    public string? PreviewPrototype;
    public bool Current;

    public RobotSlotPickerEntry(int index, string label, string? previewPrototype, bool current)
    {
        Index = index;
        Label = label;
        PreviewPrototype = previewPrototype;
        Current = current;
    }
}

/// <summary>
/// Sent when the player clicks a robot on the popup.
/// </summary>
[Serializable, NetSerializable]
public sealed class RobotSlotPickMessage : EuiMessageBase
{
    public int Index;

    public RobotSlotPickMessage(int index)
    {
        Index = index;
    }
}
