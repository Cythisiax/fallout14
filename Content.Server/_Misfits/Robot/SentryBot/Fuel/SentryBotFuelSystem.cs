// #Cythisiax Added - watches the Sentry Bot fusion core, warns the pilot when low and flags it empty
using Content.Server.PowerCell;
using Content.Server.Power.EntitySystems;
using Content.Shared._Misfits.Robot;
using Content.Shared._Misfits.Robot.SentryBot.Fuel;
using Content.Shared.Movement.Systems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._Misfits.Robot.SentryBot.Fuel;

public sealed class SentryBotFuelSystem : EntitySystem
{
    [Dependency] private readonly PowerCellSystem _powerCell = default!;
    [Dependency] private readonly BatterySystem _battery = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;

    public override void Initialize()
    {
        base.Initialize();

        // The cell changed event fires on every drain tick, on insert and on eject.
        SubscribeLocalEvent<SentryBotFuelComponent, PowerCellChangedEvent>(OnCellChanged);
        SubscribeLocalEvent<SentryBotFuelComponent, PowerCellSlotEmptyEvent>(OnSlotEmpty);
        SubscribeLocalEvent<SentryBotFuelComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<SentryBotFuelComponent, SentryBotMissileLaunchEvent>(OnMissileLaunch);
    }

    private void OnCellChanged(EntityUid uid, SentryBotFuelComponent comp, PowerCellChangedEvent args)
    {
        Refresh(uid, comp);
    }

    private void OnSlotEmpty(EntityUid uid, SentryBotFuelComponent comp, ref PowerCellSlotEmptyEvent args)
    {
        Refresh(uid, comp);
    }

    private void OnGunShot(EntityUid uid, SentryBotFuelComponent comp, ref GunShotEvent args)
    {
        Spend(uid, comp, comp.ChargePerShot);
    }

    private void OnMissileLaunch(EntityUid uid, SentryBotFuelComponent comp, SentryBotMissileLaunchEvent args)
    {
        // Best effort only, the missile system itself also refuses when empty.
        // The charge is taken when the missile actually leaves, see SpendMissile.
        if (comp.Empty)
            args.Handled = true;
    }

    /// <summary>
    /// Takes the missile's share of the core, called by the launcher when a missile actually fires.
    /// </summary>
    public void SpendMissile(EntityUid uid)
    {
        if (TryComp<SentryBotFuelComponent>(uid, out var comp))
            Spend(uid, comp, comp.ChargePerMissile);
    }

    private void Spend(EntityUid uid, SentryBotFuelComponent comp, float amount)
    {
        if (amount <= 0f || comp.Empty)
            return;

        if (!_powerCell.TryGetBatteryFromSlot(uid, out var cellEnt, out var battery))
            return;

        _battery.UseCharge(cellEnt.Value, amount, battery);
    }

    /// <summary>
    /// Works out how full the core is and updates the empty flag and warnings.
    /// </summary>
    private void Refresh(EntityUid uid, SentryBotFuelComponent comp)
    {
        var empty = true;
        var fraction = 0f;

        if (_powerCell.TryGetBatteryFromSlot(uid, out var battery))
        {
            fraction = battery.MaxCharge > 0f ? battery.CurrentCharge / battery.MaxCharge : 0f;
            empty = battery.CurrentCharge < comp.EmptyBelow;
        }

        if (empty != comp.Empty)
        {
            comp.Empty = empty;
            Dirty(uid, comp);
            _speed.RefreshMovementSpeedModifiers(uid);

            if (empty)
            {
                _popup.PopupEntity(Loc.GetString("sentrybot-fuel-empty"), uid, uid, PopupType.LargeCaution);
                comp.LowWarned = true;
            }
        }

        if (empty)
            return;

        if (fraction <= comp.LowFraction)
        {
            if (!comp.LowWarned)
            {
                comp.LowWarned = true;
                _popup.PopupEntity(Loc.GetString("sentrybot-fuel-low"), uid, uid, PopupType.MediumCaution);
            }
        }
        else if (fraction > comp.LowFraction + 0.05f)
        {
            // A fresh core went in, so the warning can show again later.
            comp.LowWarned = false;
        }
    }
}
