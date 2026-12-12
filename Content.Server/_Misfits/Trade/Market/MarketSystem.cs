// #Cythisiax Add - Wendover Free Market Exchange server system
// #Cythisiax Changed - caps only. Bartering, NCR dollars and buy orders are gone. Items bought at a different
// terminal than the one they were listed at get sealed in a parcel for a Courier to carry over
using System.Linq;
using System.Threading.Tasks;
using Content.Server._Misfits.Territory;
using Content.Server._Misfits.Trade.Courier;
using Content.Server.Chat.Managers;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Stack;
using Content.Shared._Misfits.Currency.Components;
using Content.Shared._Misfits.Trade.Market;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Robust.Server.Containers;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Containers;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Misfits.Trade.Market;

public sealed partial class MarketSystem : EntitySystem // #Cythisiax Changed - partial, listing saves live in MarketSystem.Persistence.cs
{
    [Dependency] private readonly IServerDbManager _db = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly ContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly TerritorySystem _territory = default!;
    [Dependency] private readonly CourierSystem _courier = default!;

    private ISawmill _log = default!;
    private readonly Dictionary<string, MarketOrder> _activeOrders = new();
    // #Cythisiax Added - which terminal each listing's item sits at
    private readonly Dictionary<string, EntityUid> _orderTerminal = new();
    private readonly Dictionary<Guid, EntityUid> _playerStorage = new();
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _openMarketUis = new();
    private EntityUid? _escrowHost;
    private const string ListingSlotPrefix = "market_slot_";
    private float _purgeTimer;
    private readonly List<MarketFeedEntry> _activityFeed = new();
    private const int MaxFeedEntries = 50;
    private readonly Dictionary<Guid, string> _selectedProtoByUser = new();

    // #Cythisiax Added - listings run out after this long and the item goes back to the seller's market storage
    // #Cythisiax Added - after this long with no courier, the buyer can open their parcel at the seller's terminal
    private static readonly TimeSpan SelfPickupDelay = TimeSpan.FromMinutes(20);
    private const float PurgeInterval = 10f;
    // #Cythisiax Added - the price guide only looks at sales from the last couple of weeks
    private const int PriceHistoryDays = 14;
    private readonly Dictionary<string, List<(int Price, DateTime SoldAt)>> _salesByProto = new();
    // #Cythisiax Added - windows that just opened get their first update next tick, after the client has the window up
    private readonly HashSet<(EntityUid Terminal, EntityUid User)> _pendingOpen = new();

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("market");
        // #Cythisiax Removed - the ActivateInWorld handler. ActivatableUI always opened the window first and marked
        // the click handled, so this never ran and the window stayed empty. Opening is now caught by BoundUIOpenedEvent
        SubscribeLocalEvent<MarketTerminalComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<MarketTerminalComponent, BoundUIClosedEvent>(OnUiClosed);
        // #Cythisiax Added - hand a parcel in by using it on a terminal
        SubscribeLocalEvent<MarketTerminalComponent, InteractUsingEvent>(OnTerminalInteractUsing);
        SubscribeLocalEvent<MarketParcelComponent, ExaminedEvent>(OnParcelExamined);
        // #Cythisiax Removed - the global deposit verb on every right click. It put the right clicked thing into storage,
        // players and big objects included. Depositing is now a verb on the terminal for the item in your hand
        SubscribeLocalEvent<RoundStartedEvent>(OnRoundStarted);
        // Refresh market UIs when deposit storage contents change (grid drag-drop)
        SubscribeLocalEvent<EntInsertedIntoContainerMessage>(OnDepositContainerChanged);
        SubscribeLocalEvent<EntRemovedFromContainerMessage>(OnDepositContainerChanged);
        // #Cythisiax Fixed - Removed SubscribeLocalEvent<StackComponent, StackCountChangedEvent>:
        // it duplicated the pre-existing _NC StoreStructuredSystem directed subscription, and the
        // event bus allows only one directed subscription per component+event pair (server crashed
        // with "Duplicate Subscriptions" on startup). Stack split/merge inside market storage is
        // still covered by the container insert/remove subscriptions above.
        Subs.BuiEvents<MarketTerminalComponent>(MarketUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<CreateOrderMessage>(OnCreateOrder);
            subs.Event<PurchaseListingMessage>(OnPurchaseListing);
            subs.Event<CancelOrderMessage>(OnCancelOrder);
            subs.Event<MarketWithdrawItemMessage>(OnWithdrawItem);
            subs.Event<SelectOrderBookMessage>(OnSelectOrderBook);
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingOpen.Count > 0)
        {
            foreach (var (terminal, user) in _pendingOpen.ToList())
            {
                if (TryComp<MarketTerminalComponent>(terminal, out var comp))
                    SendState((terminal, comp), user);
            }
            _pendingOpen.Clear();
        }

        UpdateRestore(frameTime); // #Cythisiax Added - bring back last round's listings

        _purgeTimer += frameTime;
        if (_purgeTimer < PurgeInterval)
            return;
        _purgeTimer = 0;
        ExpireOldListings();
    }

    // ── Interaction ───────────────────────────────────────────────────────────

    private void OnGetVerbs(Entity<MarketTerminalComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess) return;
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("market-verb-storage"), Priority = 9, Act = () => OpenDepositStorage(user, ent) });

        // #Cythisiax Added - deposit the item in your active hand, not whatever you right clicked
        if (args.Using is { } held && !HasComp<MarketParcelComponent>(held))
            args.Verbs.Add(new AlternativeVerb { Text = Loc.GetString("market-verb-deposit"), Priority = 8, Act = () => DepositItemIntoMarket(held, ent.Owner, user) });
    }

    private void OnUiOpened(Entity<MarketTerminalComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!_openMarketUis.TryGetValue(ent.Owner, out var users))
        {
            users = new HashSet<EntityUid>();
            _openMarketUis[ent.Owner] = users;
        }
        users.Add(args.Actor);
        // #Cythisiax Added - listings come back the first time anyone opens a market, and a seller gets back
        // anything that ran out while they were away
        TryRestoreListings();
        if (TryComp<ActorComponent>(args.Actor, out var opener))
            ReturnWaitingItems(opener.PlayerSession.UserId.UserId, ent.Owner);
        _pendingOpen.Add((ent.Owner, args.Actor));
    }

    private void OnUiClosed(Entity<MarketTerminalComponent> ent, ref BoundUIClosedEvent args)
    {
        if (_openMarketUis.TryGetValue(ent.Owner, out var users))
            users.Remove(args.Actor);
    }

    /// <summary>
    /// When a deposit storage container changes (grid drag-drop), refresh that player's market UI.
    /// </summary>
    private void OnDepositContainerChanged(EntInsertedIntoContainerMessage ev)
    {
        if (_playerStorage.ContainsValue(ev.Container.Owner))
            RefreshAllMarketStates();
    }

    private void OnDepositContainerChanged(EntRemovedFromContainerMessage ev)
    {
        if (_playerStorage.ContainsValue(ev.Container.Owner))
            RefreshAllMarketStates();
    }

    // #Cythisiax Fixed - Removed the OnStackCountChanged handler: its
    // StackComponent/StackCountChangedEvent subscription duplicated the pre-existing
    // _NC StoreStructuredSystem subscription (one directed subscription per
    // component+event pair). Market UI refresh on stack changes is handled by
    // OnDepositContainerChanged (container insert/remove) above.

    /// <summary>
    /// #Cythisiax Added - a terminal is named after the map area it stands in. The Location field is only
    /// the fallback for terminals outside every area.
    /// </summary>
    public string GetLocation(Entity<MarketTerminalComponent> terminal)
    {
        return _territory.GetRegionName(terminal.Owner) ?? terminal.Comp.Location;
    }

    // ── Tradeable check ───────────────────────────────────────────────────────

    /// <summary>
    /// #Cythisiax Added - only plain items can be traded. Anything with stuff inside it, like a full backpack or
    /// a gun with a mag in it, would let a buyer get something very different from what the listing says.
    /// Liquids inside drinks and meds don't count, those are part of the item.
    /// </summary>
    private bool CanTrade(EntityUid item, out string reason)
    {
        reason = string.Empty;
        // pulling and wielding put placeholder items in your hands, and some items are glued on, none of those can be sold
        if (!HasComp<ItemComponent>(item) || HasComp<MobStateComponent>(item)
            || HasComp<VirtualItemComponent>(item) || HasComp<UnremoveableComponent>(item))
        {
            reason = Loc.GetString("market-not-item");
            return false;
        }

        if (TryComp<ContainerManagerComponent>(item, out var manager))
        {
            // #Cythisiax Fixed - read the container name from the list key, reading it off the container is blocked
            foreach (var (containerId, container) in manager.Containers)
            {
                if (containerId.StartsWith("solution@"))
                    continue;
                if (container.ContainedEntities.Count == 0)
                    continue;
                reason = Loc.GetString("market-not-empty");
                return false;
            }
        }

        return true;
    }

    // ── Deposit Storage ───────────────────────────────────────────────────────

    private EntityUid GetOrCreateDepositStorage(Guid userId, EntityCoordinates coords)
    {
        if (_playerStorage.TryGetValue(userId, out var existing) && Exists(existing)) return existing;
        var storage = Spawn("MarketDepositStorage", coords);
        _playerStorage[userId] = storage;
        return storage;
    }

    private EntityUid GetOrCreateDepositStorage(EntityUid terminal, EntityUid user)
    {
        if (!TryComp<ActorComponent>(user, out var actor)) return EntityUid.Invalid;
        return GetOrCreateDepositStorage(actor.PlayerSession.UserId.UserId, Transform(terminal).Coordinates);
    }

    private void OpenDepositStorage(EntityUid user, Entity<MarketTerminalComponent> terminal)
    {
        if (!TryComp<ActorComponent>(user, out var actor)) return;
        var storage = GetOrCreateDepositStorage(terminal.Owner, user);
        if (storage == EntityUid.Invalid) return;
        // #Cythisiax Added - move the hidden storage box to this terminal first. Storage windows close past 2 tiles,
        // so a box left at another terminal would shut the window right away
        _xform.SetCoordinates(storage, Transform(terminal.Owner).Coordinates);
        _ui.OpenUi(storage, StorageComponent.StorageUiKey.Key, actor.PlayerSession);
    }

    private void DepositItemIntoMarket(EntityUid item, EntityUid terminal, EntityUid user)
    {
        if (!TryComp<ActorComponent>(user, out _)) return;
        if (!CanTrade(item, out var reason))
        {
            _popup.PopupEntity(reason, user, user);
            return;
        }

        var storage = GetOrCreateDepositStorage(terminal, user);
        if (storage == EntityUid.Invalid || !TryComp<StorageComponent>(storage, out var sc)) return;
        // #Cythisiax Changed - tries to fit it on the grid, and if the grid is full it goes in anyway so nothing bounces
        if (!_storage.Insert(storage, item, out _, user: user, storageComp: sc, playSound: false)
            && !_container.Insert(item, sc.Container))
        {
            _popup.PopupEntity(Loc.GetString("market-storage-full"), user, user);
            return;
        }
        RefreshAllMarketStates();
    }

    /// <summary>
    /// #Cythisiax Added - puts an item into a player's market storage even when they're not around.
    /// Uses the normal insert first and forces it in if the grid is full, so nothing gets lost.
    /// </summary>
    private void PutInPlayerStorage(Guid userId, EntityUid item, EntityCoordinates coords)
    {
        var storageUid = GetOrCreateDepositStorage(userId, coords);
        if (!TryComp<StorageComponent>(storageUid, out var storage))
            return;
        if (_storage.Insert(storageUid, item, out _, storageComp: storage, playSound: false))
            return;
        _container.Insert(item, storage.Container);
    }

    private void OnWithdrawItem(Entity<MarketTerminalComponent> terminal, ref MarketWithdrawItemMessage msg)
    {
        if (!TryComp<ActorComponent>(msg.Actor, out var actor))
            return;

        var user = msg.Actor;
        if (!_playerStorage.TryGetValue(actor.PlayerSession.UserId.UserId, out var storage) || !Exists(storage)
            || !TryComp<StorageComponent>(storage, out var sc)) return;
        EntityUid? toRemove = null;
        foreach (var c in sc.Container.ContainedEntities)
        {
            if (c.ToString() != msg.SlotKey)
                continue;

            toRemove = c;
            break;
        }

        if (toRemove == null)
            return;

        _container.Remove(toRemove.Value, sc.Container);
        if (!_hands.TryPickupAnyHand(user, toRemove.Value))
            _xform.DropNextTo(toRemove.Value, user);
        RefreshAllMarketStates();
    }

    private void OnSelectOrderBook(Entity<MarketTerminalComponent> terminal, ref SelectOrderBookMessage msg)
    {
        if (!TryComp<ActorComponent>(msg.Actor, out var actor))
            return;

        var uid = actor.PlayerSession.UserId.UserId;
        if (string.IsNullOrWhiteSpace(msg.PrototypeId))
            return;

        _selectedProtoByUser[uid] = msg.PrototypeId;
        SendState(terminal, msg.Actor);
    }

    // ── Listings and purchases ────────────────────────────────────────────────

    private void OnCreateOrder(Entity<MarketTerminalComponent> terminal, ref CreateOrderMessage msg)
    {
        if (!TryComp<ActorComponent>(msg.Actor, out var actor))
            return;

        var session = actor.PlayerSession;
        var user = session.AttachedEntity;
        if (user == null || user == EntityUid.Invalid) return;
        var userId = session.UserId;
        var charName = MetaData(user.Value).EntityName;
        var orderId = Guid.NewGuid().ToString();

        if (msg.Quantity <= 0 || msg.Price <= 0 || msg.Price > int.MaxValue / msg.Quantity)
        {
            SendResult(terminal, msg.Actor, "Choose a valid quantity and price.", false);
            return;
        }

        // #Cythisiax Removed - no cap on how many listings one player can have up

        if (!_playerStorage.TryGetValue(userId.UserId, out var storageUid) || !Exists(storageUid)
            || !TryComp<StorageComponent>(storageUid, out var storage))
        {
            SendResult(terminal, msg.Actor, "Deposit the item into market storage first.", false);
            return;
        }

        var prototypeId = msg.PrototypeId;
        var sameType = storage.Container.ContainedEntities
            .Where(c => MetaData(c).EntityPrototype?.ID == prototypeId).ToList();
        if (sameType.Count == 0)
        {
            SendResult(terminal, msg.Actor, "That item is no longer in market storage.", false);
            return;
        }

        // #Cythisiax Added - pick a copy that's empty inside. Items dragged into storage skip the deposit check, so check again here
        var item = sameType.FirstOrDefault(c => CanTrade(c, out _));
        if (item == EntityUid.Invalid)
        {
            CanTrade(sameType[0], out var reason);
            SendResult(terminal, msg.Actor, reason, false);
            return;
        }

        EntityUid escrowItem;
        if (TryComp(item, out StackComponent? stack) && stack != null)
        {
            if (stack.Count < msg.Quantity)
            {
                SendResult(terminal, msg.Actor, "The stored stack does not contain that quantity.", false);
                return;
            }

            if (stack.Count > msg.Quantity)
            {
                var split = _stack.Split(item, msg.Quantity, Transform(storageUid).Coordinates, stack);
                if (split == null)
                {
                    SendResult(terminal, msg.Actor, "The item stack could not be split.", false);
                    return;
                }

                escrowItem = split.Value;
            }
            else
            {
                _container.Remove(item, storage.Container);
                escrowItem = item;
            }
        }
        else
        {
            if (msg.Quantity != 1)
            {
                SendResult(terminal, msg.Actor, "Non-stackable items must be listed one at a time.", false);
                return;
            }

            _container.Remove(item, storage.Container);
            escrowItem = item;
        }

        var escrowHost = GetOrCreateEscrowHost(terminal.Owner);
        var escrowContainer = _container.EnsureContainer<ContainerSlot>(escrowHost, $"{ListingSlotPrefix}{orderId}");
        if (!_container.Insert(escrowItem, escrowContainer))
        {
            _container.Insert(escrowItem, storage.Container);
            SendResult(terminal, msg.Actor, "The market could not escrow that item.", false);
            return;
        }

        var protoName = _proto.TryIndex<EntityPrototype>(msg.PrototypeId, out var p) ? p.Name : msg.PrototypeId;
        // #Cythisiax Added - remember the character's wallet name so sale caps go to this exact character
        var sellerCharacter = TryComp<PersistentCurrencyComponent>(user.Value, out var wallet) && !string.IsNullOrEmpty(wallet.CharacterName)
            ? wallet.CharacterName
            : charName;
        var order = new MarketOrder
        {
            OrderId = orderId, PrototypeId = msg.PrototypeId, PrototypeName = protoName,
            Quantity = msg.Quantity, Price = msg.Price,
            OwnerName = charName, OwnerId = userId.UserId,
            // #Cythisiax Changed - listings now run out after ListingLifetime instead of a 3 day timer nothing checked
            CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow + ListingLifetime,
            SellerCharacter = sellerCharacter,
            Location = GetLocation(terminal),
        };

        _activeOrders[orderId] = order;
        _orderTerminal[orderId] = terminal.Owner;
        SaveListing(order); // #Cythisiax Added - keeps it across rounds
        _selectedProtoByUser[userId.UserId] = msg.PrototypeId;
        PushFeed($"{charName} listed {order.Quantity}x {order.PrototypeName} at {order.Location}");
        SendResult(terminal, msg.Actor, "Listing placed on the market.", true);
        RefreshAllMarketStates();
    }

    private void OnPurchaseListing(Entity<MarketTerminalComponent> terminal, ref PurchaseListingMessage msg)
    {
        if (!TryComp<ActorComponent>(msg.Actor, out var actor) || actor.PlayerSession.AttachedEntity is not { } buyer)
            return;
        if (!_activeOrders.TryGetValue(msg.OrderId, out var order) || order.Status != "Active")
        {
            SendResult(terminal, msg.Actor, "That listing is no longer available.", false);
            return;
        }
        var buyerId = actor.PlayerSession.UserId.UserId;
        var remaining = order.Quantity - order.FulfilledQty;
        if (order.OwnerId == buyerId || msg.Quantity <= 0 || msg.Quantity > remaining)
        {
            SendResult(terminal, msg.Actor, order.OwnerId == buyerId
                ? "You cannot purchase your own listing."
                : $"Choose a quantity between 1 and {remaining}.", false);
            return;
        }

        if (_escrowHost is not { } escrowHost || !Exists(escrowHost)
            || !_container.TryGetContainer(escrowHost, $"{ListingSlotPrefix}{order.OrderId}", out var listingContainer)
            || listingContainer is not ContainerSlot slot || slot.ContainedEntity is not { } listedItem)
        {
            SendResult(terminal, msg.Actor, "The listing escrow is unavailable; no payment was taken.", false);
            return;
        }

        var total = checked(order.Price * msg.Quantity);
        if (!TryDeductCaps(buyer, total))
        {
            SendResult(terminal, msg.Actor, "You do not have enough caps for that purchase.", false);
            return;
        }

        EntityUid purchased;
        if (TryComp(listedItem, out StackComponent? stack) && stack.Count > msg.Quantity)
        {
            var split = _stack.Split(listedItem, msg.Quantity, Transform(escrowHost).Coordinates, stack);
            if (split == null)
            {
                RefundCaps(buyer, total);
                SendResult(terminal, msg.Actor, "The listed stack could not be split; payment was refunded.", false);
                return;
            }
            purchased = split.Value;
        }
        else
        {
            _container.Remove(listedItem, slot);
            purchased = listedItem;
        }

        order.FulfilledQty += msg.Quantity;
        if (order.FulfilledQty >= order.Quantity)
            order.Status = "Fulfilled";
        // #Cythisiax Added - sold out drops the save, part of a stack sold re-saves what's left
        if (order.Status == "Fulfilled")
            ForgetListing(order.OrderId);
        else
            SaveListing(order);

        // the seller always gets their 90 percent now. The 10 percent cut rides with the parcel for the courier,
        // and on a same terminal sale it's just the market's fee
        var fee = total / 10;
        CreditSeller(order, total - fee);

        var buyerName = MetaData(buyer).EntityName;
        RecordSale(order, buyerId, buyerName);

        // #Cythisiax Added - bought somewhere else than where it's listed, so it ships as a parcel
        if (_orderTerminal.TryGetValue(order.OrderId, out var origin) && origin != terminal.Owner
            && TryComp<MarketTerminalComponent>(origin, out var originComp))
        {
            var fromName = GetLocation((origin, originComp));
            ShipParcel(purchased, msg.Quantity, order, (origin, originComp), terminal, buyer, buyerId, buyerName, fee);
            // #Cythisiax Changed - no route in the public feed, otherwise couriers could match a purchase to the parcel they carry
            PushFeed($"{buyerName} bought {msg.Quantity}x {order.PrototypeName}");
            SendResult(terminal, msg.Actor,
                $"Bought {msg.Quantity}x {order.PrototypeName}. It ships from {fromName}, a courier will bring it here.", true);
            RefreshAllMarketStates();
            return;
        }

        if (!_hands.TryPickupAnyHand(buyer, purchased))
            _xform.DropNextTo(purchased, buyer);

        PushFeed($"{buyerName} bought {msg.Quantity}x {order.PrototypeName}");
        SendResult(terminal, msg.Actor, $"Purchased {msg.Quantity}x {order.PrototypeName}.", true);
        RefreshAllMarketStates();
    }

    private void OnCancelOrder(Entity<MarketTerminalComponent> terminal, ref CancelOrderMessage msg)
    {
        if (!TryComp<ActorComponent>(msg.Actor, out var actor))
            return;

        var user = actor.PlayerSession.AttachedEntity;
        if (user == null || user == EntityUid.Invalid) return;
        if (!_activeOrders.TryGetValue(msg.OrderId, out var order) || order.Status != "Active") return;
        if (order.OwnerId != actor.PlayerSession.UserId.UserId) return;
        order.Status = "Cancelled";
        // #Cythisiax Changed - the unsold item goes back to market storage, since you might be cancelling from another town
        if (_escrowHost is { } escrowHost && Exists(escrowHost))
        {
            var sn = $"{ListingSlotPrefix}{msg.OrderId}";
            if (_container.TryGetContainer(escrowHost, sn, out var c) && c is ContainerSlot slot && slot.ContainedEntity is { } item)
            {
                _container.Remove(item, slot);
                PutInPlayerStorage(order.OwnerId, item, Transform(terminal.Owner).Coordinates);
            }
        }
        ForgetListing(msg.OrderId); // #Cythisiax Added
        SendResult(terminal, msg.Actor, "Listing cancelled. The unsold item is back in your market storage.", true);
        RefreshAllMarketStates();
    }

    private EntityUid GetOrCreateEscrowHost(EntityUid terminal)
    {
        if (_escrowHost is { } existing && Exists(existing))
            return existing;
        _escrowHost = Spawn("MarketDepositStorage", Transform(terminal).Coordinates);
        return _escrowHost.Value;
    }

    // ── Parcels and couriers ──────────────────────────────────────────────────

    /// <summary>
    /// #Cythisiax Added - seals the bought item in a parcel at the seller's terminal, addressed to the buyer's terminal,
    /// and tells every courier there's a job.
    /// </summary>
    private void ShipParcel(EntityUid item, int quantity, MarketOrder order, Entity<MarketTerminalComponent> origin,
        Entity<MarketTerminalComponent> destination, EntityUid buyer, Guid buyerId, string buyerName, int fee)
    {
        var parcel = Spawn("MarketParcel", Transform(origin.Owner).Coordinates);
        var comp = EnsureComp<MarketParcelComponent>(parcel);
        comp.OrderId = order.OrderId;
        comp.ItemName = order.PrototypeName;
        comp.Quantity = quantity;
        comp.Origin = origin.Owner;
        comp.OriginName = GetLocation(origin);
        comp.Destination = destination.Owner;
        comp.DestinationName = GetLocation(destination);
        comp.BuyerId = buyerId;
        comp.BuyerName = buyerName;
        comp.SellerId = order.OwnerId;
        comp.Fee = fee;
        comp.CreatedAt = DateTime.UtcNow;

        var slot = _container.EnsureContainer<ContainerSlot>(parcel, MarketParcelComponent.ContainerId);
        _container.Insert(item, slot);
        _meta.SetEntityName(parcel, Loc.GetString("market-parcel-name", ("destination", comp.DestinationName)));

        // #Cythisiax Changed - couriers get a proper job offer they can accept or decline
        _courier.CreateMarketMission(parcel, comp.ItemName, comp.OriginName, comp.DestinationName, fee, buyer, buyerId, order.OwnerId);
    }

    private void OnParcelExamined(Entity<MarketParcelComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;
        args.PushMarkup(Loc.GetString("market-parcel-examine", // #Cythisiax Changed - no item name, the parcel is sealed
            ("from", ent.Comp.OriginName), ("to", ent.Comp.DestinationName), ("fee", ent.Comp.Fee)));
    }

    private void OnTerminalInteractUsing(Entity<MarketTerminalComponent> terminal, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<MarketParcelComponent>(args.Used, out var parcel))
            return;
        args.Handled = true;

        var user = args.User;
        if (terminal.Owner == parcel.Destination)
        {
            DeliverParcel((args.Used, parcel), terminal, user);
            return;
        }

        // the buyer can give up on a courier and open it where it was listed, after a while
        if (terminal.Owner == parcel.Origin && TryComp<ActorComponent>(user, out var actor)
            && actor.PlayerSession.UserId.UserId == parcel.BuyerId)
        {
            if (DateTime.UtcNow - parcel.CreatedAt >= SelfPickupDelay)
            {
                DeliverParcel((args.Used, parcel), terminal, user);
                return;
            }

            var wait = (int) Math.Ceiling((SelfPickupDelay - (DateTime.UtcNow - parcel.CreatedAt)).TotalMinutes);
            _popup.PopupEntity(Loc.GetString("market-parcel-self-wait", ("minutes", wait)), user, user);
            return;
        }

        _popup.PopupEntity(Loc.GetString("market-parcel-wrong-terminal", ("to", parcel.DestinationName)), user, user);
    }

    /// <summary>
    /// #Cythisiax Added - opens the parcel into the buyer's market storage. A courier who isn't the buyer or the seller
    /// gets the held back 10 percent. Anyone else just moved it for free.
    /// </summary>
    private void DeliverParcel(Entity<MarketParcelComponent> parcel, Entity<MarketTerminalComponent> terminal, EntityUid user)
    {
        if (parcel.Comp.Delivered)
            return;
        parcel.Comp.Delivered = true;

        var coords = Transform(terminal.Owner).Coordinates;
        if (_container.TryGetContainer(parcel.Owner, MarketParcelComponent.ContainerId, out var slot))
        {
            foreach (var item in slot.ContainedEntities.ToList())
            {
                _container.Remove(item, slot);
                PutInPlayerStorage(parcel.Comp.BuyerId, item, coords);
            }
        }

        // the courier job decides who gets the cut, only whoever took the job, or any courier if nobody did
        var paid = _courier.CompleteMarketDelivery(parcel.Owner, user, parcel.Comp.BuyerId, parcel.Comp.SellerId);

        _popup.PopupEntity(paid
            ? Loc.GetString("market-parcel-delivered-paid", ("fee", parcel.Comp.Fee))
            : Loc.GetString("market-parcel-delivered"), user, user);

        if (_players.TryGetSessionById(new NetUserId(parcel.Comp.BuyerId), out var buyerSession))
        {
            _chat.DispatchServerMessage(buyerSession, Loc.GetString("market-parcel-arrived",
                ("item", parcel.Comp.ItemName), ("at", GetLocation(terminal))));
        }

        PushFeed($"{parcel.Comp.Quantity}x {parcel.Comp.ItemName} arrived at {GetLocation(terminal)}");
        QueueDel(parcel.Owner);
        RefreshAllMarketStates();
    }

    // ── Expiry ────────────────────────────────────────────────────────────────

    /// <summary>
    /// #Cythisiax Added - listings past their time get pulled and the unsold item goes back into the
    /// seller's market storage, so they can collect it even if they were away.
    /// </summary>
    private void ExpireOldListings()
    {
        var now = DateTime.UtcNow;
        var changed = false;
        foreach (var order in _activeOrders.Values)
        {
            if (order.Status != "Active" || now < order.ExpiresAt)
                continue;

            order.Status = "Expired";
            changed = true;

            // #Cythisiax Changed - a seller who isn't around keeps it saved in escrow, they get it the next time
            // they open a market window, even rounds later
            if (!SellerOnline(order.OwnerId))
            {
                MarkSavedExpired(order.OrderId);
                PushFeed($"{order.OwnerName}'s listing of {order.PrototypeName} ran out");
                continue;
            }

            ForgetListing(order.OrderId);
            if (_escrowHost is { } escrowHost && Exists(escrowHost)
                && _container.TryGetContainer(escrowHost, $"{ListingSlotPrefix}{order.OrderId}", out var c)
                && c is ContainerSlot slot && slot.ContainedEntity is { } item)
            {
                _container.Remove(item, slot);
                PutInPlayerStorage(order.OwnerId, item, Transform(escrowHost).Coordinates);
            }

            PushFeed($"{order.OwnerName}'s listing of {order.PrototypeName} ran out");
        }

        if (changed)
            RefreshAllMarketStates();
    }

    // ── Price history ─────────────────────────────────────────────────────────

    /// <summary>
    /// #Cythisiax Added - logs every sale to the database and keeps it in memory for the price guide.
    /// Price is per unit.
    /// </summary>
    private void RecordSale(MarketOrder order, Guid buyerId, string buyerName)
    {
        var now = DateTime.UtcNow;
        _salesByProto.GetOrNew(order.PrototypeId).Add((order.Price, now));

        var sale = new MarketSale
        {
            ListingId = Guid.TryParse(order.OrderId, out var listingId) ? listingId : Guid.Empty,
            ItemProto = order.PrototypeId,
            Price = order.Price,
            Currency = "Bottlecaps",
            SellerId = order.OwnerId,
            SellerName = order.SellerCharacter,
            BuyerId = buyerId,
            BuyerName = buyerName,
            SoldAt = now,
        };
        _ = SaveSaleAsync(sale);
    }

    private async Task SaveSaleAsync(MarketSale sale)
    {
        try
        {
            await _db.AddMarketSaleAsync(sale);
        }
        catch (Exception ex) { _log.Error($"SaveSaleAsync failed: {ex}"); }
    }

    private async Task LoadSalesAsync()
    {
        var started = DateTime.UtcNow;
        try
        {
            var sales = await _db.GetRecentMarketSalesAsync(PriceHistoryDays);
            var fresh = new Dictionary<string, List<(int Price, DateTime SoldAt)>>();
            foreach (var sale in sales)
            {
                // older barter rows priced in items, not caps, so they'd wreck the guide
                if (sale.Currency != "Bottlecaps")
                    continue;
                fresh.GetOrNew(sale.ItemProto).Add((sale.Price, sale.SoldAt));
            }

            // keep sales made while this was loading
            foreach (var (proto, list) in _salesByProto)
            {
                foreach (var entry in list)
                {
                    if (entry.SoldAt >= started)
                        fresh.GetOrNew(proto).Add(entry);
                }
            }

            _salesByProto.Clear();
            foreach (var (proto, list) in fresh)
                _salesByProto[proto] = list;
            RefreshAllMarketStates();
        }
        catch (Exception ex) { _log.Error($"LoadSalesAsync failed: {ex}"); }
    }

    private (int Last, int Average, int Count) GetPriceGuide(string prototypeId)
    {
        if (!_salesByProto.TryGetValue(prototypeId, out var sales) || sales.Count == 0)
            return (0, 0, 0);

        var since = DateTime.UtcNow.AddDays(-PriceHistoryDays);
        var recent = sales.Where(s => s.SoldAt >= since).ToList();
        if (recent.Count == 0)
            return (0, 0, 0);

        var last = recent.MaxBy(s => s.SoldAt).Price;
        var average = (int) Math.Round(recent.Average(s => s.Price));
        return (last, average, recent.Count);
    }

    // ── Caps Helpers ──────────────────────────────────────────────────────────

    public bool TryDeductCaps(EntityUid user, int amount)
    {
        if (amount <= 0) return true;
        if (!TryComp<PersistentCurrencyComponent>(user, out var w) || w.Bottlecaps < amount) return false;
        w.Bottlecaps -= amount;
        Dirty(user, w);
        SaveWallet(w);
        return true;
    }

    private void RefundCaps(EntityUid user, int amount)
    {
        TryCreditWallet(user, amount);
    }

    // #Cythisiax Added - adds caps to a live character's wallet and saves it
    public bool TryCreditWallet(EntityUid user, int amount)
    {
        if (amount <= 0 || !TryComp<PersistentCurrencyComponent>(user, out var w)) return false;
        w.Bottlecaps += amount;
        Dirty(user, w);
        SaveWallet(w);
        return true;
    }

    private void SaveWallet(PersistentCurrencyComponent w)
    {
        if (w.UserId != null && w.CharacterName != null && Guid.TryParse(w.UserId, out var pid))
            _ = PersistCurrencyAsync(pid, w.CharacterName, w.Bottlecaps, w.NcrDollars, w.Silver, w.Gold);
    }

    // #Cythisiax Fixed - only pays a live body when it's the same character that made the listing.
    // Before, the caps went to whatever character the seller happened to be playing
    private void CreditSeller(MarketOrder order, int amount)
    {
        if (amount <= 0) return;
        var actors = EntityQueryEnumerator<ActorComponent, PersistentCurrencyComponent>();
        while (actors.MoveNext(out var uid, out var actor, out var wallet))
        {
            if (actor.PlayerSession.UserId.UserId != order.OwnerId || wallet.CharacterName != order.SellerCharacter)
                continue;

            TryCreditWallet(uid, amount);
            return;
        }

        _ = CreditOfflineSellerAsync(order.OwnerId, order.SellerCharacter, amount);
    }

    /// <summary>
    /// #Cythisiax Added - pays a character by name. Goes to their wallet if they're playing that character now,
    /// otherwise straight into the saved caps for next time. Couriers use this for pay and refunds.
    /// </summary>
    public void CreditCharacter(Guid userId, string character, int amount)
    {
        CreditSeller(new MarketOrder { OwnerId = userId, SellerCharacter = character }, amount);
    }

    private async Task PersistCurrencyAsync(Guid sellerId, string name, int caps, int ncr, int silver, int gold)
    {
        try
        {
            await _db.UpsertCharacterCurrencyAsync(sellerId, name, caps, ncr, silver, gold);
        }
        catch (Exception ex) { _log.Error($"PersistCurrencyAsync failed: {ex}"); }
    }

    private async Task CreditOfflineSellerAsync(Guid sellerId, string name, int amount)
    {
        if (amount <= 0) return;
        try
        {
            var row = await _db.GetCharacterCurrencyAsync(sellerId, name);
            var caps = (row?.Bottlecaps ?? 0) + amount;
            await _db.UpsertCharacterCurrencyAsync(sellerId, name, caps, row?.NcrDollars ?? 0, row?.Silver ?? 0, row?.Gold ?? 0);
        }
        catch (Exception ex) { _log.Error($"CreditOfflineSellerAsync failed: {ex}"); }
    }

    // ── Feed & State ──────────────────────────────────────────────────────────

    private void PushFeed(string text)
    {
        _activityFeed.Insert(0, new MarketFeedEntry { Text = text, Time = DateTime.UtcNow });
        if (_activityFeed.Count > MaxFeedEntries) _activityFeed.RemoveAt(_activityFeed.Count - 1);
    }

    private void SendResult(Entity<MarketTerminalComponent> terminal, EntityUid actor, string message, bool success)
    {
        _ui.ServerSendUiMessage(terminal.Owner, MarketUiKey.Key, new MarketActionResult(message, success), actor);
    }

    private void RefreshAllMarketStates()
    {
        foreach (var terminal in _openMarketUis.Keys.ToList())
        {
            if (!TryComp<MarketTerminalComponent>(terminal, out var component))
                continue;
            RefreshMarketState((terminal, component));
        }
    }

    private void RefreshMarketState(Entity<MarketTerminalComponent> terminal)
    {
        if (!_openMarketUis.TryGetValue(terminal.Owner, out var openUsers))
            return;
        foreach (var user in openUsers.ToList())
        {
            if (!_ui.IsUiOpen(terminal.Owner, MarketUiKey.Key, user))
            {
                openUsers.Remove(user);
                continue;
            }
            SendState(terminal, user);
        }
    }

    // #Cythisiax Fixed - each player gets their own copy as a message. SetUiState is shared by everyone looking at the terminal
    private void SendState(Entity<MarketTerminalComponent> terminal, EntityUid user)
    {
        _ui.ServerSendUiMessage(terminal.Owner, MarketUiKey.Key, BuildState(terminal, user), user);
    }

    private MarketStateMessage BuildState(Entity<MarketTerminalComponent> terminal, EntityUid user)
    {
        var state = new MarketStateMessage
        {
            Feed = new List<MarketFeedEntry>(_activityFeed),
            TerminalLocation = GetLocation(terminal),
        };
        if (TryComp<PersistentCurrencyComponent>(user, out var w))
            state.Bottlecaps = w.Bottlecaps;

        var now = DateTime.UtcNow;
        var activeOrders = _activeOrders.Values.Where(o => o.Status == "Active").ToList();
        foreach (var order in activeOrders)
            order.MinutesLeft = Math.Max(0, (int) Math.Ceiling((order.ExpiresAt - now).TotalMinutes));
        state.ItemSummaries = BuildItemSummaries(activeOrders);

        var uid = TryComp<ActorComponent>(user, out var actor) ? actor.PlayerSession.UserId.UserId : Guid.Empty;

        // #Cythisiax Added - every parcel still on the road
        var parcels = EntityQueryEnumerator<MarketParcelComponent>();
        while (parcels.MoveNext(out var parcel))
        {
            if (parcel.Delivered)
                continue;
            // #Cythisiax Changed - only the buyer sees what's in their own parcel. Everyone else, couriers included, just sees a sealed parcel
            var mine = uid != Guid.Empty && parcel.BuyerId == uid;
            state.Deliveries.Add(new MarketDeliveryInfo
            {
                ItemName = mine ? parcel.ItemName : string.Empty,
                Quantity = mine ? parcel.Quantity : 0,
                From = parcel.OriginName,
                To = parcel.DestinationName,
                Fee = parcel.Fee,
                MinutesWaiting = (int) (now - parcel.CreatedAt).TotalMinutes,
                IsMine = mine,
            });
        }

        if (uid != Guid.Empty)
        {
            state.MyOrders = _activeOrders.Values.Where(o => o.OwnerId == uid && o.Status == "Active").ToList();
            // #Cythisiax Changed - finished list also shows listings that ran out
            state.MyCompletedOrders = _activeOrders.Values.Where(o => o.OwnerId == uid && o.Status is ("Fulfilled" or "Expired")).ToList();

            var selectedProtoId = GetSelectedPrototypeId(uid, activeOrders);
            if (!string.IsNullOrWhiteSpace(selectedProtoId))
            {
                state.SelectedProtoId = selectedProtoId;
                state.SelectedProtoName = GetPrototypeName(selectedProtoId, state.ItemSummaries, activeOrders);
                state.SelectedOrderBook = BuildOrderBook(selectedProtoId, state.SelectedProtoName, activeOrders);
            }

            if (_playerStorage.TryGetValue(uid, out var storage) && Exists(storage)
                && TryComp<StorageComponent>(storage, out var sc) && sc.Container != null)
            {
                foreach (var item in sc.Container.ContainedEntities)
                {
                    var meta = MetaData(item);
                    state.DepositedItems.Add(new MarketDepositEntry
                    {
                        SlotKey = item.ToString(),
                        // #Cythisiax Add - Slot key is the exact entity id so withdraw
                        // can target the right entry inside multi-item market storage.
                        ProtoId = meta.EntityPrototype?.ID ?? "",
                        ProtoName = meta.EntityPrototype?.Name ?? meta.EntityName,
                        StackCount = TryComp<StackComponent>(item, out var stack) ? stack.Count : 0,
                        Quantity = TryComp<StackComponent>(item, out var quantityStack) ? quantityStack.Count : 1,
                    });
                }
            }
        }
        state.MarketName = "Wendover Free Market Exchange";
        return state;
    }

    private string GetSelectedPrototypeId(Guid userId, List<MarketOrder> activeOrders)
    {
        if (_selectedProtoByUser.TryGetValue(userId, out var selected) && !string.IsNullOrWhiteSpace(selected))
            return selected;

        var first = activeOrders.FirstOrDefault();
        if (first == null)
            return string.Empty;

        _selectedProtoByUser[userId] = first.PrototypeId;
        return first.PrototypeId;
    }

    private static string GetPrototypeName(string prototypeId, List<MarketItemSummary> summaries, List<MarketOrder> activeOrders)
    {
        var summary = summaries.FirstOrDefault(s => s.PrototypeId == prototypeId);
        if (!string.IsNullOrWhiteSpace(summary?.PrototypeName))
            return summary.PrototypeName;

        var order = activeOrders.FirstOrDefault(o => o.PrototypeId == prototypeId);
        return !string.IsNullOrWhiteSpace(order?.PrototypeName) ? order.PrototypeName : prototypeId;
    }

    private List<MarketItemSummary> BuildItemSummaries(List<MarketOrder> activeOrders)
    {
        var summaries = new List<MarketItemSummary>();
        foreach (var group in activeOrders.GroupBy(o => o.PrototypeId))
        {
            var orders = group.ToList();
            summaries.Add(new MarketItemSummary
            {
                PrototypeId = group.Key,
                PrototypeName = orders.FirstOrDefault()?.PrototypeName ?? group.Key,
                OrderCount = orders.Count,
                BestAsk = orders.Min(o => o.Price),
                Category = _proto.TryIndex<EntityPrototype>(group.Key, out var proto) ? MarketCategories.Get(proto) : MarketCategories.Other,
                LastSoldPrice = GetPriceGuide(group.Key).Last,
            });
        }

        return summaries
            .OrderBy(s => s.PrototypeName)
            .ThenBy(s => s.PrototypeId)
            .ToList();
    }

    private OrderBookEntry? BuildOrderBook(string prototypeId, string prototypeName, List<MarketOrder> activeOrders)
    {
        var orders = activeOrders.Where(o => o.PrototypeId == prototypeId).ToList();
        var guide = GetPriceGuide(prototypeId);
        // #Cythisiax Changed - still show the price guide when nothing is listed right now
        if (orders.Count == 0 && guide.Count == 0)
            return null;

        return new OrderBookEntry
        {
            PrototypeId = prototypeId,
            PrototypeName = prototypeName,
            SellOrders = orders.OrderBy(o => o.Price).ThenBy(o => o.CreatedAt).ToList(),
            LastSoldPrice = guide.Last,
            AveragePrice = guide.Average,
            SalesCount = guide.Count,
        };
    }

    // ── Round lifecycle ───────────────────────────────────────────────────────

    private void OnRoundStarted(RoundStartedEvent args)
    {
        _activeOrders.Clear(); _orderTerminal.Clear(); _openMarketUis.Clear(); _activityFeed.Clear();
        _pendingOpen.Clear();
        foreach (var storage in _playerStorage.Values)
            if (Exists(storage)) QueueDel(storage);
        _playerStorage.Clear();
        if (_escrowHost is { } escrow && Exists(escrow)) QueueDel(escrow);
        _escrowHost = null;
        _selectedProtoByUser.Clear();
        StartRestore(); // #Cythisiax Added - last round's listings come back once terminals are up
        // #Cythisiax Added - refill the price guide from the database each round
        _ = LoadSalesAsync();
    }
}
