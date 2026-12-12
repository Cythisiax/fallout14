// #Cythisiax Added - market listings last up to 3 days and carry over between rounds.
// Every listed item is saved whole to its own little file, same way bunkers save their stuff, so ammo,
// charge and whatever's inside come back exactly as listed. A list file next to them keeps the price and seller.
using System.IO;
using System.Text;
using System.Text.Json;
using Content.Shared._Misfits.Trade.Market;
using Robust.Shared.ContentPack;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Network;

namespace Content.Server._Misfits.Trade.Market;

public sealed partial class MarketSystem
{
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly MapLoaderSystem _loader = default!;

    /// <summary>How long a listing stays up, across as many rounds as that takes.</summary>
    private static readonly TimeSpan ListingLifetime = TimeSpan.FromDays(3);

    /// <summary>Give admin placed terminals a moment to spawn back in before putting listings on them.</summary>
    private const float RestoreDelay = 30f;

    private const string IndexFile = "listings.json";

    /// <summary>Everything we know about saved listings, keyed by order id.</summary>
    private readonly Dictionary<string, SavedListing> _saved = new();

    private bool _restorePending;
    private float _restoreTimer;

    private sealed class SavedListing
    {
        public string OrderId { get; set; } = string.Empty;
        public string PrototypeId { get; set; } = string.Empty;
        public string PrototypeName { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public int FulfilledQty { get; set; }
        public int Price { get; set; }
        public string OwnerName { get; set; } = string.Empty;
        public Guid OwnerId { get; set; }
        public string SellerCharacter { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        /// <summary>Active, or Expired when it ran out while the seller was away and is waiting for them.</summary>
        public string Status { get; set; } = "Active";
        public string ItemFile { get; set; } = string.Empty;
    }

    private string Folder => Path.Combine(_resources.UserData.RootDir ?? throw new IOException("Server storage unavailable."), "f14_market");

    /// <summary>Only plain file names inside our own folder, nothing that walks out of it.</summary>
    private string SafePath(string filename)
    {
        if (filename != Path.GetFileName(filename) || filename.Length == 0)
            throw new IOException("Bad market save file name.");
        return Path.Combine(Folder, filename);
    }

    private void StartRestore()
    {
        _saved.Clear();
        _restorePending = true;
        _restoreTimer = 0;
    }

    private void UpdateRestore(float frameTime)
    {
        if (!_restorePending)
            return;
        _restoreTimer += frameTime;
        if (_restoreTimer >= RestoreDelay)
            TryRestoreListings();
    }

    /// <summary>
    /// Puts last round's listings back on the market. Runs once a terminal exists, either after a short
    /// wait or the moment someone opens a market window, whichever is first.
    /// </summary>
    private void TryRestoreListings()
    {
        if (!_restorePending)
            return;

        var terminals = new List<Entity<MarketTerminalComponent>>();
        var query = EntityQueryEnumerator<MarketTerminalComponent>();
        while (query.MoveNext(out var uid, out var comp))
            terminals.Add((uid, comp));
        if (terminals.Count == 0)
            return;

        _restorePending = false;

        List<SavedListing> list;
        try
        {
            var index = SafePath(IndexFile);
            if (!File.Exists(index))
                return;
            list = JsonSerializer.Deserialize<List<SavedListing>>(File.ReadAllText(index)) ?? new();
        }
        catch (Exception e)
        {
            _log.Error($"Market listings could not be read, nothing was restored: {e}");
            return;
        }

        var restored = 0;
        foreach (var saved in list)
        {
            try
            {
                var path = SafePath(saved.ItemFile);
                if (!File.Exists(path))
                {
                    _log.Error($"Market listing {saved.OrderId} lost its item file, dropping it");
                    continue;
                }

                // goes back to the terminal it was listed at, or any terminal if that one's gone
                var terminal = terminals.FirstOrDefault(t => GetLocation(t) == saved.Location);
                if (terminal.Owner == default)
                    terminal = terminals[0];

                using var reader = File.OpenText(path);
                if (!_loader.TryLoadEntity(reader, saved.ItemFile, out var loaded))
                {
                    _log.Error($"Market listing {saved.OrderId} item could not be loaded, dropping it");
                    continue;
                }

                var item = loaded.Value.Owner;
                var host = GetOrCreateEscrowHost(terminal.Owner);
                var slot = _container.EnsureContainer<ContainerSlot>(host, $"{ListingSlotPrefix}{saved.OrderId}");
                if (!_container.Insert(item, slot))
                {
                    Del(item);
                    _log.Error($"Market listing {saved.OrderId} item could not be put back in escrow, dropping it");
                    continue;
                }

                var order = new MarketOrder
                {
                    OrderId = saved.OrderId, PrototypeId = saved.PrototypeId, PrototypeName = saved.PrototypeName,
                    Quantity = saved.Quantity, FulfilledQty = saved.FulfilledQty, Price = saved.Price,
                    OwnerName = saved.OwnerName, OwnerId = saved.OwnerId, SellerCharacter = saved.SellerCharacter,
                    Location = GetLocation(terminal), CreatedAt = saved.CreatedAt, ExpiresAt = saved.ExpiresAt,
                    Status = saved.Status,
                };
                saved.Location = order.Location;
                _activeOrders[order.OrderId] = order;
                _orderTerminal[order.OrderId] = terminal.Owner;
                _saved[order.OrderId] = saved;
                restored++;
            }
            catch (Exception e)
            {
                _log.Error($"Market listing {saved.OrderId} could not be restored: {e}");
            }
        }

        // anything we dropped above is cleaned off the disk here
        WriteIndex();
        _log.Info($"Restored {restored} market listings from last round");
        ExpireOldListings();
        RefreshAllMarketStates();
    }

    /// <summary>Saves the listing's item as it sits in escrow right now. Called on listing and after part of a stack sells.</summary>
    private void SaveListing(MarketOrder order)
    {
        if (_escrowHost is not { } host || !Exists(host)
            || !_container.TryGetContainer(host, $"{ListingSlotPrefix}{order.OrderId}", out var c)
            || c is not ContainerSlot { ContainedEntity: { } item })
            return;

        try
        {
            Directory.CreateDirectory(Folder);
            using var writer = new StringWriter();
            // the item's parent is the escrow box, which isn't saved, that's expected
            if (!_loader.TrySaveEntity(item, writer, new SerializationOptions
                { MissingEntityBehaviour = MissingEntityBehaviour.Ignore, ErrorOnOrphan = false, ExpectPreInit = false }))
                throw new IOException("Item could not be saved.");

            var file = order.OrderId + ".yml";
            File.WriteAllText(SafePath(file), writer.ToString(), Encoding.UTF8);
            _saved[order.OrderId] = new SavedListing
            {
                OrderId = order.OrderId, PrototypeId = order.PrototypeId, PrototypeName = order.PrototypeName,
                Quantity = order.Quantity, FulfilledQty = order.FulfilledQty, Price = order.Price,
                OwnerName = order.OwnerName, OwnerId = order.OwnerId, SellerCharacter = order.SellerCharacter,
                Location = order.Location, CreatedAt = order.CreatedAt, ExpiresAt = order.ExpiresAt,
                Status = order.Status, ItemFile = file,
            };
            WriteIndex();
        }
        catch (Exception e)
        {
            // the listing still works this round, it just won't carry over
            _log.Error($"Market listing {order.OrderId} could not be saved: {e}");
        }
    }

    /// <summary>The listing is done with, sold out, cancelled or handed back, so its files go.</summary>
    private void ForgetListing(string orderId)
    {
        if (!_saved.Remove(orderId, out var saved))
            return;
        try
        {
            var path = SafePath(saved.ItemFile);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e)
        {
            _log.Error($"Market listing {orderId} file could not be removed: {e}");
        }
        WriteIndex();
    }

    private void MarkSavedExpired(string orderId)
    {
        if (!_saved.TryGetValue(orderId, out var saved))
            return;
        saved.Status = "Expired";
        WriteIndex();
    }

    private void WriteIndex()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var index = SafePath(IndexFile);
            var temp = index + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_saved.Values.ToList()), Encoding.UTF8);
            File.Move(temp, index, true);

            // tidy up item files nothing points at anymore
            var keep = _saved.Values.Select(s => s.ItemFile).ToHashSet();
            foreach (var file in Directory.GetFiles(Folder, "*.yml"))
            {
                if (!keep.Contains(Path.GetFileName(file)))
                    File.Delete(file);
            }
        }
        catch (Exception e)
        {
            _log.Error($"Market listing list could not be written: {e}");
        }
    }

    /// <summary>Is the seller in the game right now, so they can actually get their item back.</summary>
    private bool SellerOnline(Guid ownerId)
    {
        return _players.TryGetSessionById(new NetUserId(ownerId), out var session) && session.AttachedEntity != null;
    }

    /// <summary>
    /// A seller who was away when their listing ran out gets the item put in their market storage
    /// the next time they open any market window.
    /// </summary>
    private void ReturnWaitingItems(Guid ownerId, EntityUid terminal)
    {
        foreach (var order in _activeOrders.Values)
        {
            if (order.OwnerId != ownerId || order.Status != "Expired" || !_saved.ContainsKey(order.OrderId))
                continue;
            if (_escrowHost is { } host && Exists(host)
                && _container.TryGetContainer(host, $"{ListingSlotPrefix}{order.OrderId}", out var c)
                && c is ContainerSlot { ContainedEntity: { } item } slot)
            {
                _container.Remove(item, slot);
                PutInPlayerStorage(ownerId, item, Transform(terminal).Coordinates);
            }
            ForgetListing(order.OrderId);
        }
    }
}
