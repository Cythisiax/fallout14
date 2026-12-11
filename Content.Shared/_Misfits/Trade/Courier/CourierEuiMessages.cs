// #Cythisiax Added - data for the /courier panel and the yes or no courier prompts
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.Trade.Courier;

/// <summary>Someone a parcel can be sent to.</summary>
[Serializable, NetSerializable]
public sealed class CourierRecipientEntry
{
    public NetEntity Entity;
    public string Name = string.Empty;
    public string Region = string.Empty;
}

/// <summary>One courier job as the panel shows it.</summary>
[Serializable, NetSerializable]
public sealed class CourierMissionEntry
{
    public int Id;
    public string Text = string.Empty;
    public bool CanAccept;
    public bool CanCancel;
}

[Serializable, NetSerializable]
public sealed class CourierPanelState : EuiStateBase
{
    public bool IsCourier;
    public int Caps;
    public int Fee;
    public int CouriersOnline;
    /// <summary>Name of the item in the active hand when it can be wrapped.</summary>
    public string? WrappableItem;
    /// <summary>Name of the item inside the player's own unsent parcel in the active hand.</summary>
    public string? HeldParcelItem;
    public List<CourierRecipientEntry> Recipients = new();
    public List<CourierMissionEntry> Missions = new();
}

[Serializable, NetSerializable]
public sealed class CourierWrapMessage : EuiMessageBase { }

/// <summary>Asks for fresh data, like after swapping what's in your hand.</summary>
[Serializable, NetSerializable]
public sealed class CourierRefreshMessage : EuiMessageBase { }

[Serializable, NetSerializable]
public sealed class CourierUnwrapMessage : EuiMessageBase { }

[Serializable, NetSerializable]
public sealed class CourierRequestMessage(NetEntity recipient) : EuiMessageBase
{
    public NetEntity Recipient = recipient;
}

[Serializable, NetSerializable]
public sealed class CourierAcceptMessage(int missionId) : EuiMessageBase
{
    public int MissionId = missionId;
}

[Serializable, NetSerializable]
public sealed class CourierCancelMessage(int missionId) : EuiMessageBase
{
    public int MissionId = missionId;
}

/// <summary>A small yes or no window, used for job offers and the open parcel warning.</summary>
[Serializable, NetSerializable]
public sealed class CourierPromptState : EuiStateBase
{
    public string Title = string.Empty;
    public string Text = string.Empty;
    public string YesText = string.Empty;
    public string NoText = string.Empty;
}

[Serializable, NetSerializable]
public sealed class CourierPromptAnswerMessage(bool yes) : EuiMessageBase
{
    public bool Yes = yes;
}
