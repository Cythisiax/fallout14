// #Cythisiax Added - Draws the train floor cover over everything else on the floor layer.
using Content.Shared._Misfits.Train;
using Robust.Client.GameObjects;

namespace Content.Client._Misfits.Train;

/// <summary>
/// The train floor cover shares the floor object layer with rails, puddles and junk on the ground.
/// Giving it the biggest render order makes it draw last in that layer, so it sits over the ground stuff
/// but still under bodies, items and people.
/// </summary>
public sealed class TrainFloorCoverSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TrainFloorCoverComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<TrainFloorCoverComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            sprite.RenderOrder = uint.MaxValue;
    }
}
