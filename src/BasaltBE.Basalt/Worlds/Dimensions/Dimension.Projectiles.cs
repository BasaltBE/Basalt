using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions;

public sealed partial class Dimension {
    public Entity LaunchProjectile(
        string identifier,
        Entity owner,
        Vec3 position,
        Vec3 velocity,
        ProjectileLaunchOptions? options = null
    ) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(velocity);

        if (owner.Dead || !ReferenceEquals(owner.SpawnedDimension, this))
            throw new ArgumentException("The owner must be alive in the target dimension.", nameof(owner));
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            throw new ArgumentOutOfRangeException(nameof(position));
        if (!float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y) || !float.IsFinite(velocity.Z))
            throw new ArgumentOutOfRangeException(nameof(velocity));
        if (velocity.X == 0 && velocity.Y == 0 && velocity.Z == 0)
            throw new ArgumentException("Velocity must not be zero.", nameof(velocity));

        ProjectileLaunchOptions launch = options ?? new ProjectileLaunchOptions();
        if (!float.IsFinite(launch.Damage) || launch.Damage < 0 || launch.Damage > 1000)
            throw new ArgumentOutOfRangeException(nameof(options), "Damage must be between 0 and 1000.");
        if (launch.Knockback < 0 || launch.Knockback > 32)
            throw new ArgumentOutOfRangeException(nameof(options), "Knockback must be between 0 and 32.");
        if (launch.FireTicks < 0 || launch.FireTicks > short.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(options), "Fire ticks must be between 0 and 32767.");

        if (launch.Piercing < 0 || launch.Piercing > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(options), "Piercing must be between 0 and 255.");

        Entity projectile = new(identifier) { Persistent = launch.Trident is null || launch.Pickup };
        if (projectile.GetTrait<ProjectileTrait>() is not { } trait)
            throw new ArgumentException($"Entity type '{identifier}' is not a projectile.", nameof(identifier));

        projectile.Position.X = position.X;
        projectile.Position.Y = position.Y;
        projectile.Position.Z = position.Z;
        trait.Launch(owner, velocity, launch.Damage, launch.Knockback, launch.FireTicks, launch.Critical);
        trait.Pickup = launch.Pickup;
        trait.Piercing = launch.Piercing;
        if (launch.PotionMetadata is uint metadata) trait.SetPotion(metadata);
        if (launch.ArrowMetadata != 0) trait.SetArrowMetadata(launch.ArrowMetadata);
        if (launch.Trident is { } trident) trait.SetTrident(trident, owner);
        projectile.Spawn(this);
        return projectile;
    }
}
