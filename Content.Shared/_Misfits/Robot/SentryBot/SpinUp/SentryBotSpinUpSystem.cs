// #Cythisiax Added - handles the minigun spin up and wind down by nudging the gun fire rate
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._Misfits.Robot.SentryBot.SpinUp;

/// <summary>
/// Raises the fire rate the longer the gun keeps shooting and lowers it again after it stops.
/// Runs in Shared so the client predicts the same fire rate as the server.
/// Does nothing with ammo or overheat.
/// </summary>
public sealed class SentryBotSpinUpSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;

    /// <summary>
    /// How far the level has to drift before we bother refreshing the gun, keeps network traffic down.
    /// </summary>
    private const float RefreshStep = 0.05f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SentryBotSpinUpComponent, GunRefreshModifiersEvent>(OnRefresh);
        SubscribeLocalEvent<SentryBotSpinUpComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<SentryBotSpinUpComponent, GunShotEvent>(OnGunShot);
    }

    private void OnRefresh(Entity<SentryBotSpinUpComponent> ent, ref GunRefreshModifiersEvent args)
    {
        var baseRate = args.Gun.Comp.FireRate;
        if (baseRate <= 0f || args.FireRate <= 0f)
            return;

        var target = ent.Comp.MinFireRate + (ent.Comp.MaxFireRate - ent.Comp.MinFireRate) * ent.Comp.Level;

        // Scale against the gun's own base rate so other fire rate boosts still stack.
        args.FireRate *= target / baseRate;
        ent.Comp.AppliedLevel = ent.Comp.Level;
    }

    private void OnShotAttempted(Entity<SentryBotSpinUpComponent> ent, ref ShotAttemptedEvent args)
    {
        // Prediction replays the same tick many times, only count the real one.
        if (!_timing.IsFirstTimePredicted)
            return;

        UpdateLevel(ent);
    }

    private void OnGunShot(Entity<SentryBotSpinUpComponent> ent, ref GunShotEvent args)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        UpdateLevel(ent);
        ent.Comp.LastShot = _timing.CurTime;
    }

    /// <summary>
    /// Brings the spin level up to date for the time passed, then refreshes the gun if it moved enough.
    /// </summary>
    private void UpdateLevel(Entity<SentryBotSpinUpComponent> ent)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;

        if (comp.LastUpdate == TimeSpan.Zero)
            comp.LastUpdate = now;

        var dt = (float) (now - comp.LastUpdate).TotalSeconds;
        comp.LastUpdate = now;

        if (dt > 0f)
        {
            var sinceShot = (float) (now - comp.LastShot).TotalSeconds;
            var firing = comp.LastShot != TimeSpan.Zero && sinceShot <= comp.ReleaseGrace;

            if (firing)
                comp.Level += dt / MathF.Max(comp.SpinUpTime, 0.01f);
            else
                comp.Level -= dt / MathF.Max(comp.WindDownTime, 0.01f);

            comp.Level = Math.Clamp(comp.Level, 0f, 1f);
        }

        var atEdge = (comp.Level <= 0f || comp.Level >= 1f) && comp.Level != comp.AppliedLevel;
        if (MathF.Abs(comp.Level - comp.AppliedLevel) >= RefreshStep || atEdge)
            _gun.RefreshModifiers(ent.Owner);
    }
}
