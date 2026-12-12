// #Cythisiax Added - courier jobs. Market parcels between terminals, and anything a player wraps with /courier
// and pays 200 caps to have carried to someone. Couriers get a yes or no offer, the sender hears when one is on
// the way, and the job pays out when the parcel reaches the right hands.
using System.Linq;
using System.Numerics;
using Content.Server._Misfits.Territory;
using Content.Server._Misfits.Trade.Market;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared._Misfits.Currency.Components;
using Content.Shared._Misfits.Trade.Courier;
using Content.Shared._Misfits.Trade.Market;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Item;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.Containers;
using Robust.Server.Player;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Misfits.Trade.Courier;

public sealed class CourierSystem : EntitySystem
{
    [Dependency] private readonly EuiManager _eui = default!;
    [Dependency] private readonly ChatSystem _chatSystem = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ContainerSystem _container = default!;
    [Dependency] private readonly SharedItemSystem _item = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly TerritorySystem _territory = default!;
    [Dependency] private readonly MarketSystem _market = default!;
    [Dependency] private readonly IRobustRandom _random = default!; // #Cythisiax Added - picks which terminal a courier starts at

    /// <summary>What a player pays to have their own parcel carried, all of it goes to the courier.</summary>
    public const int PersonalFee = 200;

    private enum MissionStatus : byte { Waiting, Accepted, Done, Cancelled }

    private sealed class CourierMission
    {
        public int Id;
        public bool IsMarket;
        public EntityUid Parcel;
        public string ItemName = string.Empty;
        public int Fee;

        // who to tell about progress. For market parcels that's the buyer
        public Guid SenderId;
        public string SenderCharacter = string.Empty;
        public string SenderName = string.Empty;
        public EntityUid SenderEntity;
        /// <summary>A player who can't take this job, the seller on market parcels.</summary>
        public Guid BlockedId;
        /// <summary>True when the sender paid the fee and gets it back if the job falls through.</summary>
        public bool Refundable;

        public EntityUid? Recipient;
        public string RecipientName = string.Empty;

        public string From = string.Empty;
        public string To = string.Empty;

        public EntityUid? Courier;
        public Guid CourierId;
        public string CourierCharacter = string.Empty;

        public MissionStatus Status = MissionStatus.Waiting;
    }

    private readonly Dictionary<int, CourierMission> _missions = new();
    private readonly Dictionary<int, List<CourierPromptEui>> _offers = new();
    private readonly HashSet<CourierPanelEui> _panels = new();
    private int _nextId = 1;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CourierParcelComponent, GotEquippedHandEvent>(OnParcelPickedUp);
        SubscribeLocalEvent<CourierParcelComponent, UseInHandEvent>(OnParcelUseInHand);
        SubscribeLocalEvent<CourierParcelComponent, GetVerbsEvent<InteractionVerb>>(OnParcelVerbs);
        SubscribeLocalEvent<CourierParcelComponent, EntityTerminatingEvent>(OnParcelTerminating);
        SubscribeLocalEvent<MarketCourierComponent, MobStateChangedEvent>(OnCourierMobState);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawned); // #Cythisiax Added - couriers start next to a random market terminal
    }

    /// <summary>
    /// Couriers show up next to a random market terminal on their map, so where they start changes every time.
    /// If there are no terminals they just stay at the normal spawn.
    /// </summary>
    private void OnPlayerSpawned(PlayerSpawnCompleteEvent ev)
    {
        if (!HasComp<MarketCourierComponent>(ev.Mob))
            return;

        var map = Transform(ev.Mob).MapID;
        var spots = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<MarketTerminalComponent, TransformComponent>();
        while (query.MoveNext(out var terminal, out _, out var xform))
        {
            // any terminal on the map counts, map placed or admin placed, anchored or not
            if (xform.MapID != map || _container.IsEntityInContainer(terminal))
                continue;
            // one tile in front of the terminal so they aren't stuck inside the machine
            spots.Add(xform.Coordinates.Offset(new Vector2(0, -1)));
        }

        if (spots.Count == 0)
            return;

        _xform.SetCoordinates(ev.Mob, _random.Pick(spots));
        _xform.AttachToGridOrMap(ev.Mob);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        foreach (var offers in _offers.Values)
        foreach (var offer in offers)
            offer.Close();
        _offers.Clear();
        // mark everything finished first so parcels getting cleaned up don't hand out refunds mid restart
        foreach (var mission in _missions.Values)
            mission.Status = MissionStatus.Cancelled;
        _missions.Clear();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string RegionOf(EntityUid uid)
    {
        return _territory.GetRegionName(uid) ?? Loc.GetString("courier-region-unknown");
    }

    private void Tell(Guid userId, string message)
    {
        if (_players.TryGetSessionById(new NetUserId(userId), out var session))
            _chat.DispatchServerMessage(session, message);
    }

    private Guid UserIdOf(EntityUid uid)
    {
        return TryComp<ActorComponent>(uid, out var actor) ? actor.PlayerSession.UserId.UserId : Guid.Empty;
    }

    private string CharacterOf(EntityUid uid)
    {
        return TryComp<PersistentCurrencyComponent>(uid, out var wallet) && !string.IsNullOrEmpty(wallet.CharacterName)
            ? wallet.CharacterName
            : Name(uid);
    }

    private bool IsActiveCourier(EntityUid uid)
    {
        return HasComp<MarketCourierComponent>(uid) && HasComp<ActorComponent>(uid) && _mobState.IsAlive(uid);
    }

    private IEnumerable<(EntityUid Uid, ActorComponent Actor)> ActiveCouriers()
    {
        var query = EntityQueryEnumerator<MarketCourierComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out _, out var actor))
        {
            if (_mobState.IsAlive(uid))
                yield return (uid, actor);
        }
    }

    private void RefreshPanels()
    {
        foreach (var panel in _panels)
            panel.StateDirty();
    }

    private void SpillInto(EntityUid parcel, EntityUid user)
    {
        if (!_container.TryGetContainer(parcel, CourierParcelComponent.ContainerId, out var slot))
            return;
        foreach (var item in slot.ContainedEntities.ToList())
        {
            _container.Remove(item, slot);
            if (!_hands.TryPickupAnyHand(user, item))
                _xform.DropNextTo(item, user);
        }
    }

    // ── Market parcels ────────────────────────────────────────────────────────

    /// <summary>
    /// Called by the market when a cross-town sale ships. The buyer counts as the sender for updates,
    /// the fee is the 10 percent cut already held back from the sale.
    /// </summary>
    public void CreateMarketMission(EntityUid parcel, string itemName, string from, string to, int fee, EntityUid buyer, Guid buyerId, Guid sellerId)
    {
        var comp = EnsureComp<CourierParcelComponent>(parcel);
        comp.IsMarket = true;

        var mission = new CourierMission
        {
            Id = _nextId++,
            IsMarket = true,
            Parcel = parcel,
            ItemName = itemName,
            Fee = fee,
            SenderId = buyerId,
            BlockedId = sellerId,
            SenderEntity = buyer,
            SenderName = Name(buyer),
            SenderCharacter = CharacterOf(buyer),
            From = from,
            To = to,
        };
        _missions[mission.Id] = mission;
        comp.MissionId = mission.Id;
        OfferToCouriers(mission);
    }

    /// <summary>
    /// Called by the market when a parcel is handed in at the right terminal. Pays the courier who took the job,
    /// or any courier when nobody took it. Returns true when someone got paid.
    /// </summary>
    public bool CompleteMarketDelivery(EntityUid parcel, EntityUid user, Guid buyerId, Guid sellerId)
    {
        if (!TryComp<CourierParcelComponent>(parcel, out var comp) || comp.MissionId is not { } id
            || !_missions.TryGetValue(id, out var mission))
            return false;

        var userId = UserIdOf(user);
        var paid = false;
        var eligible = HasComp<MarketCourierComponent>(user) && userId != Guid.Empty
            && userId != buyerId && userId != sellerId
            && (mission.Courier == null || mission.CourierId == userId);
        if (eligible && mission.Fee > 0)
            paid = _market.TryCreditWallet(user, mission.Fee);

        Finish(mission);
        comp.MissionId = null;
        return paid;
    }

    // ── Offers ────────────────────────────────────────────────────────────────

    private void OfferToCouriers(CourierMission mission)
    {
        var any = false;
        foreach (var (uid, actor) in ActiveCouriers())
        {
            var id = actor.PlayerSession.UserId.UserId;
            if (mission.SenderId == id || mission.BlockedId == id)
                continue;
            any = true;
            OfferTo(mission, uid, actor.PlayerSession);
        }

        if (!mission.IsMarket)
        {
            Tell(mission.SenderId, any
                ? Loc.GetString("courier-request-sent")
                : Loc.GetString("courier-request-no-couriers"));
        }

        RefreshPanels();
    }

    private void OfferTo(CourierMission mission, EntityUid courier, ICommonSession session)
    {
        var text = DescribeForCourier(mission, false);
        var state = new CourierPromptState
        {
            Title = Loc.GetString("courier-offer-title"),
            Text = text,
            YesText = Loc.GetString("courier-offer-accept"),
            NoText = Loc.GetString("courier-offer-decline"),
        };
        var missionId = mission.Id;
        var prompt = new CourierPromptEui(state, yes =>
        {
            if (yes && session.AttachedEntity is { } now)
                TryAccept(now, missionId);
        });
        _offers.GetOrNew(mission.Id).Add(prompt);
        _eui.OpenEui(prompt, session);
    }

    private void CloseOffers(int missionId)
    {
        if (!_offers.Remove(missionId, out var offers))
            return;
        foreach (var offer in offers)
            offer.Close();
    }

    private string DescribeForCourier(CourierMission mission, bool accepted)
    {
        if (mission.IsMarket)
        {
            // #Cythisiax Changed - couriers never get told what's inside the parcel
            return Loc.GetString("courier-describe-market",
                ("from", mission.From), ("to", mission.To), ("fee", mission.Fee));
        }

        var senderRegion = Exists(mission.SenderEntity) ? RegionOf(mission.SenderEntity) : mission.From;
        if (!accepted)
        {
            return Loc.GetString("courier-describe-personal-offer",
                ("sender", mission.SenderName), ("region", senderRegion), ("fee", mission.Fee));
        }

        var recipientRegion = mission.Recipient is { } r && Exists(r) ? RegionOf(r) : mission.To;
        return Loc.GetString("courier-describe-personal",
            ("sender", mission.SenderName), ("from", senderRegion),
            ("recipient", mission.RecipientName), ("to", recipientRegion), ("fee", mission.Fee));
    }

    public void TryAccept(EntityUid courier, int missionId)
    {
        if (!_missions.TryGetValue(missionId, out var mission) || mission.Status != MissionStatus.Waiting)
        {
            _popup.PopupEntity(Loc.GetString("courier-job-taken"), courier, courier);
            return;
        }

        if (!IsActiveCourier(courier))
            return;

        var courierId = UserIdOf(courier);
        if (courierId == mission.SenderId || courierId == mission.BlockedId)
            return;

        mission.Status = MissionStatus.Accepted;
        mission.Courier = courier;
        mission.CourierId = courierId;
        mission.CourierCharacter = CharacterOf(courier);
        CloseOffers(missionId);

        Tell(courierId, Loc.GetString("courier-accepted-details", ("details", DescribeForCourier(mission, true))));
        Tell(mission.SenderId, mission.IsMarket
            ? Loc.GetString("courier-market-en-route", ("item", mission.ItemName))
            : Loc.GetString("courier-en-route"));
        RefreshPanels();
    }

    public void TryCancel(EntityUid user, int missionId)
    {
        if (!_missions.TryGetValue(missionId, out var mission) || mission.IsMarket
            || mission.SenderId != UserIdOf(user))
            return;

        if (mission.Status != MissionStatus.Waiting)
        {
            _popup.PopupEntity(Loc.GetString("courier-cancel-too-late"), user, user);
            return;
        }

        Refund(mission);
        Finish(mission);
        if (TryComp<CourierParcelComponent>(mission.Parcel, out var comp))
            comp.MissionId = null;
        _popup.PopupEntity(Loc.GetString("courier-cancelled", ("fee", mission.Fee)), user, user);
    }

    private void Finish(CourierMission mission)
    {
        mission.Status = mission.Status == MissionStatus.Accepted || mission.Status == MissionStatus.Waiting
            ? MissionStatus.Done
            : mission.Status;
        CloseOffers(mission.Id);
        _missions.Remove(mission.Id);
        RefreshPanels();
    }

    private void Refund(CourierMission mission)
    {
        if (!mission.Refundable || mission.Fee <= 0)
            return;
        mission.Refundable = false;
        if (Exists(mission.SenderEntity) && CharacterOf(mission.SenderEntity) == mission.SenderCharacter
            && _market.TryCreditWallet(mission.SenderEntity, mission.Fee))
            return;
        _market.CreditCharacter(mission.SenderId, mission.SenderCharacter, mission.Fee);
    }

    private void PayCourier(CourierMission mission)
    {
        if (mission.Fee <= 0)
            return;
        if (mission.Courier is { } courier && Exists(courier) && CharacterOf(courier) == mission.CourierCharacter
            && _market.TryCreditWallet(courier, mission.Fee))
            return;
        _market.CreditCharacter(mission.CourierId, mission.CourierCharacter, mission.Fee);
    }

    // ── Wrapping and requesting ───────────────────────────────────────────────

    private bool CanWrap(EntityUid item)
    {
        return HasComp<ItemComponent>(item) && !HasComp<MobStateComponent>(item) && !HasComp<VirtualItemComponent>(item)
            && !HasComp<UnremoveableComponent>(item) && !HasComp<CourierParcelComponent>(item);
    }

    /// <summary>Wraps whatever is in the active hand into a parcel the same size as the item.</summary>
    public void TryWrapHeld(EntityUid user)
    {
        if (!_hands.TryGetActiveItem(user, out var held) || !CanWrap(held.Value))
        {
            _popup.PopupEntity(Loc.GetString("courier-wrap-nothing"), user, user);
            return;
        }

        var item = held.Value;
        var parcel = Spawn("CourierParcel", Transform(user).Coordinates);
        var comp = EnsureComp<CourierParcelComponent>(parcel);
        comp.WrappedBy = UserIdOf(user);
        if (TryComp<ItemComponent>(item, out var itemComp))
            _item.SetSize(parcel, itemComp.Size);

        var slot = _container.EnsureContainer<ContainerSlot>(parcel, CourierParcelComponent.ContainerId);
        if (!_container.Insert(item, slot))
        {
            QueueDel(parcel);
            return;
        }

        _meta.SetEntityName(parcel, Loc.GetString("courier-parcel-name", ("sender", Name(user))));
        _hands.TryPickupAnyHand(user, parcel);
        _popup.PopupEntity(Loc.GetString("courier-wrapped"), user, user);
        RefreshPanels();
    }

    /// <summary>Unwraps the parcel in the active hand when it's yours and no courier job is running on it.</summary>
    public void TryUnwrapHeld(EntityUid user)
    {
        if (!_hands.TryGetActiveItem(user, out var held) || !TryComp<CourierParcelComponent>(held, out var comp)
            || !CanUnwrap(user, comp))
        {
            _popup.PopupEntity(Loc.GetString("courier-unwrap-cant"), user, user);
            return;
        }

        Unwrap(held.Value, user);
    }

    private bool CanUnwrap(EntityUid user, CourierParcelComponent comp)
    {
        if (comp.IsMarket)
            return false;
        if (comp.Owner == user)
            return true;
        return comp.MissionId == null && comp.WrappedBy == UserIdOf(user);
    }

    private void Unwrap(EntityUid parcel, EntityUid user)
    {
        SpillInto(parcel, user);
        QueueDel(parcel);
        RefreshPanels();
    }

    private void OnParcelUseInHand(Entity<CourierParcelComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !CanUnwrap(args.User, ent.Comp))
            return;
        args.Handled = true;
        Unwrap(ent.Owner, args.User);
    }

    public void TryRequestCourier(EntityUid user, NetEntity recipientNet)
    {
        if (!_hands.TryGetActiveItem(user, out var held) || !TryComp<CourierParcelComponent>(held, out var comp)
            || comp.IsMarket || comp.MissionId != null || comp.WrappedBy != UserIdOf(user))
        {
            _popup.PopupEntity(Loc.GetString("courier-request-hold-parcel"), user, user);
            return;
        }

        if (!TryGetEntity(recipientNet, out var recipient) || !IsValidRecipient(recipient.Value, user))
        {
            _popup.PopupEntity(Loc.GetString("courier-request-bad-recipient"), user, user);
            return;
        }

        if (!_market.TryDeductCaps(user, PersonalFee))
        {
            _popup.PopupEntity(Loc.GetString("courier-request-no-caps", ("fee", PersonalFee)), user, user);
            return;
        }

        var itemName = _container.TryGetContainer(held.Value, CourierParcelComponent.ContainerId, out var slot)
            && slot.ContainedEntities.Count > 0
            ? Name(slot.ContainedEntities[0])
            : Loc.GetString("courier-unknown-item");

        var mission = new CourierMission
        {
            Id = _nextId++,
            Parcel = held.Value,
            ItemName = itemName,
            Fee = PersonalFee,
            Refundable = true,
            SenderId = comp.WrappedBy,
            SenderEntity = user,
            SenderName = Name(user),
            SenderCharacter = CharacterOf(user),
            Recipient = recipient,
            RecipientName = Name(recipient.Value),
            From = RegionOf(user),
            To = RegionOf(recipient.Value),
        };
        _missions[mission.Id] = mission;
        comp.MissionId = mission.Id;
        _meta.SetEntityName(held.Value, Loc.GetString("courier-parcel-name-to", ("recipient", mission.RecipientName)));
        OfferToCouriers(mission);
    }

    // living, player controlled people only, no ghosts and no animals
    private bool IsValidRecipient(EntityUid uid, EntityUid sender)
    {
        return uid != sender && HasComp<ActorComponent>(uid) && HasComp<HumanoidAppearanceComponent>(uid)
            && HasComp<MindContainerComponent>(uid) && _mobState.IsAlive(uid);
    }

    // ── Delivery and things going wrong ───────────────────────────────────────

    private void OnParcelPickedUp(Entity<CourierParcelComponent> ent, ref GotEquippedHandEvent args)
    {
        if (ent.Comp.IsMarket || ent.Comp.MissionId is not { } id || !_missions.TryGetValue(id, out var mission)
            || mission.Recipient != args.User)
            return;

        if (mission.Status == MissionStatus.Accepted)
        {
            PayCourier(mission);
            Tell(mission.CourierId, Loc.GetString("courier-delivered-paid", ("recipient", mission.RecipientName), ("fee", mission.Fee)));
            Tell(mission.SenderId, Loc.GetString("courier-delivered-sender", ("recipient", mission.RecipientName)));
        }
        else
        {
            // handed over in person before any courier took it, so the fee goes back
            Refund(mission);
            Tell(mission.SenderId, Loc.GetString("courier-delivered-by-hand", ("recipient", mission.RecipientName), ("fee", mission.Fee)));
        }

        ent.Comp.MissionId = null;
        ent.Comp.Owner = args.User;
        Finish(mission);
        _popup.PopupEntity(Loc.GetString("courier-received", ("sender", mission.SenderName)), args.User, args.User);
    }

    private void OnParcelVerbs(Entity<CourierParcelComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || !HasComp<MarketCourierComponent>(args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("courier-verb-open"),
            Act = () => ConfirmCourierOpen(ent.Owner, user),
        });
    }

    private void ConfirmCourierOpen(EntityUid parcel, EntityUid courier)
    {
        if (!TryComp<ActorComponent>(courier, out var actor))
            return;

        var state = new CourierPromptState
        {
            Title = Loc.GetString("courier-open-title"),
            Text = Loc.GetString("courier-open-warning"),
            YesText = Loc.GetString("courier-open-yes"),
            NoText = Loc.GetString("courier-open-no"),
        };
        _eui.OpenEui(new CourierPromptEui(state, yes =>
        {
            if (yes)
                CourierOpen(parcel, courier);
        }), actor.PlayerSession);
    }

    /// <summary>A courier broke the seal. They get the goods, and the whole wasteland hears about it.</summary>
    private void CourierOpen(EntityUid parcel, EntityUid courier)
    {
        if (!TryComp<CourierParcelComponent>(parcel, out var comp) || !Exists(courier) || TerminatingOrDeleted(parcel))
            return;

        if (comp.MissionId is { } id && _missions.TryGetValue(id, out var mission))
        {
            Refund(mission);
            Tell(mission.SenderId, Loc.GetString("courier-opened-sender", ("item", mission.ItemName)));
            mission.Status = MissionStatus.Cancelled;
            Finish(mission);
            comp.MissionId = null;
        }

        if (TryComp<MarketParcelComponent>(parcel, out var market))
            market.Delivered = true;

        SpillInto(parcel, courier);
        QueueDel(parcel);
        _chatSystem.DispatchGlobalAnnouncement(Loc.GetString("courier-announce-tarnished"),
            Loc.GetString("courier-announce-sender"), colorOverride: Color.Orange);
    }

    private void OnParcelTerminating(Entity<CourierParcelComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.MissionId is not { } id || !_missions.TryGetValue(id, out var mission))
            return;

        // broken or lost on the road. The fee was never earned so the sender gets it back, the item is gone
        Refund(mission);
        Tell(mission.SenderId, Loc.GetString("courier-parcel-lost", ("item", mission.ItemName)));
        mission.Status = MissionStatus.Cancelled;
        Finish(mission);
    }

    private void OnCourierMobState(Entity<MarketCourierComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        var lost = _missions.Values
            .Where(m => m.Status == MissionStatus.Accepted && m.Courier == ent.Owner)
            .ToList();
        if (lost.Count == 0)
            return;

        _chatSystem.DispatchGlobalAnnouncement(Loc.GetString("courier-announce-killed"),
            Loc.GetString("courier-announce-sender"), colorOverride: Color.Orange);

        // the job goes back up for grabs, someone has to go get that parcel
        foreach (var mission in lost)
        {
            mission.Status = MissionStatus.Waiting;
            mission.Courier = null;
            mission.CourierId = Guid.Empty;
            mission.CourierCharacter = string.Empty;
            Tell(mission.SenderId, Loc.GetString("courier-killed-sender", ("item", mission.ItemName)));
            OfferToCouriers(mission);
        }
    }

    // ── Panel ─────────────────────────────────────────────────────────────────

    public void OpenPanel(ICommonSession session)
    {
        _eui.OpenEui(new CourierPanelEui(this), session);
    }

    public void RegisterPanel(CourierPanelEui panel) => _panels.Add(panel);
    public void UnregisterPanel(CourierPanelEui panel) => _panels.Remove(panel);

    public CourierPanelState BuildPanelState(ICommonSession session)
    {
        var state = new CourierPanelState { Fee = PersonalFee };
        if (session.AttachedEntity is not { } user)
            return state;

        var userId = session.UserId.UserId;
        state.IsCourier = HasComp<MarketCourierComponent>(user);
        state.CouriersOnline = ActiveCouriers().Count();
        if (TryComp<PersistentCurrencyComponent>(user, out var wallet))
            state.Caps = wallet.Bottlecaps;

        if (_hands.TryGetActiveItem(user, out var held))
        {
            if (TryComp<CourierParcelComponent>(held, out var parcel))
            {
                if (!parcel.IsMarket && parcel.MissionId == null && parcel.WrappedBy == userId
                    && _container.TryGetContainer(held.Value, CourierParcelComponent.ContainerId, out var slot)
                    && slot.ContainedEntities.Count > 0)
                    state.HeldParcelItem = Name(slot.ContainedEntities[0]);
            }
            else if (CanWrap(held.Value))
            {
                state.WrappableItem = Name(held.Value);
            }
        }

        if (state.HeldParcelItem != null)
        {
            var people = EntityQueryEnumerator<ActorComponent, HumanoidAppearanceComponent>();
            while (people.MoveNext(out var uid, out _, out _))
            {
                if (!IsValidRecipient(uid, user))
                    continue;
                state.Recipients.Add(new CourierRecipientEntry
                {
                    Entity = GetNetEntity(uid),
                    Name = Name(uid),
                    Region = RegionOf(uid),
                });
            }
            state.Recipients.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var mission in _missions.Values.OrderBy(m => m.Id))
        {
            var mine = mission.SenderId == userId;
            var mineToCarry = mission.CourierId == userId && mission.Status == MissionStatus.Accepted;
            var open = mission.Status == MissionStatus.Waiting;

            if (state.IsCourier && (open || mineToCarry) && !mine && mission.BlockedId != userId)
            {
                state.Missions.Add(new CourierMissionEntry
                {
                    Id = mission.Id,
                    Text = (mineToCarry ? Loc.GetString("courier-panel-yours") + " " : string.Empty)
                        + DescribeForCourier(mission, mineToCarry),
                    CanAccept = open,
                });
            }
            else if (mine && !mission.IsMarket)
            {
                state.Missions.Add(new CourierMissionEntry
                {
                    Id = mission.Id,
                    Text = Loc.GetString(open ? "courier-panel-sent-waiting" : "courier-panel-sent-en-route",
                        ("item", mission.ItemName), ("recipient", mission.RecipientName)),
                    CanCancel = open,
                });
            }
        }

        return state;
    }
}
