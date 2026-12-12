// #Cythisiax Added - draws the faction badge layer on top of faction robots
using Content.Shared._Misfits.RobotSlots;
using Robust.Client.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Client._Misfits.RobotSlots;

public sealed class RobotFactionMarkSystem : EntitySystem
{
    private const string MarkLayer = "robot-faction-mark";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RobotFactionMarkComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<RobotFactionMarkComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<RobotFactionMarkComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnStartup(EntityUid uid, RobotFactionMarkComponent comp, ComponentStartup args)
    {
        UpdateMark(uid, comp);
    }

    private void OnState(EntityUid uid, RobotFactionMarkComponent comp, ref AfterAutoHandleStateEvent args)
    {
        UpdateMark(uid, comp);
    }

    private void OnShutdown(EntityUid uid, RobotFactionMarkComponent comp, ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(uid, out var sprite) && sprite.LayerMapTryGet(MarkLayer, out var layer))
            sprite.LayerSetVisible(layer, false);
    }

    private void UpdateMark(EntityUid uid, RobotFactionMarkComponent comp)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        if (string.IsNullOrEmpty(comp.Rsi) || string.IsNullOrEmpty(comp.State))
        {
            if (sprite.LayerMapTryGet(MarkLayer, out var hidden))
                sprite.LayerSetVisible(hidden, false);
            return;
        }

        // Sits on top of everything else so the badge shows over the chassis, and turns with the robot
        var layer = sprite.LayerMapReserveBlank(MarkLayer);
        sprite.LayerSetRSI(layer, new ResPath(comp.Rsi));
        sprite.LayerSetState(layer, comp.State);
        sprite.LayerSetOffset(layer, comp.Offset);
        sprite.LayerSetVisible(layer, true);
    }
}
