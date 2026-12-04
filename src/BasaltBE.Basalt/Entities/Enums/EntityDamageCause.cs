namespace BasaltBE.Basalt.Entities.Enums;

public enum EntityDamageCause {
    Entity,
    Fire,
    Lava,
    Drowning,
    Suffocation,
    Void,
    Fall,
    Starvation,
    Unknown,
    Explosion,
    FireTick,
    Projectile,
    Thorns,
    Magma,
    Poison,
    Wither,
    Magic,
    Freezing,
    Lightning
}

internal static class EntityDamageCauseExtensions {
    internal static (string Key, bool IncludeAttacker) ToDeathMessage(
        this EntityDamageCause cause, bool hasAttacker, bool playerAttacker
    ) => cause switch {
        EntityDamageCause.Entity when hasAttacker => (playerAttacker ? "player" : "mob", hasAttacker),
        EntityDamageCause.Projectile when hasAttacker => ("arrow", hasAttacker),
        EntityDamageCause.Thorns when hasAttacker => ("thorns", hasAttacker),
        EntityDamageCause.Explosion => (!hasAttacker ? "explosion" : "explosion.player", hasAttacker),
        EntityDamageCause.Fire => (!hasAttacker ? "inFire" : "inFire.player", hasAttacker),
        EntityDamageCause.FireTick => (!hasAttacker ? "onFire" : "onFire.player", hasAttacker),
        EntityDamageCause.Lava => (!hasAttacker ? "lava" : "lava.player", hasAttacker),
        EntityDamageCause.Drowning => (!hasAttacker ? "drown" : "drown.player", hasAttacker),
        EntityDamageCause.Magma => (!hasAttacker ? "magma" : "magma.player", hasAttacker),
        EntityDamageCause.Suffocation => ("inWall", false),
        EntityDamageCause.Void => ("outOfWorld", false),
        EntityDamageCause.Fall => ("fall", false),
        EntityDamageCause.Starvation => ("starve", false),
        EntityDamageCause.Wither => ("wither", false),
        EntityDamageCause.Magic => ("magic", false),
        EntityDamageCause.Freezing => ("freeze", false),
        EntityDamageCause.Lightning => ("lightningBolt", false),
        _ => ("generic", false)
    };
}
