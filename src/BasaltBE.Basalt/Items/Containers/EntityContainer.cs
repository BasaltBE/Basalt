using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Containers;

public sealed class EntityContainer : Container {
    public readonly Entity Entity;

    public EntityContainer(
        Entity entity,
        int size,
        ContainerId containerId = ContainerId.Inventory,
        ContainerEnumName containerName = ContainerEnumName.Inventory,
        ContainerType type = ContainerType.Inventory,
        uint? dynamicId = null,
        int slotOffset = 0
    ) : base(size, containerId, containerName, type, dynamicId, slotOffset) {
        ArgumentNullException.ThrowIfNull(entity);
        Entity = entity;
    }

    public override bool CanContain(int slot, ItemStack item) =>
        base.CanContain(slot, item) && (ContainerId != ContainerId.Offhand || item.Type.Identifier is "minecraft:shield" or "minecraft:arrow");

    protected override long GetTargetActorId() => Entity.UniqueId;
}
