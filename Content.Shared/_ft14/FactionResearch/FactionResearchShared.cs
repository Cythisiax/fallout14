// #Cythisiax Added - faction research bench, everything both sides need to talk to each other lives in this one file

using Content.Shared.Chemistry.Reagent; // #Cythisiax Added - alloy step needs a real reagent
using Content.Shared.Research.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ft14.FactionResearch;

[Serializable, NetSerializable]
public enum FactionResearchUiKey : byte
{
    Key,
}

/// <summary>
/// Where a node sits for one faction.
/// </summary>
[Serializable, NetSerializable]
public enum FactionResearchNodeState : byte
{
    Locked,
    Available,
    InProgress,
    Done,
    Stolen,
}

/// <summary>
/// Which part of the science suite the bench is on right now.
/// None means nobody picked a node yet or the item isn't down yet.
/// </summary>
[Serializable, NetSerializable]
public enum FactionResearchStep : byte
{
    None,
    Calibrate,
    Alloy,
    Record,
}

/// <summary>
/// One research node, like Urban Plasma or APA Mk II. Lives in YAML so balance never needs code.
/// </summary>
[Prototype("factionResearchNode")]
public sealed partial class FactionResearchNodePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Which faction owns it, matches the bench Faction, like Enclave or BoS.</summary>
    [DataField(required: true)]
    public string Faction = string.Empty;

    [DataField(required: true)]
    public LocId Name;

    [DataField]
    public LocId? Description;

    /// <summary>Group header on the tree, like Plasma or Power Armor.</summary>
    [DataField(required: true)]
    public LocId Group;

    /// <summary>Row inside the group, 0 is the top lane.</summary>
    [DataField]
    public int Lane;

    /// <summary>Column inside the lane, 0 is the left end.</summary>
    [DataField]
    public int Column;

    [DataField]
    public int Tier = 1;

    /// <summary>Nodes that have to be done first. Empty means it's a root and starts open.</summary>
    [DataField]
    public List<ProtoId<FactionResearchNodePrototype>> Requires = new();

    /// <summary>The real item that has to sit near the bench to work this node.</summary>
    [DataField(required: true)]
    public EntProtoId Item;

    /// <summary>What the item turns into once the node is finished. Null keeps the item as is.</summary>
    [DataField]
    public EntProtoId? Result;

    /// <summary>
    /// Workbench recipes this node turns on for its faction once it's uploaded. Same recipes the old blueprints used.
    /// </summary>
    [DataField]
    public List<ProtoId<LatheRecipePrototype>> RecipeUnlocks = new();

    /// <summary>Target wave for the calibration step. Frequency runs about 1 to 6, amplitude 0.2 to 1.</summary>
    [DataField]
    public float TargetFrequency = 3.2f;

    [DataField]
    public float TargetAmplitude = 0.72f;

    /// <summary>Starting odds for the alloy roll, 0 to 1.</summary>
    [DataField]
    public float BaseOdds = 0.4f;

    /// <summary>How much each failed roll adds to the next one.</summary>
    [DataField]
    public float FailStackBonus = 0.08f;

    // #Cythisiax Added - the alloy step burns a real reagent now instead of pretend copper and flux
    /// <summary>Reagents this node can ask for. One gets picked at random the first time the node is locked in. Empty uses the bench's pool.</summary>
    [DataField]
    public List<ProtoId<ReagentPrototype>> AlloyReagents = new();

    /// <summary>How many units it wants. Null means 10 for each tier.</summary>
    [DataField]
    public int? AlloyAmount;
}

/// <summary>
/// Goes on the bench. Faction picks which tree it shows.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class FactionResearchBenchComponent : Component
{
    [DataField(required: true)]
    public string Faction = string.Empty;

    [DataField]
    public string HolotapeSlot = "holotape";

    /// <summary>How far away the item can sit and still count, in tiles.</summary>
    [DataField]
    public float PlacementRange = 2f;

    /// <summary>Power the bench pulls while a session is running. Big on purpose, research is a power hog.</summary>
    [DataField]
    public float ActivePowerDraw = 15000f;

    [DataField]
    public float IdlePowerDraw = 200f;

    /// <summary>How close the calibration has to be, 0 to 100.</summary>
    [DataField]
    public int CalibrationLock = 90;

    /// <summary>A failed roll wrecks the item on the bench too, not just the reagents.</summary>
    [DataField]
    public bool FailDestroysItem = true;

    // #Cythisiax Added - what the alloy step can ask for when a node doesn't pick its own list. All of these come from grinding salvage ingots
    [DataField]
    public List<ProtoId<ReagentPrototype>> AlloyPool = new() { "Copper", "Iron", "Lead", "Zinc", "Silver", "Gold" };

    /// <summary>Units the alloy step wants per node tier, when the node doesn't set its own amount.</summary>
    [DataField]
    public int AlloyAmountPerTier = 10;

    // Session state, the server fills these in. Not saved, a fresh round is a fresh bench.
    [ViewVariables]
    public string? SelectedNode;

    [ViewVariables]
    public EntityUid? PlacedItem;

    [ViewVariables]
    public FactionResearchStep Step = FactionResearchStep.None;

    [ViewVariables]
    public int FailStacks;

    [ViewVariables]
    public string? LastRoll;

    [ViewVariables]
    public bool? LastRollOk;

    [ViewVariables]
    public List<string> SessionLog = new();
}

/// <summary>
/// Goes on a workbench. It can craft whatever its faction has researched, no blueprint needed.
/// </summary>
[RegisterComponent]
public sealed partial class FactionResearchWorkbenchComponent : Component
{
    [DataField(required: true)]
    public string Faction = string.Empty;
}

/// <summary>
/// Goes on a player through their job. Only these people can use a bench of the same faction or steal from another one.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class FactionResearcherComponent : Component
{
    [DataField(required: true)]
    public string Faction = string.Empty;
}

/// <summary>
/// Gets stuck on a holotape once a node is recorded on it. The progress only counts after it's uploaded.
/// </summary>
[RegisterComponent]
public sealed partial class FactionResearchTapeComponent : Component
{
    [DataField]
    public string Faction = string.Empty;

    [DataField]
    public string Node = string.Empty;

    [DataField]
    public bool Uploaded;
}

/// <summary>
/// One node as the window needs to draw it.
/// </summary>
[Serializable, NetSerializable]
public sealed class FactionResearchNodeEntry
{
    public string Id = string.Empty;
    public string Name = string.Empty;
    public string Description = string.Empty;
    public string Group = string.Empty;
    public int Lane;
    public int Column;
    public int Tier;
    public FactionResearchNodeState State;
    /// <summary>Display name of the item it needs, like Plasma Rifle.</summary>
    public string ItemName = string.Empty;
    /// <summary>Names of the nodes it needs first, for the hover text.</summary>
    public List<string> RequiresNames = new();
}

[Serializable, NetSerializable]
public sealed class FactionResearchBenchState : BoundUserInterfaceState
{
    public string Faction = string.Empty;
    public bool HasTape;
    /// <summary>True when the tape in the slot already has a recorded node on it.</summary>
    public bool TapeFilled;
    public List<FactionResearchNodeEntry> Nodes = new();
    public string? SelectedNode;
    public bool ItemPlaced;
    public FactionResearchStep Step;
    public float TargetFrequency;
    public float TargetAmplitude;
    public int CalibrationLock;
    public int FailStacks;
    /// <summary>Odds for the next alloy roll, 0 to 100.</summary>
    public int Odds;
    // #Cythisiax Added - the reagent this node's alloy step wants, filled in once it's locked in
    public string? AlloyReagent;
    public int AlloyAmount;
    public string? LastRoll;
    public bool? LastRollOk;
    /// <summary>Newest first.</summary>
    public List<string> Log = new();
}

// Client to server messages. The server checks everything again, the client never decides a result.

[Serializable, NetSerializable]
public sealed class FactionResearchSelectNodeMessage(string node) : BoundUserInterfaceMessage
{
    public readonly string Node = node;
}

[Serializable, NetSerializable]
public sealed class FactionResearchPlaceItemMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class FactionResearchCalibrateMessage(float frequency, float amplitude) : BoundUserInterfaceMessage
{
    public readonly float Frequency = frequency;
    public readonly float Amplitude = amplitude;
}

[Serializable, NetSerializable]
public sealed class FactionResearchHeatMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class FactionResearchBackMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class FactionResearchEjectTapeMessage : BoundUserInterfaceMessage;

/// <summary>
/// Shared math so the window's live readout and the server's check always agree.
/// </summary>
public static class FactionResearchMath
{
    public const float MinFrequency = 1f;
    public const float MaxFrequency = 6f;
    public const float MinAmplitude = 0.2f;
    public const float MaxAmplitude = 1f;

    /// <summary>How close a wave is to the target, 0 to 100.</summary>
    public static int Match(float frequency, float amplitude, float targetFrequency, float targetAmplitude)
    {
        var freqMiss = MathF.Abs(frequency - targetFrequency) / (MaxFrequency - MinFrequency);
        var ampMiss = MathF.Abs(amplitude - targetAmplitude) / (MaxAmplitude - MinAmplitude);
        var match = 100f - freqMiss * 140f - ampMiss * 80f;
        return (int) MathF.Round(Math.Clamp(match, 0f, 100f));
    }
}
