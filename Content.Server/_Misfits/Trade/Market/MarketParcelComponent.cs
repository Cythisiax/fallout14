// #Cythisiax Added - a sealed market parcel heading from the seller's terminal to the buyer's terminal
namespace Content.Server._Misfits.Trade.Market;

/// <summary>
/// Holds a bought item while it travels between terminals. It only opens at the terminal it's addressed to,
/// or at the starting terminal for the buyer once it's waited long enough. Breaking it spills the item out.
/// </summary>
[RegisterComponent]
public sealed partial class MarketParcelComponent : Component
{
    public const string ContainerId = "parcel"; // #Cythisiax Changed - same slot name as player wrapped courier parcels

    public string OrderId = string.Empty;
    public string ItemName = string.Empty;
    public int Quantity;

    public EntityUid Origin;
    public string OriginName = string.Empty;
    public EntityUid Destination;
    public string DestinationName = string.Empty;

    public Guid BuyerId;
    public string BuyerName = string.Empty;
    public Guid SellerId;

    /// <summary>The 10 percent cut held back from the sale. A courier who delivers it gets this.</summary>
    public int Fee;

    public DateTime CreatedAt;
    public bool Delivered;
}
