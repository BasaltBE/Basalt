using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.Traits;

public sealed class EntityAiTrait : EntityTrait {
    private readonly EntityGoalSelector selector;
    private EntityMovementTrait? movement;
    private bool suspended;

    public EntityAiTrait(Entity entity) : base(entity) {
        EntityType type = entity.Type
            ?? throw new InvalidOperationException("An AI entity requires a registered type.");
        selector = new(EntityPalette.GetAiProfile(type).Goals, entity.RuntimeId);
    }

    public override void OnAdd() => movement = Entity.GetTrait<EntityMovementTrait>();

    public override void OnSpawn() => selector.Reset(Entity, Entity.RuntimeId, Entity.SimulationAge, movement);

    public override void Tick() {
        if (Entity.Dead || Entity.SpawnedDimension is not Dimension dimension || movement is null)
            return;

        if (Entity.Flags.Get(ActorFlag.NoAi) || Entity.GetTrait<RideableTrait>() is { RiderCount: > 0 }) {
            if (!suspended) {
                selector.Stop(Entity, Entity.SimulationAge, movement);
                suspended = true;
            }
            return;
        }

        suspended = false;
        selector.Tick(Entity, dimension, Entity.SimulationAge, movement);
    }

    public override void OnDeath() => selector.Stop(Entity, Entity.SimulationAge, movement);

    public override void OnDespawn() => selector.Stop(Entity, Entity.SimulationAge, movement);

    public override void OnRemove() => selector.Stop(Entity, Entity.SimulationAge, movement);

    public override void OnRespawn() => selector.Reset(Entity, Entity.RuntimeId, Entity.SimulationAge, movement);
}
