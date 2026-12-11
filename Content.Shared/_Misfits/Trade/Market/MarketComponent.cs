// #Cythisiax Add - Wendover Free Market Exchange (order-book system)
// #Cythisiax Changed - caps only now. Bartering, NCR dollars and buy orders are gone
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.Trade.Market;

// ── Component ─────────────────────────────────────────────────────────────────

[RegisterComponent, NetworkedComponent]
public sealed partial class MarketTerminalComponent : Component
{
    /// <summary>
    /// #Cythisiax Added - the place name for this terminal, shown on listings and parcels.
    /// Every terminal shares one market, this just says where an item is sitting.
    /// </summary>
    [DataField]
    public string Location = "Wasteland Exchange";
}

/// <summary>
/// #Cythisiax Added - marks a Courier. Only couriers get the delivery cut when they hand a parcel in.
/// </summary>
[RegisterComponent]
public sealed partial class MarketCourierComponent : Component
{
}

// ── UI Key ────────────────────────────────────────────────────────────────────

[Serializable, NetSerializable]
public enum MarketUiKey : byte { Key }

// ── Core Data Types ───────────────────────────────────────────────────────────

/// <summary>A caps listing on the market.</summary>
[Serializable, NetSerializable]
public sealed class MarketOrder
{
    public string OrderId = string.Empty;
    public string PrototypeId = string.Empty;
    public string PrototypeName = string.Empty;
    public int Quantity;
    public int Price;
    public string OwnerName = string.Empty;
    public Guid OwnerId;
    public DateTime CreatedAt;
    public DateTime ExpiresAt;
    public string Status = "Active"; // Active, Fulfilled, Cancelled, Expired
    public int FulfilledQty;
    // #Cythisiax Added - the exact character that listed it, so sale caps land on that character and not whoever the player is now
    public string SellerCharacter = string.Empty;
    // #Cythisiax Added - minutes until the listing runs out, worked out by the server each refresh
    public int MinutesLeft;
    // #Cythisiax Added - place name of the terminal the item sits at
    public string Location = string.Empty;
}

/// <summary>All listings for one item.</summary>
[Serializable, NetSerializable]
public sealed class OrderBookEntry
{
    public string PrototypeId = string.Empty;
    public string PrototypeName = string.Empty;
    public List<MarketOrder> SellOrders = new(); // cheapest first
    public int BestAsk => SellOrders.Count > 0 ? SellOrders[0].Price : 0;
    // #Cythisiax Added - price guide from sales over the last 14 days
    public int LastSoldPrice;
    public int AveragePrice;
    public int SalesCount;
}

/// <summary>Per-item summary row for the item directory.</summary>
[Serializable, NetSerializable]
public sealed class MarketItemSummary
{
    public string PrototypeId = string.Empty;
    public string PrototypeName = string.Empty;
    public int OrderCount;
    public int BestAsk;
    // #Cythisiax Added - directory group and last sale price for this item
    public string Category = MarketCategories.Other;
    public int LastSoldPrice;
}

/// <summary>
/// #Cythisiax Added - a parcel heading from one terminal to another, for the Deliveries tab
/// and the buyer's in transit list.
/// </summary>
[Serializable, NetSerializable]
public sealed class MarketDeliveryInfo
{
    public string ItemName = string.Empty;
    public int Quantity;
    public string From = string.Empty;
    public string To = string.Empty;
    public int Fee;
    public int MinutesWaiting;
    public bool IsMine;
}

/// <summary>Activity feed entry.</summary>
[Serializable, NetSerializable]
public sealed class MarketFeedEntry
{
    public string Text = string.Empty;
    public DateTime Time;
}

/// <summary>Deposit storage item.</summary>
[Serializable, NetSerializable]
public sealed class MarketDepositEntry
{
    public string SlotKey = string.Empty;
    public string ProtoId = string.Empty;
    public string ProtoName = string.Empty;
    public int StackCount;
    public int Quantity = 1;
}

// #Cythisiax Added - the item groups the directory can filter by, worked out from what an item can do
public static class MarketCategories
{
    public const string All = "All";
    public const string Weapons = "Weapons";
    public const string Ammo = "Ammo";
    public const string Clothing = "Armor & Clothing";
    public const string Medical = "Medical";
    public const string Food = "Food & Drink";
    public const string Materials = "Materials";
    public const string Other = "Other";

    public static readonly string[] Ordered = { All, Weapons, Ammo, Clothing, Medical, Food, Materials, Other };

    public static string Get(Robust.Shared.Prototypes.EntityPrototype proto)
    {
        var c = proto.Components;
        if (c.ContainsKey("Gun"))
            return Weapons;
        if (c.ContainsKey("CartridgeAmmo") || c.ContainsKey("BallisticAmmoProvider"))
            return Ammo;
        if (c.ContainsKey("Clothing"))
            return Clothing;
        if (c.ContainsKey("Healing") || c.ContainsKey("Hypospray") || c.ContainsKey("Pill"))
            return Medical;
        if (c.ContainsKey("Food") || c.ContainsKey("Drink"))
            return Food;
        if (c.ContainsKey("Material"))
            return Materials;
        if (c.ContainsKey("MeleeWeapon"))
            return Weapons;
        return Other;
    }
}

// ── Client → Server Messages ──────────────────────────────────────────────────

/// <summary>List an item from market storage for caps.</summary>
[Serializable, NetSerializable]
public sealed class CreateOrderMessage(string prototypeId, int quantity, int price) : BoundUserInterfaceMessage
{
    public string PrototypeId = prototypeId;
    public int Quantity = quantity;
    public int Price = price;
}

/// <summary>Cancel an active listing.</summary>
[Serializable, NetSerializable]
public sealed class CancelOrderMessage(string orderId) : BoundUserInterfaceMessage
{
    public string OrderId = orderId;
}

/// <summary>Purchase a quantity directly from an active market listing.</summary>
[Serializable, NetSerializable]
public sealed class PurchaseListingMessage(string orderId, int quantity) : BoundUserInterfaceMessage
{
    public string OrderId = orderId;
    public int Quantity = quantity;
}

/// <summary>Withdraw from personal market storage.</summary>
[Serializable, NetSerializable]
public sealed class MarketWithdrawItemMessage(string slotKey) : BoundUserInterfaceMessage
{
    public string SlotKey = slotKey;
}

/// <summary>Select a prototype to view its market book.</summary>
[Serializable, NetSerializable]
public sealed class SelectOrderBookMessage(string prototypeId) : BoundUserInterfaceMessage
{
    public string PrototypeId = prototypeId;
}

/// <summary>Immediate feedback for a market action that succeeded or failed.</summary>
[Serializable, NetSerializable]
public sealed class MarketActionResult(string message, bool success) : BoundUserInterfaceMessage
{
    public string Message = message;
    public bool Success = success;
}

// ── Server → Client State ─────────────────────────────────────────────────────

/// <summary>Full market snapshot for the viewing player.</summary>
// #Cythisiax Fixed - sent as a message to one player now. As a shared UI state, every viewer got the last
// player's storage, balance and orders whenever two people had the market open
[Serializable, NetSerializable]
public sealed class MarketStateMessage : BoundUserInterfaceMessage
{
    // Item directory (grouped by prototype)
    public List<MarketItemSummary> ItemSummaries = new();
    // Listings for the selected item
    public OrderBookEntry? SelectedOrderBook;
    // Player's own active listings
    public List<MarketOrder> MyOrders = new();
    // Player's sold or expired listings
    public List<MarketOrder> MyCompletedOrders = new();
    // Activity feed
    public List<MarketFeedEntry> Feed = new();
    // Player's deposit storage
    public List<MarketDepositEntry> DepositedItems = new();
    // #Cythisiax Added - every parcel still on the road, the player's own purchases are flagged
    public List<MarketDeliveryInfo> Deliveries = new();
    public int Bottlecaps;
    public string SelectedProtoId = string.Empty;
    public string SelectedProtoName = string.Empty;
    // #Cythisiax Added - where this terminal is, shown in the window title
    public string TerminalLocation = string.Empty;

    public string MarketName = "Wendover Free Market Exchange";
}
