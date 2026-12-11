// #Cythisiax Added - the raid check lives here now. It says in plain words why a faction can or can't
// raid another one yet, so the /raid panel can show it before anyone fills in the form
using System.Linq;
using Content.Shared._Misfits.Territory;
using Robust.Shared.Localization;

namespace Content.Server._Misfits.Territory;

public sealed partial class TerritorySystem
{
    /// <summary>
    /// Turns a war faction into the faction that holds ground for it. Rangers fight under the NCR banner.
    /// </summary>
    public static string? CanonFaction(string? faction)
    {
        return Canon(faction);
    }

    /// <summary>
    /// True when the faction holds ground and has a base, so it can be raided at all.
    /// The Enclave and the Great Khans only get a base once their first banner goes up.
    /// </summary>
    public bool HasBase(string faction)
    {
        faction = Canon(faction) ?? faction;
        foreach (var (map, index) in _regions.Keys)
        {
            if (BaseFactionOf(map, index) == faction)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Null when the attacker can raid the defender right now. Otherwise a short line saying what is missing.
    /// </summary>
    public string? RaidBlockReason(string attacker, string defender)
    {
        attacker = Canon(attacker) ?? attacker;
        defender = Canon(defender) ?? defender;

        if (attacker == defender)
            return Loc.GetString("territory-raid-same");

        if (!MajorFactions.Contains(attacker))
            return Loc.GetString("territory-raid-you-hold-nothing");

        if (!MajorFactions.Contains(defender))
            return Loc.GetString("territory-raid-they-hold-nothing", ("faction", FactionName(defender)));

        string? baseName = null;
        string? otherClaimant = null;
        var borders = false;

        foreach (var ((map, index), region) in _regions)
        {
            if (BaseFactionOf(map, index) != defender || region.Owner != defender)
                continue;

            if (!TryGetConfig(map, out var config) || index < 0 || index >= config.Regions.Count)
                continue;

            baseName ??= config.Regions[index].Name;

            if (!OwnsBorderingRegion(attacker, map, index))
                continue;

            borders = true;
            baseName = config.Regions[index].Name;

            if (region.State != TerritoryState.Contested)
                continue;

            if (region.Claimant == attacker)
                return null;

            otherClaimant ??= region.Claimant;
        }

        if (baseName == null)
            return Loc.GetString("territory-raid-no-base", ("faction", FactionName(defender)));

        if (!borders)
            return Loc.GetString("territory-raid-need-border", ("faction", FactionName(defender)), ("area", baseName));

        if (otherClaimant != null)
            return Loc.GetString("territory-raid-other-pressing", ("other", FactionName(otherClaimant)), ("area", baseName));

        return Loc.GetString("territory-raid-need-people", ("needed", MinForce), ("area", baseName));
    }
}
