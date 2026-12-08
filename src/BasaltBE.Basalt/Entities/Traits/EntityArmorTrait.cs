using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed class EntityArmorTrait : EntityTrait {
    public readonly EntityContainer Armor;
    private (int X, int Y, int Z)? lastBootStep;

    public EntityArmorTrait(Entity entity) : base(entity) {
        Armor = new EntityContainer(
            entity,
            4,
            ContainerId.Armor,
            ContainerEnumName.Armor,
            ContainerType.Armor
        );
    }

    public override void OnSpawn() {
        if (Entity is Player player) {
            Armor.AddPersistent(player);
            SyncEquipment();
        }
    }

    public override void OnDespawn() {
        lastBootStep = null;
        if (Entity is Player player) Armor.RemovePersistence(player);
    }

    public override void OnMove() {
        if (Entity is not Player { Dead: false } player || player.Abilities.Get(PlayerAbility.Flying) ||
            player.Flags.Get(ActorFlag.Riding) ||
            player.GetTrait<EntityMovementTrait>() is not { VerticalCollision: true, Motion.Y: <= 0 } ||
            Armor.GetItem((int)ArmorSlot.Feet) is not { Enchanted: true } boots)
            return;

        int x = (int)MathF.Floor(player.Position.X);
        int y = (int)MathF.Floor(player.Position.Y - 0.001f);
        int z = (int)MathF.Floor(player.Position.Z);
        if (lastBootStep == (x, y, z)) return;
        lastBootStep = (x, y, z);

        FrostWalkerEnchantment.OnStep(boots, player.Dimension, x, y, z);
        if (!player.Abilities.Get(PlayerAbility.InstantBuild) &&
            player.Dimension.GetLoadedPermutation(x, y, z) is { } surface)
            SoulSpeedEnchantment.OnStep(boots, surface.Identifier);
    }

    public override void Read(CompoundTag entityTag) {
        if (entityTag.Get<ListTag>("Armor") is not { } items) return;

        foreach (Tag entry in items.Value) {
            if (entry is not CompoundTag item ||
                item.Get<ByteTag>("Slot") is not { } slot ||
                item.Get<StringTag>("Name") is not { } name ||
                item.Get<ByteTag>("Count") is not { } count)
                continue;

            if (slot.Value >= Armor.ContainerSize ||
                ItemPalette.Find(name.Value) is not { } type || count.Value == 0)
                continue;

            uint metadata = item.Get<ShortTag>("Damage") is { Value: var damage } ? unchecked((ushort)damage) : 0U;
            Armor.LoadItem(slot.Value, new ItemStack(type, count.Value, metadata, item.Get<CompoundTag>("tag")));
        }
    }

    public override void Write(CompoundTag entityTag) {
        ListTag items = new() { ElementType = TagType.Compound };
        for (int slot = 0; slot < Armor.ContainerSize; slot++) {
            if (Armor.GetItem(slot) is not { } stack) continue;

            CompoundTag item = new();
            item.Add("Name", new StringTag { Value = stack.Type.Identifier });
            item.Add("Count", new ByteTag { Value = checked((byte)stack.StackSize) });
            item.Add("Damage", new ShortTag { Value = unchecked((short)stack.Metadata) });
            item.Add("Slot", new ByteTag { Value = checked((byte)slot) });

            if (stack.Nbt is { } itemNbt) item.Add("tag", BasaltBE.Nbt.Nbt.Clone(itemNbt));

            items.Value.Add(item);
        }

        entityTag.Add("Armor", items);
    }

    public override void OnUseItem(ItemStack? item) {
        if (item is null || Entity is not Player player ||
            player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
            !ReferenceEquals(inventory.Inventory.GetItem(inventory.SelectedSlot), item))
            return;

        Equip(inventory, inventory.SelectedSlot);
    }

    internal bool Equip(PlayerInventoryTrait inventory, int inventorySlot) {
        if ((uint)inventorySlot >= inventory.Inventory.ContainerSize ||
            inventory.Inventory.GetItem(inventorySlot) is not { Type.ArmorSlot: ArmorSlot slot } item)
            return false;

        ItemStack? previous = Armor.GetItem((int)slot);
        if (previous is not null && (item.StackSize != 1 ||
            Entity is Player player && BindingEnchantment.PreventsUnequip(player, previous)))
            return false;

        ItemStack? equipped = inventory.Inventory.TakeItem(inventorySlot, 1);
        if (equipped is null) return false;

        Armor.SetItem((int)slot, equipped);
        if (previous is not null) inventory.Inventory.SetItem(inventorySlot, previous);
        SyncEquipment();
        return true;
    }

    public override void OnHurt(Events.Entities.EntityHurtEvent hurt) {
        if (hurt.Cause is EntityDamageCause.Drowning or EntityDamageCause.Void or EntityDamageCause.Starvation or EntityDamageCause.Poison or
            EntityDamageCause.FireTick or EntityDamageCause.Fall or EntityDamageCause.Wither or EntityDamageCause.Magic or
            EntityDamageCause.Freezing ||
            Entity is Player { GameType: GameType.Creative or GameType.Spectator })
            return;

        int durabilityDamage = Math.Max(1, (int)(hurt.Damage / 4));
        bool changed = false;
        for (int slot = 0; slot < Armor.ContainerSize; slot++) {
            ItemStack? item = Armor.GetItem(slot);
            if (item is null || item.Type.MaxDurability <= 0) continue;

            int previousDamage = item.Damage;
            item.DamageDurability(durabilityDamage, DurabilityCause.Hurt);
            if (ReferenceEquals(Armor.GetItem(slot), item))
                ThornsEnchantment.OnHurt(item, hurt);
            changed |= item.Damage != previousDamage || !ReferenceEquals(Armor.GetItem(slot), item);
        }

        if (changed) SyncEquipment();
    }

    public float ReduceDamage(float damage, EntityDamageCause cause) => ReduceDamage(damage, cause, 0);

    internal float ReduceDamage(float damage, EntityDamageCause cause, int breachLevel) {
        if (cause is EntityDamageCause.Starvation or EntityDamageCause.Void or EntityDamageCause.Poison) return damage;

        bool fallDamage = cause == EntityDamageCause.Fall;
        int armorProtection = 0;
        EnchantHurtContext context = new(cause, damage);
        for (int slot = 0; slot < Armor.ContainerSize; slot++) {
            ItemStack? item = Armor.GetItem(slot);
            if (item is null) continue;

            armorProtection += item.Type.ArmorProtection;
            ProtectionEnchantment.OnHurt(item, ref context);
            FireProtectionEnchantment.OnHurt(item, ref context);
            BlastProtectionEnchantment.OnHurt(item, ref context);
            ProjectileProtectionEnchantment.OnHurt(item, ref context);
            if (slot == (int)ArmorSlot.Feet)
                FeatherFallingEnchantment.OnHurt(item, ref context);
        }

        if (!fallDamage && cause is not (EntityDamageCause.FireTick or EntityDamageCause.Drowning or
            EntityDamageCause.Wither or EntityDamageCause.Magic or EntityDamageCause.Freezing)) {
            float armorReduction = Math.Clamp(armorProtection, 0, 20) * 0.04f;
            if (breachLevel > 0) armorReduction = Math.Max(0, armorReduction - breachLevel * 0.15f);
            context.Damage *= 1 - armorReduction;
        }
        return context.GetReducedDamage();
    }

    public MobArmorEquipmentPacket CreateEquipmentPacket() => new() {
        TargetRuntimeId = Entity.RuntimeId,
        Head = Armor.GetItem((int)ArmorSlot.Head)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor(),
        Torso = Armor.GetItem((int)ArmorSlot.Chest)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor(),
        Legs = Armor.GetItem((int)ArmorSlot.Legs)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor(),
        Feet = Armor.GetItem((int)ArmorSlot.Feet)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor(),
        Body = new NetworkItemStackDescriptor()
    };

    public void SyncEquipment() {
        if (Entity.SpawnedDimension is not { } dimension) return;

        MobArmorEquipmentPacket packet = CreateEquipmentPacket();
        if (Entity is Player player) player.SendPacket(packet);
        dimension.Broadcast(packet, Entity);
    }
}
