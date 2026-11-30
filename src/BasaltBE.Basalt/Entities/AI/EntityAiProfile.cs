using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Entities.Types.Components;

namespace BasaltBE.Basalt.Entities.AI;

internal sealed class EntityAiProfile {
    private const int DefaultLookPriority = 9;
    private const int DefaultStrollPriority = 6;
    private const int DefaultStrollInterval = 120;
    private const int DefaultStrollDistance = 10;
    private const double DefaultStrollSpeed = 1;
    private const int MaximumInterval = 1200;
    private const int MaximumStrollDistance = 16;
    private const double MaximumSpeedMultiplier = 4;

    public readonly EntityGoal[] Goals;

    private EntityAiProfile(EntityGoal[] goals) => Goals = goals;

    public static bool Supports(EntityType type) {
        if (!type.Components.Contains("minecraft:navigation.walk") ||
            !type.Components.Contains("minecraft:movement.basic") &&
            !type.Components.Contains("minecraft:movement.generic") ||
            type.Components.Contains("minecraft:can_fly") ||
            type.Components.Contains("minecraft:movement.fly") ||
            type.Components.Contains("minecraft:movement.amphibious"))
            return false;

        EntityComponentPayloads components = type.PropertiesPayload?.Components ?? new();
        return components.MovementBasic is not null || components.MovementGeneric is not null;
    }

    public static EntityAiProfile? Prepare(EntityType type) {
        if (!Supports(type)) return null;

        EntityComponentPayloads components = type.PropertiesPayload?.Components ?? new();

        List<EntityGoal> goals = [];
        int order = 0;
        if (components.NearestAttackableTarget is { } target) {
            EntityTypeFilter[]? targets = target.EntityTypes;
            double? damageValue = components.Attack?.Damage?.Value ?? components.Attack?.Damage?.Range?.RangeMax;
            float damage = damageValue is double amount && double.IsFinite(amount) && amount > 0
                ? (float)Math.Min(amount, 2048)
                : 0;
            float range = target.WithinRadius is double configuredRange && double.IsFinite(configuredRange) && configuredRange > 0
                ? (float)Math.Min(configuredRange, 64)
                : 12;
            float targetHeight = target.TargetSearchHeight is double configuredHeight && double.IsFinite(configuredHeight) && configuredHeight > 0
                ? (float)Math.Min(configuredHeight, 256)
                : float.MaxValue;
            double? attackIntervalValue = target.AttackInterval?.Value ?? target.AttackInterval?.Range?.RangeMax;
            ulong attackInterval = attackIntervalValue is double configuredInterval && double.IsFinite(configuredInterval) && configuredInterval > 0
                ? (ulong)Math.Clamp(configuredInterval, 1, 1200)
                : 20;
            ulong mustSeeForgetDuration = ValidDuration(target.MustSeeForgetDuration);
            ulong persistDuration = ValidDuration(target.PersistTime);
            goals.Add(new ChasePlayerGoal(
                ValidPriority(target.Priority, 2), order++, targets, damage,
                detectionRange: range,
                mustSee: target.MustSee == true,
                mustSeeForgetDuration: mustSeeForgetDuration,
                persistDuration: persistDuration,
                targetSearchHeight: targetHeight,
                attackInterval: attackInterval,
                scanInterval: (ulong)Math.Clamp(target.ScanInterval ?? 10, 1, 1200),
                reselectTargets: target.ReselectTargets != false
            ));
        }
        if (components.AvoidMobType is { } avoid) {
            float range = type.Identifier == "minecraft:villager_v2"
                ? 16
                : avoid.MaxDistance is double configuredRange && double.IsFinite(configuredRange) && configuredRange > 0
                    ? (float)Math.Min(configuredRange, 64)
                    : 8;
            float fleeDistance = avoid.MaxFlee is double configuredFlee && double.IsFinite(configuredFlee) && configuredFlee > 0
                ? (float)Math.Min(configuredFlee, 32)
                : 8;
            float fleeSpeed = avoid.EntityTypes is { Length: > 0 } entityTypes
                ? (float)(entityTypes[0].SprintSpeedMultiplier ?? entityTypes[0].WalkSpeedMultiplier ?? 1.5)
                : 1.5f;
            goals.Add(new ChasePlayerGoal(
                ValidPriority(avoid.Priority, 3), order++, avoid.EntityTypes, 0,
                detectionRange: range, speedMultiplier: fleeSpeed, flee: true, fleeDistance: fleeDistance,
                mustSee: type.Identifier == "minecraft:villager_v2"
            ));
        }
        if (components.Tempt is { Items.Length: > 0 } tempt) {
            float speed = ValidSpeed(tempt.SpeedMultiplier, DefaultStrollSpeed);
            float range = tempt.WithinRadius is double radius && double.IsFinite(radius) && radius > 0
                ? (float)Math.Min(radius, 64)
                : 10;
            string[] items = new string[tempt.Items.Length];
            for (int index = 0; index < items.Length; index++) {
                string item = tempt.Items[index];
                items[index] = item switch {
                    "carrotOnAStick" => "minecraft:carrot_on_a_stick",
                    _ when item.Contains(':') => item,
                    _ => $"minecraft:{item}"
                };
            }
            goals.Add(new ChasePlayerGoal(
                ValidPriority(tempt.Priority, 4),
                order++,
                null,
                0,
                items,
                range,
                speed
            ));
        }
        if (components.Panic is { } panic) {
            float speed = ValidSpeed(panic.SpeedMultiplier, 1.25);
            string[]? damageSources = panic.DamageSources;
            if (type.Identifier is "minecraft:chicken" or "minecraft:pig" or "minecraft:cow" or "minecraft:sheep" &&
                damageSources is { Length: > 0 } &&
                !damageSources.AsSpan().Contains("entity_attack") && !damageSources.AsSpan().Contains("all"))
                damageSources = [.. damageSources, "entity_attack"];

            goals.Add(new PanicGoal(ValidPriority(panic.Priority, 1), order++, speed, damageSources, panic.PreferWater == true));
        }
        if (components.RandomLookAround is { } look)
            goals.Add(new RandomLookAroundGoal(ValidPriority(look.Priority, DefaultLookPriority), order++));

        if (components.LookAtPlayer is { } lookAt) {
            float distance = lookAt.LookDistance is double configured && double.IsFinite(configured) && configured > 0
                ? (float)Math.Min(configured, 64)
                : 8;
            float viewAngle = lookAt.AngleOfViewHorizontal is double angle && double.IsFinite(angle)
                ? (float)Math.Clamp(angle, 0, 360)
                : 360;
            float probability = lookAt.Probability is double chance && double.IsFinite(chance)
                ? (float)Math.Clamp(chance, 0, 1)
                : 1;
            double minimum = lookAt.LookTime?.Min ?? 1;
            double maximum = lookAt.LookTime?.Max ?? minimum;
            int minimumDuration = double.IsFinite(minimum) ? (int)Math.Clamp(minimum * 20, 1, 1200) : 20;
            int maximumDuration = double.IsFinite(maximum) ? (int)Math.Clamp(maximum * 20, minimumDuration, 1200) : minimumDuration;
            goals.Add(new LookAtPlayerGoal(
                ValidPriority(lookAt.Priority, 7), order++, distance, viewAngle, probability, minimumDuration, maximumDuration
            ));
        }

        {
            EntityRandomStrollBehaviorComponent stroll = components.RandomStroll ?? new();
            int interval = ValidInterval(stroll.Interval, DefaultStrollInterval);
            int distance = ValidDistance(stroll.XzDistance, DefaultStrollDistance);
            int yDistance = ValidYDistance(stroll.YDistance);
            float speed = ValidSpeed(stroll.SpeedMultiplier, DefaultStrollSpeed);
            goals.Add(new RandomStrollGoal(
                ValidPriority(stroll.Priority, DefaultStrollPriority),
                order,
                interval,
                distance,
                yDistance,
                speed
            ));
        }

        if (goals.Count == 0) return null;
        goals.Sort(static (left, right) => {
            int priority = left.Priority.CompareTo(right.Priority);
            return priority != 0 ? priority : left.Order.CompareTo(right.Order);
        });
        return new EntityAiProfile(goals.ToArray());
    }

    static int ValidPriority(int? value, int fallback) => value is >= 0 and <= 255 ? value.Value : fallback;

    static int ValidInterval(int? value, int fallback) => value is > 0 and <= MaximumInterval ? value.Value : fallback;

    static ulong ValidDuration(double? value) =>
        value is double duration && double.IsFinite(duration) && duration > 0
            ? (ulong)Math.Clamp(duration * 20, 1, MaximumInterval)
            : 0;

    static int ValidDistance(double? value, int fallback) =>
        value is double distance && double.IsFinite(distance) && distance >= 1
            ? (int)Math.Clamp(distance, 1, MaximumStrollDistance)
            : fallback;

    static int ValidYDistance(double? value) =>
        value is double distance && double.IsFinite(distance) && distance >= 0
            ? (int)Math.Clamp(distance, 0, 1)
            : 1;

    static float ValidSpeed(double? value, double fallback) =>
        value is double speed && double.IsFinite(speed) && speed >= 0
            ? (float)Math.Clamp(speed, 0, MaximumSpeedMultiplier)
            : (float)fallback;
}
