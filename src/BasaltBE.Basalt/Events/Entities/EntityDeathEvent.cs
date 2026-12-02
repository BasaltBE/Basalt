using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;

namespace BasaltBE.Basalt.Events.Entities;

public sealed class EntityDeathEvent : Event {
    public readonly Entity Entity;
    public readonly Entity? Killer;
    public readonly EntityDamageCause Cause;

    public string? Message;
    public bool LocalizeMessage;
    public string[] MessageParameters = [];

    public EntityDeathEvent(Entity entity, Entity? killer, EntityDamageCause cause) {
        Entity = entity;
        Killer = killer;
        Cause = cause;
        if (entity is not Player player) return;

        Entity? source = ReferenceEquals(killer, player) ? null : killer;
        string? attacker = null;
        if (source is Player attackerPlayer) {
            attacker = attackerPlayer.Username;
        } else if (source?.Flags.NameTag is { Length: > 0 } name) {
            attacker = name;
        } else if (source?.Type?.Identifier is { } identifier) {
            attacker = $"%entity.{identifier[(identifier.IndexOf(':') + 1)..]}.name";
        }

        (string key, bool includeAttacker) = cause.ToDeathMessage(attacker is not null, source is Player);
        Message = $"death.attack.{key}";
        LocalizeMessage = true;
        MessageParameters = includeAttacker && attacker is not null ? [player.Username, attacker] : [player.Username];
    }
}
