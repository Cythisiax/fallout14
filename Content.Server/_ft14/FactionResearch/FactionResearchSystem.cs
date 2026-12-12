// #Cythisiax Added - runs the faction research bench, holotape sessions, item checks, calibration and alloy rolls

using System.Linq;
using Content.Server.Chemistry.Containers.EntitySystems; // #Cythisiax Added - alloy reagent
using Content.Server.Popups;
using Content.Server.Power.Components;
using Content.Shared._ft14.FactionResearch;
using Content.Shared._Misfits.Holotape;
using Content.Shared.Chemistry.Reagent; // #Cythisiax Added - alloy reagent
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Lathe;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ft14.FactionResearch;

/// <summary>
/// The research bench. Progress only lives in memory for now so it can be tested locally,
/// the database comes once the loop feels right.
/// </summary>
public sealed class FactionResearchSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SolutionContainerSystem _solutions = default!; // #Cythisiax Added - alloy reagent

    private const int MaxLog = 20;

    // faction, then node id, then what happened to it. Anything not in here works out from Requires.
    private readonly Dictionary<string, Dictionary<string, FactionResearchNodeState>> _progress = new();

    // Stolen schematics a faction has banked, they help later research once that part gets built.
    private readonly Dictionary<string, HashSet<string>> _banked = new();

    // #Cythisiax Added - faction, then node id, then the reagent its alloy step wants. Picked once and kept all round so restarting can't reroll it
    private readonly Dictionary<string, Dictionary<string, string>> _alloyPicks = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FactionResearchBenchComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<FactionResearchBenchComponent, AfterActivatableUIOpenEvent>(OnAfterOpen);
        SubscribeLocalEvent<FactionResearchBenchComponent, EntInsertedIntoContainerMessage>(OnTapeInserted);
        SubscribeLocalEvent<FactionResearchBenchComponent, EntRemovedFromContainerMessage>(OnTapeRemoved);

        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchSelectNodeMessage>(OnSelectNode);
        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchPlaceItemMessage>(OnPlaceItem);
        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchCalibrateMessage>(OnCalibrate);
        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchHeatMessage>(OnHeat);
        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchBackMessage>(OnBack);
        SubscribeLocalEvent<FactionResearchBenchComponent, FactionResearchEjectTapeMessage>(OnEjectTape);

        SubscribeLocalEvent<FactionResearchWorkbenchComponent, LatheGetRecipesEvent>(OnGetRecipes);
    }

    /// <summary>
    /// Plugs research into the normal workbench recipe list, the same way blueprints do.
    /// </summary>
    private void OnGetRecipes(EntityUid uid, FactionResearchWorkbenchComponent comp, LatheGetRecipesEvent args)
    {
        if (uid != args.Lathe)
            return;

        foreach (var node in _proto.EnumeratePrototypes<FactionResearchNodePrototype>())
        {
            if (node.Faction != comp.Faction || node.RecipeUnlocks.Count == 0)
                continue;

            if (!args.getUnavailable && GetNodeState(comp.Faction, node) != FactionResearchNodeState.Done)
                continue;

            foreach (var recipe in node.RecipeUnlocks)
            {
                if (!args.Recipes.Contains(recipe))
                    args.Recipes.Add(recipe);
            }
        }
    }

    #region Who can use it

    private bool IsResearcher(EntityUid user, FactionResearchBenchComponent bench)
    {
        return TryComp<FactionResearcherComponent>(user, out var researcher)
               && researcher.Faction == bench.Faction;
    }

    private void OnOpenAttempt(EntityUid uid, FactionResearchBenchComponent comp, ActivatableUIOpenAttemptEvent args)
    {
        if (IsResearcher(args.User, comp))
            return;

        _popup.PopupEntity(Loc.GetString("faction-research-not-researcher"), uid, args.User);
        args.Cancel();
    }

    private void OnAfterOpen(EntityUid uid, FactionResearchBenchComponent comp, AfterActivatableUIOpenEvent args)
    {
        UpdateUi((uid, comp));
    }

    #endregion

    #region Holotape

    private EntityUid? GetTape(Entity<FactionResearchBenchComponent> ent)
    {
        return _itemSlots.GetItemOrNull(ent, ent.Comp.HolotapeSlot);
    }

    private void OnTapeInserted(Entity<FactionResearchBenchComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.HolotapeSlot)
            return;

        // A recorded tape counts as an upload. Your own faction's node turns done, someone else's gets banked.
        // The faction terminal takes this job over later, the bench stands in for it while testing.
        if (TryComp<FactionResearchTapeComponent>(args.Entity, out var tape) && !tape.Uploaded)
        {
            if (tape.Faction == ent.Comp.Faction)
            {
                SetNodeState(tape.Faction, tape.Node, FactionResearchNodeState.Done);
                AddLog(ent, Loc.GetString("faction-research-log-uploaded", ("node", NodeName(tape.Node))));
            }
            else
            {
                BankSchematic(ent.Comp.Faction, tape.Faction, tape.Node);
                AddLog(ent, Loc.GetString("faction-research-log-banked", ("node", NodeName(tape.Node))));
            }

            tape.Uploaded = true;
        }

        UpdatePower(ent);
        UpdateUi(ent);
    }

    private void OnTapeRemoved(Entity<FactionResearchBenchComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.HolotapeSlot)
            return;

        // Pulling the tape drops the session, nothing gets saved that wasn't recorded.
        ResetSession(ent);
        UpdatePower(ent);
        UpdateUi(ent);
    }

    private void OnEjectTape(Entity<FactionResearchBenchComponent> ent, ref FactionResearchEjectTapeMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp))
            return;

        if (_itemSlots.TryGetSlot(ent, ent.Comp.HolotapeSlot, out var slot))
            _itemSlots.TryEjectToHands(ent, slot, args.Actor);
    }

    /// <summary>
    /// A blank tape is one with nothing on it yet. A recorded tape can't start a new session until it's uploaded or wiped.
    /// </summary>
    private bool HasBlankTape(Entity<FactionResearchBenchComponent> ent)
    {
        if (GetTape(ent) is not { } tape)
            return false;

        if (HasComp<FactionResearchTapeComponent>(tape))
            return false;

        return !TryComp<HolotapeDataComponent>(tape, out var data) || string.IsNullOrEmpty(data.Content);
    }

    #endregion

    #region Session steps

    private void OnSelectNode(Entity<FactionResearchBenchComponent> ent, ref FactionResearchSelectNodeMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp) || GetTape(ent) == null)
            return;

        if (!_proto.TryIndex<FactionResearchNodePrototype>(args.Node, out var node) || node.Faction != ent.Comp.Faction)
            return;

        // Switching nodes mid session throws the old one away.
        if (ent.Comp.SelectedNode != node.ID)
            ResetSession(ent);

        ent.Comp.SelectedNode = node.ID;
        UpdateUi(ent);
    }

    private void OnPlaceItem(Entity<FactionResearchBenchComponent> ent, ref FactionResearchPlaceItemMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp) || !HasBlankTape(ent))
            return;

        if (ent.Comp.SelectedNode is not { } nodeId || !_proto.TryIndex<FactionResearchNodePrototype>(nodeId, out var node))
            return;

        var state = GetNodeState(ent.Comp.Faction, node);
        if (state is not (FactionResearchNodeState.Available or FactionResearchNodeState.InProgress))
            return;

        var item = FindItemNearBench(ent, node.Item);
        if (item == null)
        {
            _popup.PopupEntity(Loc.GetString("faction-research-no-item", ("item", ItemName(node.Item))), ent, args.Actor);
            return;
        }

        ent.Comp.PlacedItem = item;
        ent.Comp.Step = FactionResearchStep.Calibrate;
        ent.Comp.FailStacks = 0;
        ent.Comp.LastRoll = null;
        ent.Comp.LastRollOk = null;
        SetNodeState(ent.Comp.Faction, node.ID, FactionResearchNodeState.InProgress);
        AddLog(ent, Loc.GetString("faction-research-log-placed", ("item", ItemName(node.Item)), ("node", NodeName(node.ID))));

        // #Cythisiax Added - locking in picks the reagent the alloy step will need, so they know what to go get
        if (GetAlloy(ent, node) is { } alloy)
            AddLog(ent, Loc.GetString("faction-research-log-alloy-needs", ("amount", alloy.Amount), ("reagent", ReagentName(alloy.Reagent))));
        UpdatePower(ent);
        UpdateUi(ent);
    }

    private void OnCalibrate(Entity<FactionResearchBenchComponent> ent, ref FactionResearchCalibrateMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp) || ent.Comp.Step != FactionResearchStep.Calibrate || !ItemStillThere(ent))
            return;

        if (!_proto.TryIndex<FactionResearchNodePrototype>(ent.Comp.SelectedNode!, out var node))
            return;

        // The client shows its own number but the server is the one that decides.
        var freq = Math.Clamp(args.Frequency, FactionResearchMath.MinFrequency, FactionResearchMath.MaxFrequency);
        var amp = Math.Clamp(args.Amplitude, FactionResearchMath.MinAmplitude, FactionResearchMath.MaxAmplitude);
        var match = FactionResearchMath.Match(freq, amp, node.TargetFrequency, node.TargetAmplitude);
        if (match < ent.Comp.CalibrationLock)
            return;

        ent.Comp.Step = FactionResearchStep.Alloy;
        AddLog(ent, Loc.GetString("faction-research-log-calibrated", ("match", match)));
        UpdateUi(ent);
    }

    private void OnHeat(Entity<FactionResearchBenchComponent> ent, ref FactionResearchHeatMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp) || ent.Comp.Step != FactionResearchStep.Alloy || !ItemStillThere(ent))
            return;

        if (!_proto.TryIndex<FactionResearchNodePrototype>(ent.Comp.SelectedNode!, out var node))
            return;

        // #Cythisiax Added - no roll without the real reagent sitting by the bench. It gets used up whether the roll lands or not
        if (GetAlloy(ent, node) is { } alloy)
        {
            if (!TryTakeReagent(ent, alloy.Reagent, alloy.Amount))
            {
                _popup.PopupEntity(Loc.GetString("faction-research-no-alloy", ("amount", alloy.Amount), ("reagent", ReagentName(alloy.Reagent))), ent, args.Actor);
                return;
            }

            AddLog(ent, Loc.GetString("faction-research-log-alloy-used", ("amount", alloy.Amount), ("reagent", ReagentName(alloy.Reagent))));
        }

        var odds = Odds(ent.Comp, node);
        if (_random.Prob(odds))
        {
            ent.Comp.LastRollOk = true;
            ent.Comp.LastRoll = Loc.GetString("faction-research-roll-success");
            AddLog(ent, Loc.GetString("faction-research-log-roll-success", ("odds", (int) (odds * 100))));
            Record(ent, node);
        }
        else
        {
            ent.Comp.FailStacks++;
            ent.Comp.LastRollOk = false;
            ent.Comp.LastRoll = Loc.GetString("faction-research-roll-fail");
            AddLog(ent, Loc.GetString("faction-research-log-roll-fail", ("odds", (int) (odds * 100)), ("stacks", ent.Comp.FailStacks)));

            // A bad roll wrecks the part too. The fail stacks stick around for the next try on this node.
            if (ent.Comp.FailDestroysItem && ent.Comp.PlacedItem is { } placed)
            {
                QueueDel(placed);
                ent.Comp.PlacedItem = null;
                ent.Comp.Step = FactionResearchStep.None;
                AddLog(ent, Loc.GetString("faction-research-log-item-ruined", ("item", ItemName(node.Item))));
            }
        }

        UpdatePower(ent);
        UpdateUi(ent);
    }

    private void OnBack(Entity<FactionResearchBenchComponent> ent, ref FactionResearchBackMessage args)
    {
        if (!IsResearcher(args.Actor, ent.Comp))
            return;

        ResetSession(ent);
        UpdatePower(ent);
        UpdateUi(ent);
    }

    /// <summary>
    /// The node is done on the bench. Write it to the tape and swap the item for its result. It still has to be uploaded.
    /// Uploading is what turns on the node's workbench recipes.
    /// </summary>
    private void Record(Entity<FactionResearchBenchComponent> ent, FactionResearchNodePrototype node)
    {
        ent.Comp.Step = FactionResearchStep.Record;

        if (GetTape(ent) is { } tape)
        {
            var data = EnsureComp<HolotapeDataComponent>(tape);
            data.Title = Loc.GetString("faction-research-tape-title", ("node", Loc.GetString(node.Name)));
            data.Content = string.Join("\n", Enumerable.Reverse(ent.Comp.SessionLog));
            data.Localized = true;

            var record = EnsureComp<FactionResearchTapeComponent>(tape);
            record.Faction = ent.Comp.Faction;
            record.Node = node.ID;
            record.Uploaded = false;
        }

        if (node.Result is { } result && ent.Comp.PlacedItem is { } placed && !Deleted(placed))
        {
            Spawn(result, Transform(placed).Coordinates);
            QueueDel(placed);
        }

        ent.Comp.PlacedItem = null;
    }

    private void ResetSession(Entity<FactionResearchBenchComponent> ent)
    {
        ent.Comp.SelectedNode = null;
        ent.Comp.PlacedItem = null;
        ent.Comp.Step = FactionResearchStep.None;
        ent.Comp.FailStacks = 0;
        ent.Comp.LastRoll = null;
        ent.Comp.LastRollOk = null;
    }

    #endregion

    #region Items and power

    /// <summary>
    /// Looks for the needed item lying loose near the bench, not in someone's bag or hands.
    /// </summary>
    private EntityUid? FindItemNearBench(Entity<FactionResearchBenchComponent> ent, EntProtoId item)
    {
        foreach (var near in _lookup.GetEntitiesInRange(ent.Owner, ent.Comp.PlacementRange))
        {
            if (MetaData(near).EntityPrototype?.ID != item.Id)
                continue;

            if (_container.IsEntityInContainer(near))
                continue;

            return near;
        }

        return null;
    }

    // #Cythisiax Added - picks or recalls the reagent a node's alloy step wants. Null if there's nothing valid to ask for
    private (string Reagent, int Amount)? GetAlloy(Entity<FactionResearchBenchComponent> ent, FactionResearchNodePrototype node)
    {
        if (!_alloyPicks.TryGetValue(ent.Comp.Faction, out var picks))
            _alloyPicks[ent.Comp.Faction] = picks = new();

        if (!picks.TryGetValue(node.ID, out var reagent))
        {
            var pool = (node.AlloyReagents.Count > 0 ? node.AlloyReagents : ent.Comp.AlloyPool)
                .Where(r => _proto.HasIndex(r))
                .ToList();

            if (pool.Count == 0)
                return null;

            reagent = _random.Pick(pool).Id;
            picks[node.ID] = reagent;
        }

        var amount = node.AlloyAmount ?? ent.Comp.AlloyAmountPerTier * Math.Max(1, node.Tier);
        return (reagent, amount);
    }

    /// <summary>
    /// Looks for a pourable container lying loose near the bench with enough of the reagent in it and takes the amount out.
    /// Only drainable stuff counts, like beakers, jugs and bottles, so a raw ingot on the floor won't do, it has to be ground down first.
    /// </summary>
    private bool TryTakeReagent(Entity<FactionResearchBenchComponent> ent, string reagent, int amount)
    {
        foreach (var near in _lookup.GetEntitiesInRange(ent.Owner, ent.Comp.PlacementRange))
        {
            if (_container.IsEntityInContainer(near))
                continue;

            if (!_solutions.TryGetDrainableSolution(near, out var soln, out var solution))
                continue;

            if (solution.GetTotalPrototypeQuantity(reagent) < amount)
                continue;

            _solutions.RemoveReagent(soln.Value, reagent, amount);
            return true;
        }

        return false;
    }

    private string ReagentName(string id)
    {
        return _proto.TryIndex<ReagentPrototype>(id, out var proto) ? proto.LocalizedName : id;
    }

    /// <summary>
    /// Somebody walked off with the item mid session, so the session stops.
    /// </summary>
    private bool ItemStillThere(Entity<FactionResearchBenchComponent> ent)
    {
        if (ent.Comp.PlacedItem is { } placed
            && !Deleted(placed)
            && !_container.IsEntityInContainer(placed)
            && Transform(placed).Coordinates.TryDistance(EntityManager, Transform(ent).Coordinates, out var dist)
            && dist <= ent.Comp.PlacementRange)
            return true;

        ent.Comp.PlacedItem = null;
        ent.Comp.Step = FactionResearchStep.None;
        AddLog(ent, Loc.GetString("faction-research-log-item-gone"));
        UpdateUi(ent);
        return false;
    }

    /// <summary>
    /// A running session pulls a lot of power on purpose, so big research needs a base ready for it.
    /// </summary>
    private void UpdatePower(Entity<FactionResearchBenchComponent> ent)
    {
        if (!TryComp<ApcPowerReceiverComponent>(ent, out var power))
            return;

        var running = ent.Comp.Step is FactionResearchStep.Calibrate or FactionResearchStep.Alloy;
        power.Load = running ? ent.Comp.ActivePowerDraw : ent.Comp.IdlePowerDraw;
    }

    #endregion

    #region Progress

    public FactionResearchNodeState GetNodeState(string faction, FactionResearchNodePrototype node)
    {
        if (_progress.TryGetValue(faction, out var nodes) && nodes.TryGetValue(node.ID, out var saved))
            return saved;

        foreach (var req in node.Requires)
        {
            if (!_proto.TryIndex(req, out var reqNode) || GetNodeState(faction, reqNode) != FactionResearchNodeState.Done)
                return FactionResearchNodeState.Locked;
        }

        return FactionResearchNodeState.Available;
    }

    public void SetNodeState(string faction, string node, FactionResearchNodeState state)
    {
        if (!_progress.TryGetValue(faction, out var nodes))
            _progress[faction] = nodes = new();

        // Don't knock a finished node back to in progress just because someone opened it again.
        if (state == FactionResearchNodeState.InProgress && nodes.TryGetValue(node, out var old) && old == FactionResearchNodeState.Done)
            return;

        nodes[node] = state;
    }

    /// <summary>
    /// The thieves bank the schematic. The owners only lose it once theft gets built, this just records the bank.
    /// </summary>
    public void BankSchematic(string thief, string owner, string node)
    {
        if (!_banked.TryGetValue(thief, out var set))
            _banked[thief] = set = new();

        set.Add($"{owner}/{node}");
    }

    private static float Odds(FactionResearchBenchComponent bench, FactionResearchNodePrototype node)
    {
        return Math.Clamp(node.BaseOdds + bench.FailStacks * node.FailStackBonus, 0f, 0.95f);
    }

    #endregion

    #region UI

    private void AddLog(Entity<FactionResearchBenchComponent> ent, string line)
    {
        ent.Comp.SessionLog.Insert(0, line);
        if (ent.Comp.SessionLog.Count > MaxLog)
            ent.Comp.SessionLog.RemoveAt(ent.Comp.SessionLog.Count - 1);
    }

    private string NodeName(string id)
    {
        return _proto.TryIndex<FactionResearchNodePrototype>(id, out var node) ? Loc.GetString(node.Name) : id;
    }

    private string ItemName(EntProtoId id)
    {
        return _proto.TryIndex(id, out var proto) ? proto.Name : id.Id;
    }

    private void UpdateUi(Entity<FactionResearchBenchComponent> ent)
    {
        var comp = ent.Comp;
        var state = new FactionResearchBenchState
        {
            Faction = comp.Faction,
            HasTape = GetTape(ent) != null,
            TapeFilled = GetTape(ent) is { } tape && HasComp<FactionResearchTapeComponent>(tape),
            SelectedNode = comp.SelectedNode,
            ItemPlaced = comp.Step != FactionResearchStep.None,
            Step = comp.Step,
            CalibrationLock = comp.CalibrationLock,
            FailStacks = comp.FailStacks,
            LastRoll = comp.LastRoll,
            LastRollOk = comp.LastRollOk,
            Log = new List<string>(comp.SessionLog),
        };

        foreach (var node in _proto.EnumeratePrototypes<FactionResearchNodePrototype>())
        {
            if (node.Faction != comp.Faction)
                continue;

            state.Nodes.Add(new FactionResearchNodeEntry
            {
                Id = node.ID,
                Name = Loc.GetString(node.Name),
                Description = node.Description is { } desc ? Loc.GetString(desc) : string.Empty,
                Group = Loc.GetString(node.Group),
                Lane = node.Lane,
                Column = node.Column,
                Tier = node.Tier,
                State = GetNodeState(comp.Faction, node),
                ItemName = ItemName(node.Item),
                RequiresNames = node.Requires.Select(r => NodeName(r)).ToList(),
            });

            if (node.ID == comp.SelectedNode)
            {
                state.TargetFrequency = node.TargetFrequency;
                state.TargetAmplitude = node.TargetAmplitude;
                state.Odds = (int) MathF.Round(Odds(comp, node) * 100);

                // #Cythisiax Added - only shows once it's locked in, that's when the reagent gets picked
                if (comp.Step != FactionResearchStep.None && GetAlloy(ent, node) is { } alloy)
                {
                    state.AlloyReagent = ReagentName(alloy.Reagent);
                    state.AlloyAmount = alloy.Amount;
                }
            }
        }

        _ui.SetUiState(ent.Owner, FactionResearchUiKey.Key, state);
    }

    #endregion
}
