using BasaltBE.Basalt.Entities.Types.Components;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Components = ["minecraft:rideable"])]
public sealed class RideableTrait(Entity entity) : EntityTrait(entity) {
    readonly Entity?[] riders = new Entity[Math.Clamp(
        entity.Type?.PropertiesPayload?.Components.Rideable?.SeatCount ??
            entity.Type?.PropertiesPayload?.Components.Rideable?.Seats?.Length ?? 1, 1, 16)];
    bool originalNoAi;

    internal bool AttachRider(Entity rider) {
        EntityRideableComponent? component = Entity.Type?.PropertiesPayload?.Components.Rideable;
        if (component is null || rider.Type is null || rider.GetTrait<EntityRidingTrait>() is not null ||
            component.FamilyTypes is { Length: > 0 } families && !families.Intersect(rider.Type.Families, StringComparer.Ordinal).Any())
            return false;

        for (int seatIndex = 0; seatIndex < riders.Length; seatIndex++) {
            if (riders[seatIndex] is not null) continue;

            if (!riders.Any(static entity => entity is not null)) {
                originalNoAi = Entity.Flags.Get(BasaltBE.Basalt.Entities.Enums.ActorFlag.NoAi);
                Entity.SetFlag(BasaltBE.Basalt.Entities.Enums.ActorFlag.NoAi, true);
            }

            EntityRidingTrait riding = new(rider, this, seatIndex);
            riders[seatIndex] = rider;
            rider.AddTrait(riding);
            riding.OnSpawn();
            return true;
        }

        return false;
    }

    internal void DetachRider(EntityRidingTrait riding) {
        if (riding.SeatIndex < 0 || riding.SeatIndex >= riders.Length || riders[riding.SeatIndex] != riding.Entity) return;
        riders[riding.SeatIndex] = null;
        if (riders.Any(static entity => entity is not null)) return;
        Entity.SetFlag(BasaltBE.Basalt.Entities.Enums.ActorFlag.NoAi, originalNoAi);
    }
}
