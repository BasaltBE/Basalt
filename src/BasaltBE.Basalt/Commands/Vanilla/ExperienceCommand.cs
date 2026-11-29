using System.Text;
using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class ExperienceCommand : Command {
    public ExperienceCommand() : base(
        "experience",
        "Adds or removes player experience, and can set or query experience.",
        "basalt.command.xp",
        ["xp"]
    ) {
        CustomEnum actions = new("ExperienceAction", ["add", "set", "query"]);
        CustomEnum units = new("ExperienceUnit", ["points", "levels"]);
        AddOverload(
            new("action", actions),
            new("target", new TargetEnum(playersOnly: true)),
            new("amount", new IntEnum()),
            new("unit", units, optional: true)
        );
        AddOverload(
            new("action", actions),
            new("target", new TargetEnum(playersOnly: true)),
            new("unit", units)
        );
    }

    public override CommandResult Execute(CommandContext context) {
        string action = context.Get<string>("action").ToLowerInvariant();
        Entity[] targets = context.Get<Entity[]>("target");
        bool hasAmount = Array.Exists(context.Parameters, static parameter => parameter.Name == "amount");
        int amount = context.Get("amount", 0);
        string unit = context.Get("unit", action == "query" ? string.Empty : "points").ToLowerInvariant();

        if (targets.Length == 0) return new(false, "§cNo players matched the target.§r");
        if (targets.Length > 128) return new(false, "§cSelect no more than 128 players.§r");

        if (action is not ("add" or "set" or "query")) return new(false, "§cUse add, set, or query.§r");

        if (unit is not ("points" or "levels")) return new(false, "§cUse points or levels.§r");

        if ((action == "query") == hasAmount) return new(false, "§cQuery requires a unit. Add and set require an amount.§r");

        if (action == "set" && amount < 0) return new(false, "§cExperience cannot be set below zero.§r");

        if (action == "set" && unit == "levels" && amount > PlayerExperienceTrait.MaximumLevel)
            return new(false, $"§cPlayer levels cannot exceed {PlayerExperienceTrait.MaximumLevel}.§r");

        List<string> changed = [];
        StringBuilder query = new();
        foreach (Entity entity in targets) {
            if (entity is not Player { Spawned: true, Disposed: false } player ||
                player.GetTrait<PlayerExperienceTrait>() is not { } experience)
                continue;

            using Lock.Scope tickSync = player.TickSync.EnterScope();
            using Lock.Scope sync = player.Sync.EnterScope();

            if (action == "query") {
                if (query.Length > 0) query.Append('\n');
                query.Append(FormattableString.Invariant(
                    $"§a{player.Username} §7has §a{(unit == "levels" ? experience.Level : experience.Points)} §7{unit}.§r"
                ));

            changed.Add(player.Username);
                continue;
            }

            if (unit == "levels") {
                if (action == "add" && (long)experience.Level + amount > PlayerExperienceTrait.MaximumLevel) continue;
                if (action == "add") experience.AddLevels(amount);
                else experience.SetLevels(amount);
            } else if (action == "add")
                experience.AddPoints(amount);
            else if (!experience.SetPoints(amount)) continue;

            changed.Add(player.Username);
        }

        if (changed.Count == 0)
            return new(false, action == "set" && unit == "points"
                ? "§cThe points value must be less than the points needed for the next level.§r"
                : "§cNo selected players are online and spawned.§r");

        if (action == "query") return new(true, query.ToString());

        string names = string.Join("§7, §a", changed);
        string result = action switch {
            "set" when unit == "levels" => FormattableString.Invariant($"§7Set §a{amount} §7levels for §a{names}§7.§r"),
            "set" => FormattableString.Invariant($"§7Set experience to §a{amount} §7points for §a{names}§7.§r"),
            "add" when unit == "levels" && amount < 0 => FormattableString.Invariant($"§7Taken §a{-(long)amount} §7levels from §a{names}§7.§r"),
            "add" when unit == "levels" => FormattableString.Invariant($"§7Gave §a{amount} §7levels to §a{names}§7.§r"),
            "add" when amount < 0 => FormattableString.Invariant($"§7Removed §a{-(long)amount} §7experience from §a{names}§7.§r"),
            _ => FormattableString.Invariant($"§7Gave §a{amount} §7experience to §a{names}§7.§r")
        };
        return new(true, result);
    }
}
