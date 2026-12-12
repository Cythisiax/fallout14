// #Cythisiax Added - the gun in your hands swings to follow your mouse and kicks back when it fires
// it turns the in hand sprite layers on the mob around the hand, your own aim comes straight from the mouse
// and everyone else's comes from the server a few times a second and gets smoothed out

using System.Numerics;
using Content.Shared._Misfits.Weapons.Ranged;
using Content.Shared.CombatMode;
using Content.Shared.Hands.Components;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Client._Misfits.Weapons.Ranged;

public sealed class GunSwaySystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private MuzzleTipSystem _muzzleTip = default!;

    // how often we tell the server where we aim, and how far the mouse has to move first
    private const float SendGap = 0.1f;
    private static readonly double SendAngle = MathHelper.DegreesToRadians(3.0);

    // how fast the drawn gun catches up to the aim, yours is snappy and other people's is softer to hide the gaps
    private const float LocalFollow = 22f;
    private const float RemoteFollow = 10f;

    // recoil spring, stiff with a little bounce at the end
    private const float Stiffness = 420f;
    private const float Damping = 26f;

    // one tile is 32 pixels, offsets get snapped to that so the gun never sits between pixels
    private const float Art = 32f;

    private readonly Dictionary<EntityUid, SwayState> _states = new();
    private readonly List<EntityUid> _gone = new();
    private readonly System.Random _rand = new();

    private float _sendTimer;
    private Angle _lastSentAim;
    private bool _lastSentActive;

    private sealed class SwayState
    {
        public float Swing;       // smoothed aim swing in radians
        public float Kick;        // recoil turn in radians
        public float KickVel;
        public float Back;        // recoil push back in tiles
        public float BackVel;
        public Vector2 Jitter;    // little random shove per shot
        public bool Touched;      // we've changed its layers and need to put them back
        public HandLocation Hand;
        public EntityUid Gun;
        public Angle SmoothAim;   // aim pose direction, smoothed
        public bool HasAim;
        public bool PoseLayer;    // the aimed gun art layer is on the mob
        public bool PoseBehind;   // it sits behind the body
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _states.Clear();
    }

    /// <summary>
    /// Called when a gun fires so the held sprite jumps back and climbs.
    /// </summary>
    public void Kick(EntityUid gunUid)
    {
        if (!_containers.TryGetContainingContainer((gunUid, null, null), out var container))
            return;

        var holder = container.Owner;
        if (!TryComp(gunUid, out GunComponent? gun))
            return;

        if (!_states.TryGetValue(holder, out var state))
        {
            state = new SwayState();
            _states[holder] = state;
        }

        // heavier guns and guns that already shake the camera more kick harder
        var strength = Math.Clamp(gun.CameraRecoilScalarModified, 0.4f, 2.5f);
        if (TryComp(gunUid, out ItemComponent? item))
        {
            strength *= item.Size.Id switch
            {
                "Tiny" => 0.6f,
                "Small" => 0.75f,
                "Normal" => 0.9f,
                "Large" => 1.1f,
                _ => 1.3f,
            };
        }

        // fast guns get a smaller kick per shot so automatics shudder instead of flailing
        if (gun.FireRateModified > 4f)
            strength *= Math.Clamp(4f / gun.FireRateModified, 0.45f, 1f);

        var climb = MathHelper.DegreesToRadians(7f) * strength;
        var shake = MathHelper.DegreesToRadians(2.5f) * strength;
        state.Kick = Math.Clamp(state.Kick + climb + (_rand.NextSingle() - 0.5f) * shake, -0.45f, 0.45f);
        state.Back = Math.Min(state.Back + 0.06f * strength, 0.16f);
        state.Jitter = new Vector2(_rand.NextSingle() - 0.5f, _rand.NextSingle() - 0.5f) * (1.5f / Art) * strength;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // big hitches shouldn't fling the spring around
        var dt = Math.Min(frameTime, 1f / 20f);
        var local = _player.LocalEntity;
        var eyeRot = _eye.CurrentEye.Rotation;

        Angle? localAim = null;
        if (local != null)
            localAim = UpdateLocalAim(local.Value, dt);

        var query = EntityQueryEnumerator<HandsComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var hands, out var sprite, out var xform))
        {
            // only mobs drawn upright, the maths is in screen space
            if (!sprite.NoRotation)
                continue;

            var hasState = _states.TryGetValue(uid, out var state);

            if (!TryFindGun(hands, out var gun, out var hand))
            {
                if (hasState)
                    Release(uid, sprite, hands, state!);
                continue;
            }

            // where they're aiming right now, if at all
            Angle? aim = null;
            if (uid == local)
            {
                aim = localAim;
            }
            else if (TryComp(uid, out GunAimComponent? aimComp) && aimComp.Active &&
                     TryComp(uid, out CombatModeComponent? combat) && combat.IsInCombatMode)
            {
                // combat mode check too so a body someone left behind doesn't keep aiming forever
                aim = aimComp.Aim;
            }

            // nothing to show and nothing settling, leave the sprite alone
            if (aim == null && (!hasState || IsSettled(state!)))
            {
                if (hasState)
                    Release(uid, sprite, hands, state!);
                continue;
            }

            if (!hasState)
            {
                state = new SwayState();
                _states[uid] = state;
            }

            // gun changed hands or got swapped, the old in hand layers are already gone
            if (state!.Gun != gun || state.Hand != hand)
            {
                RemovePoseLayer(uid, sprite);
                state.Gun = gun;
                state.Hand = hand;
                state.HasAim = false;
            }

            // guns with item art data get drawn pointing straight at the mouse, mirrored when aiming left
            if (aim != null && _muzzleTip.TryGetTable(gun, out var table) && table.IconState != null)
            {
                DrawAimPose(uid, sprite, hands, hand, state, table, aim.Value, eyeRot, uid == local, dt);
                continue;
            }

            // no art data or not aiming, the old tilt of the in hand sprite
            if (state.PoseLayer)
                RemovePoseLayer(uid, sprite, hands, state);

            var quarter = GunSwayMath.Quarter(_xform.GetWorldRotation(xform) + eyeRot);

            var target = 0f;
            if (aim != null)
                target = GunSwayMath.Swing(quarter, aim.Value + eyeRot);

            var follow = uid == local ? LocalFollow : RemoteFollow;
            state.Swing += (target - state.Swing) * (1f - MathF.Exp(-follow * dt));

            StepSpring(state, dt);

            // the muzzle climbs toward the top of the screen, which way that turns depends on facing
            var climbSign = quarter switch
            {
                1 => 1f,
                3 => -1f,
                _ => 0.35f,
            };

            var angle = state.Swing + state.Kick * climbSign;
            var pivot = GunSwayMath.Pivot(quarter, hand);

            // push back down the barrel plus the little shove
            var barrel = new Angle(GunSwayMath.FacingAngle(quarter).Theta + angle).ToVec();
            var offset = GunSwayMath.PivotOffset(pivot, angle) - barrel * state.Back + state.Jitter;
            offset = new Vector2(MathF.Round(offset.X * Art) / Art, MathF.Round(offset.Y * Art) / Art);

            ApplyToLayers(uid, sprite, hands, hand, new Angle(angle), offset);
            state.Touched = true;
        }

        // drop anything that wandered off
        _gone.Clear();
        foreach (var uid in _states.Keys)
        {
            if (!Exists(uid))
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            _states.Remove(uid);
        }
    }

    private const string PoseKey = "misfits-gun-aim";

    private void DrawAimPose(EntityUid uid, SpriteComponent sprite, HandsComponent hands, HandLocation hand,
        SwayState state, MuzzlePointPrototype table, Angle aim, Angle eyeRot, bool isLocal, float dt)
    {
        // follow the aim, snappy for you and softer for other people
        if (!state.HasAim)
        {
            state.SmoothAim = aim;
            state.HasAim = true;
        }
        else
        {
            var follow = isLocal ? LocalFollow : RemoteFollow;
            var diff = Angle.ShortestDistance(state.SmoothAim, aim).Theta;
            state.SmoothAim = new Angle(state.SmoothAim.Theta + diff * (1f - MathF.Exp(-follow * dt))).Reduced();
        }

        StepSpring(state, dt);

        var screenAim = state.SmoothAim + eyeRot;

        // muzzle climb always goes toward the top of the screen
        var climb = Math.Cos(screenAim.Theta) < -0.01 ? -state.Kick : state.Kick;
        if (!GunSwayMath.TryAimPose(table, new Angle(screenAim.Theta + climb), out var pose))
            return;

        var offset = pose.Offset - screenAim.ToVec() * state.Back + state.Jitter;
        offset = new Vector2(MathF.Round(offset.X * Art) / Art, MathF.Round(offset.Y * Art) / Art);

        // pointing up the gun goes behind the body, otherwise in front
        var behind = Math.Sin(screenAim.Theta) > 0.35;
        var ent = (uid, sprite);

        if (state.PoseLayer && state.PoseBehind != behind)
            RemovePoseLayer(uid, sprite);

        if (!state.PoseLayer || !_sprite.LayerMapTryGet(ent, PoseKey, out var index, false))
        {
            var spec = new SpriteSpecifier.Rsi(new ResPath("/Textures/" + table.ID), table.IconState!);
            index = _sprite.AddLayer(ent, spec, behind ? 0 : null);
            _sprite.LayerMapSet(ent, PoseKey, index);
            state.PoseLayer = true;
            state.PoseBehind = behind;
        }

        _sprite.LayerSetRotation(ent, index, new Angle(pose.Rotation));
        _sprite.LayerSetScale(ent, index, pose.Scale);
        _sprite.LayerSetOffset(ent, index, offset);

        // hide the normal in hand art while the aimed one shows, it comes back when they stop aiming
        // #Cythisiax Fixed - the hands list is look only for us, so grab it first then look it up
        IReadOnlyDictionary<HandLocation, HashSet<string>> revealed = hands.RevealedLayers;
        if (revealed.TryGetValue(hand, out var keys))
        {
            foreach (var key in keys)
            {
                if (_sprite.LayerMapTryGet(ent, key, out var handIndex, false))
                {
                    _sprite.LayerSetVisible(ent, handIndex, false);
                    _sprite.LayerSetRotation(ent, handIndex, Angle.Zero);
                    _sprite.LayerSetOffset(ent, handIndex, Vector2.Zero);
                }
            }
        }

        state.Touched = true;
    }

    // takes the aimed gun art off and shows the normal in hand art again
    private void RemovePoseLayer(EntityUid uid, SpriteComponent sprite, HandsComponent hands, SwayState state)
    {
        RemovePoseLayer(uid, sprite);
        state.PoseLayer = false;
        state.HasAim = false;

        // #Cythisiax Fixed - the hands list is look only for us, so grab it first then look it up
        IReadOnlyDictionary<HandLocation, HashSet<string>> revealed = hands.RevealedLayers;
        if (!revealed.TryGetValue(state.Hand, out var keys))
            return;

        foreach (var key in keys)
        {
            if (_sprite.LayerMapTryGet((uid, sprite), key, out var index, false))
                _sprite.LayerSetVisible((uid, sprite), index, true);
        }
    }

    private void RemovePoseLayer(EntityUid uid, SpriteComponent sprite)
    {
        if (_sprite.LayerMapTryGet((uid, sprite), PoseKey, out _, false))
            _sprite.RemoveLayer((uid, sprite), PoseKey, false);

        if (_states.TryGetValue(uid, out var state))
            state.PoseLayer = false;
    }

    private Angle? UpdateLocalAim(EntityUid local, float dt)
    {
        Angle? aim = null;

        if (TryComp(local, out CombatModeComponent? combat) && combat.IsInCombatMode &&
            TryComp(local, out HandsComponent? hands) && TryFindGun(hands, out _, out _) &&
            _input.MouseScreenPosition.IsValid)
        {
            var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
            var self = _xform.GetMapCoordinates(local);

            if (mouse.MapId != MapId.Nullspace && mouse.MapId == self.MapId)
            {
                var dir = mouse.Position - self.Position;
                if (dir.LengthSquared() > 0.0001f)
                    aim = dir.ToAngle();
            }
        }

        // tell the server now and then so other people see it
        _sendTimer -= dt;
        var active = aim != null;
        if (_sendTimer <= 0f)
        {
            var moved = active && Math.Abs(Angle.ShortestDistance(_lastSentAim, aim!.Value).Theta) > SendAngle;
            if (active != _lastSentActive || moved)
            {
                RaiseNetworkEvent(new RequestGunAimEvent
                {
                    Aim = aim ?? _lastSentAim,
                    Active = active,
                });

                if (aim != null)
                    _lastSentAim = aim.Value;
                _lastSentActive = active;
                _sendTimer = SendGap;
            }
        }

        return aim;
    }

    private static void StepSpring(SwayState state, float dt)
    {
        // two small steps so the stiff spring stays steady at low frame rates
        var h = dt * 0.5f;
        for (var i = 0; i < 2; i++)
        {
            state.KickVel += (-Stiffness * state.Kick - Damping * state.KickVel) * h;
            state.Kick += state.KickVel * h;
            state.BackVel += (-Stiffness * state.Back - Damping * state.BackVel) * h;
            state.Back += state.BackVel * h;
        }

        // the shove fades on its own
        state.Jitter *= MathF.Exp(-30f * dt);
    }

    private static bool IsSettled(SwayState state)
    {
        return MathF.Abs(state.Swing) < 0.002f &&
               MathF.Abs(state.Kick) < 0.002f && MathF.Abs(state.KickVel) < 0.01f &&
               MathF.Abs(state.Back) < 0.002f && MathF.Abs(state.BackVel) < 0.01f &&
               state.Jitter.LengthSquared() < 0.0001f;
    }

    private bool TryFindGun(HandsComponent hands, out EntityUid gun, out HandLocation location)
    {
        gun = default;
        location = HandLocation.Right;

        // active hand first since that's the one that shoots
        if (hands.ActiveHand is { HeldEntity: { } active } activeHand && HasComp<GunComponent>(active))
        {
            gun = active;
            location = activeHand.Location;
            return true;
        }

        foreach (var hand in hands.Hands.Values)
        {
            if (hand.HeldEntity is { } held && HasComp<GunComponent>(held))
            {
                gun = held;
                location = hand.Location;
                return true;
            }
        }

        return false;
    }

    private void ApplyToLayers(EntityUid uid, SpriteComponent sprite, HandsComponent hands, HandLocation hand, Angle angle, Vector2 offset)
    {
        // #Cythisiax Fixed - the hands list is look only for us, so grab it first then look it up, calling straight on it broke the build
        IReadOnlyDictionary<HandLocation, HashSet<string>> revealed = hands.RevealedLayers;
        if (!revealed.TryGetValue(hand, out var keys))
            return;

        foreach (var key in keys)
        {
            if (!_sprite.LayerMapTryGet((uid, sprite), key, out var index, false))
                continue;

            _sprite.LayerSetRotation((uid, sprite), index, angle);
            _sprite.LayerSetOffset((uid, sprite), index, offset);
        }
    }

    // puts the layers back to normal and forgets about this mob
    private void Release(EntityUid uid, SpriteComponent sprite, HandsComponent hands, SwayState state)
    {
        if (state.PoseLayer)
            RemovePoseLayer(uid, sprite, hands, state);

        if (state.Touched)
            ApplyToLayers(uid, sprite, hands, state.Hand, Angle.Zero, Vector2.Zero);

        _states.Remove(uid);
    }
}
