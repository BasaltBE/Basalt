using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Effects.Vanilla;
using BasaltBE.Basalt.Events.Entities;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"], Components = ["minecraft:health"])]
public sealed class EntityEffectTrait(Entity entity) : EntityTrait(entity) {
    private SortedDictionary<int, List<ActiveEffect>>? effects;
    private bool applied;

    public bool Apply(Effect effect, int durationTicks, int amplifier = 0, bool showParticles = true) {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)amplifier, 31u);
        Entity.SpawnedDimension?.World?.CheckOwnership();
        if (Entity.Dead || !ReferenceEquals(EffectPalette.Find(effect.BedrockId), effect)) return false;
        if ((effect is OozingEffect && Entity.Type?.Identifier == "minecraft:slime") ||
            (effect is InfestedEffect && Entity.Type?.Identifier == "minecraft:silverfish") ||
            (effect is FreezingEffect && FreezingEffect.Immune(Entity)))
            return false;

        if (effect is InstantEffect instant)
            return instant.ApplyInstant(new EffectContext(Entity, amplifier, 1));

        effects ??= new();
        if (!effects.TryGetValue(effect.BedrockId, out List<ActiveEffect>? stack)) {
            ActiveEffect entry = new(effect, amplifier, durationTicks, showParticles);
            effects.Add(effect.BedrockId, [entry]);
            if (applied) {
                entry.Effect.OnApply(Context(entry));
                Broadcast(entry, MobEffectEvent.Add);
            }
            return true;
        }

        ActiveEffect previous = stack[0];
        int index = 0;
        while (index < stack.Count && stack[index].Amplifier > amplifier) {
            if (stack[index].RemainingTicks >= durationTicks) return false;
            index++;
        }

        ActiveEffect next = new(effect, amplifier, durationTicks, showParticles);
        if (index < stack.Count && stack[index].Amplifier == amplifier) {
            if (stack[index].RemainingTicks > durationTicks) return false;
            if (stack[index] == next) return false;
            stack[index] = next;
        } else {
            stack.Insert(index, next);
        }

        while (index + 1 < stack.Count && stack[index + 1].RemainingTicks <= durationTicks)
            stack.RemoveAt(index + 1);

        if (applied && index == 0) {
            next.Effect.OnReplace(Context(previous), Context(next));
            Broadcast(next, MobEffectEvent.Update);
        }
        return true;
    }

    public bool Remove(Effect effect) {
        ArgumentNullException.ThrowIfNull(effect);
        Entity.SpawnedDimension?.World?.CheckOwnership();
        if (effects is null || !effects.Remove(effect.BedrockId, out List<ActiveEffect>? stack)) return false;

        if (applied) {
            ActiveEffect entry = stack[0];
            entry.Effect.OnRemove(Context(entry));
            Broadcast(entry, MobEffectEvent.Remove);
        }
        return true;
    }

    public int Clear() {
        Entity.SpawnedDimension?.World?.CheckOwnership();
        if (effects is not { Count: > 0 } active) return 0;

        effects = null;
        if (applied) {
            foreach (List<ActiveEffect> stack in active.Values) {
                ActiveEffect entry = stack[0];
                entry.Effect.OnRemove(Context(entry));
                Broadcast(entry, MobEffectEvent.Remove);
            }
        }
        return active.Count;
    }

    public override void Tick() {
        if (Entity.Dead || !applied || effects is not { Count: > 0 } active) return;

        Span<int> ids = active.Count <= 64 ? stackalloc int[active.Count] : new int[active.Count];
        int index = 0;
        foreach (int id in active.Keys) ids[index++] = id;

        foreach (int id in ids) {
            if (Entity.Dead || !active.TryGetValue(id, out List<ActiveEffect>? stack)) continue;

            ActiveEffect current = stack[0];
            current.Effect.OnTick(Context(current));
            if (Entity.Dead || !ReferenceEquals(effects, active) ||
                !active.TryGetValue(id, out List<ActiveEffect>? updated) || !ReferenceEquals(stack, updated) ||
                stack[0] != current)
                continue;

            for (int i = stack.Count - 1; i >= 0; i--) {
                ActiveEffect entry = stack[i];
                if (entry.RemainingTicks == 1) stack.RemoveAt(i);
                else stack[i] = entry with { RemainingTicks = entry.RemainingTicks - 1 };
            }

            if (current.RemainingTicks > 1) continue;

            if (stack.Count == 0) active.Remove(id);
            if (stack.Count == 0) {
                current.Effect.OnRemove(Context(current));
                Broadcast(current, MobEffectEvent.Remove);
            } else {
                ActiveEffect resumed = stack[0];
                resumed.Effect.OnReplace(Context(current), Context(resumed));
                Broadcast(resumed, MobEffectEvent.Update);
            }
        }
    }

    public override void OnSpawn() {
        if (applied) return;

        applied = true;
        if (effects is null) return;

        foreach (List<ActiveEffect> stack in effects.Values) {
            ActiveEffect entry = stack[0];
            entry.Effect.OnApply(Context(entry));
            if (Entity is Player player) player.SendPacket(CreatePacket(entry, MobEffectEvent.Add));
        }
    }

    public override void OnDespawn() {
        if (!applied) return;

        applied = false;
        if (effects is null) return;

        Entity.GetTrait<EntityHealthTrait>()?.SuspendEffectHealth(
            effects.ContainsKey(EffectPalette.HealthBoost.BedrockId),
            effects.ContainsKey(EffectPalette.Absorption.BedrockId));

        foreach (List<ActiveEffect> stack in effects.Values) {
            ActiveEffect entry = stack[0];
            if (entry.Effect is not (HealthBoostEffect or AbsorptionEffect)) entry.Effect.OnRemove(Context(entry));
        }
    }

    public override void OnRespawn() => Clear();

    public override void OnHurt(EntityHurtEvent hurt) {
        if (GetAmplifier(EffectPalette.Infested) is not null) InfestedEffect.OnHurt(Entity);
    }

    public override void OnDeath(EntityDeathEvent death) {
        if (GetAmplifier(EffectPalette.WindCharged) is not null) WindChargedEffect.OnDeath(Entity);
        if (GetAmplifier(EffectPalette.Weaving) is not null) WeavingEffect.OnDeath(Entity);
        if (GetAmplifier(EffectPalette.Oozing) is not null) OozingEffect.OnDeath(Entity);
    }

    public override void Read(CompoundTag tag) {
        if (tag.Get<ListTag>("ActiveEffects") is not { } saved) return;

        foreach (Tag value in saved.Value) {
            if (value is not CompoundTag entry || entry.Get<StringTag>("Name") is not { } name ||
                EffectPalette.Find(name.Value) is not { } effect ||
                effect is InstantEffect ||
                entry.Get<IntTag>("Duration") is not { Value: > 0 } duration ||
                entry.Get<ByteTag>("Amplifier") is not { Value: <= 31 } amplifier)
                continue;

            Apply(effect, duration.Value, amplifier.Value, entry.Get<ByteTag>("ShowParticles")?.Value != 0);
        }
    }

    public override void Write(CompoundTag tag) {
        if (effects is not { Count: > 0 }) return;

        ListTag saved = new() { ElementType = TagType.Compound };
        foreach (List<ActiveEffect> stack in effects.Values) {
            foreach (ActiveEffect entry in stack) {
                saved.Value.Add(new CompoundTag()
                    .Add("Name", new StringTag { Value = entry.Effect.Identifier })
                    .Add("Duration", new IntTag { Value = entry.RemainingTicks })
                    .Add("Amplifier", new ByteTag { Value = (byte)entry.Amplifier })
                    .Add("ShowParticles", new ByteTag { Value = entry.ShowParticles ? (byte)1 : (byte)0 }));
            }
        }
        tag.Add("ActiveEffects", saved);
    }

    internal int? GetAmplifier(Effect effect) =>
        effects?.TryGetValue(effect.BedrockId, out List<ActiveEffect>? stack) == true ? stack[0].Amplifier : null;

    internal float ModifyMeleeDamage(float damage) {
        if (effects is null) return damage;
        foreach (List<ActiveEffect> stack in effects.Values) {
            ActiveEffect entry = stack[0];
            damage = entry.Effect.ModifyMeleeDamage(Context(entry), damage);
        }
        return damage;
    }

    internal void SendActive(Action<DataPacket> send) {
        if (effects is null) return;
        foreach (List<ActiveEffect> stack in effects.Values) send(CreatePacket(stack[0], MobEffectEvent.Add));
    }

    private EffectContext Context(ActiveEffect entry) => new(Entity, entry.Amplifier, entry.RemainingTicks);

    private void Broadcast(ActiveEffect entry, MobEffectEvent action) =>
        Entity.SpawnedDimension?.Broadcast(CreatePacket(entry, action), Entity);

    private MobEffectPacket CreatePacket(ActiveEffect entry, MobEffectEvent action) => new() {
        TargetRuntimeId = Entity.RuntimeId,
        Event = action,
        EffectId = entry.Effect.BedrockId,
        Amplifier = entry.Amplifier,
        DurationTicks = action == MobEffectEvent.Remove ? 0 : entry.RemainingTicks,
        ShowParticles = entry.ShowParticles,
        Tick = Entity.Movement?.InputTick ?? 0
    };

    private readonly record struct ActiveEffect(Effect Effect, int Amplifier, int RemainingTicks, bool ShowParticles);
}
