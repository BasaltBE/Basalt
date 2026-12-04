using BasaltBE.Basalt.Items;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

internal sealed class PotionCloudTrait(Entity entity, PotionPalette.Potion potion, Entity? owner, int color)
    : EntityTrait(entity) {
    private const int WaitTicks = 10;
    private const int DurationTicks = 600;
    private const int ReapplyTicks = 20;
    private const float InitialRadius = 3;
    private const float MinimumRadius = 0.5f;
    private const float RadiusLossPerUse = 0.5f;
    private readonly Dictionary<ulong, ulong> nextApplication = [];
    private readonly List<Entity> nearby = [];
    private float radius = InitialRadius;

    public override void OnAdd() {
        Entity.Flags.PotionColor = color;
        Entity.Flags.AreaEffectCloudRadius = radius;
        Entity.Flags.AreaEffectCloudWait = WaitTicks;
        Entity.Flags.AreaEffectCloudDuration = WaitTicks + DurationTicks;
        Entity.Flags.AreaEffectCloudParticle = (int)ParticleType.MobSpell;
    }

    public override void Tick() {
        if (Entity.SpawnedDimension is not { } dimension) return;

        ulong age = Entity.SimulationAge;
        if (age < WaitTicks) return;

        radius -= InitialRadius / DurationTicks;
        if (age >= WaitTicks + DurationTicks || radius < MinimumRadius) {
            Entity.Despawn();
            return;
        }

        if (age % 5 != 0) return;

        int minCellX = (int)MathF.Floor(Entity.Position.X - radius) >> 3;
        int maxCellX = (int)MathF.Floor(Entity.Position.X + radius) >> 3;
        int minCellZ = (int)MathF.Floor(Entity.Position.Z - radius) >> 3;
        int maxCellZ = (int)MathF.Floor(Entity.Position.Z + radius) >> 3;
        Entity? source = owner?.SpawnedDimension == dimension ? owner : null;

        for (int x = minCellX; x <= maxCellX; x++) {
            for (int z = minCellZ; z <= maxCellZ; z++) {
                nearby.AddRange(dimension.EntityIndex.GetCellEntities(x, z));
            }
        }

        foreach (Entity target in nearby) {
            if (target.Dead || target.SpawnedDimension != dimension ||
                target is Player { GameType: GameType.Spectator } ||
                target.GetTrait<EntityEffectTrait>() is null ||
                nextApplication.GetValueOrDefault(target.RuntimeId) > age ||
                MathF.Abs(target.Position.Y - Entity.Position.Y) > 1)
                continue;

            float deltaX = target.Position.X - Entity.Position.X;
            float deltaZ = target.Position.Z - Entity.Position.Z;
            if (deltaX * deltaX + deltaZ * deltaZ > radius * radius) continue;

            nextApplication[target.RuntimeId] = age + ReapplyTicks;
            if (!potion.Apply(target, 0.25f, 0.5f, source)) continue;

            radius -= RadiusLossPerUse;
            if (radius < MinimumRadius) break;
        }

        nearby.Clear();
        if (radius < MinimumRadius) {
            Entity.Despawn();
            return;
        }

        Entity.Flags.AreaEffectCloudRadius = radius;
        Entity.Flags.Dirty = true;

        int particles = Math.Clamp((int)MathF.Ceiling(radius * radius), 1, 8);
        for (int i = 0; i < particles; i++) {
            float angle = Random.Shared.NextSingle() * MathF.Tau;
            float distance = MathF.Sqrt(Random.Shared.NextSingle()) * radius;
            Vec3 position = new() {
                X = Entity.Position.X + MathF.Cos(angle) * distance,
                Y = Entity.Position.Y + 0.1f,
                Z = Entity.Position.Z + MathF.Sin(angle) * distance
            };
            dimension.Broadcast(new LevelEventPacket {
                EventId = (int)LevelEvent.ParticleMobSpell, Position = position, Data = color
            }, Entity);
        }
    }
}
