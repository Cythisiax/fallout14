// #Cythisiax Added - a wrapped parcel, either a market parcel or one a player wrapped with /courier
namespace Content.Server._Misfits.Trade.Courier;

[RegisterComponent]
public sealed partial class CourierParcelComponent : Component
{
    public const string ContainerId = "parcel";

    /// <summary>True for market parcels, those get handed in at a terminal instead of to a person.</summary>
    public bool IsMarket;

    /// <summary>The courier job this parcel belongs to right now, if any.</summary>
    public int? MissionId;

    /// <summary>The player who wrapped it. They can unwrap it while no courier job is running.</summary>
    public Guid WrappedBy;

    /// <summary>After a finished delivery this is the person who got it, and only they can unwrap it.</summary>
    public EntityUid? Owner;
}
