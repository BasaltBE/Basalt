using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class EffectCommand : Command {
    public EffectCommand() : base("effect", "Applies or clears effects.", "basalt.command.effect") {
        AddOverload(
            new("target", new TargetEnum()),
            new("effect", new EffectEnum()),
            new("seconds", new IntEnum(1, int.MaxValue / 20), optional: true),
            new("amplifier", new IntEnum(0, 31), optional: true),
            new("hideParticles", new BoolEnum(), optional: true)
        );
        AddOverload(new CommandParameter("target", new TargetEnum()), new CommandParameter("clear", new CustomEnum("ClearEffect", ["clear"])));
    }

    public override CommandResult Execute(CommandContext context) {
        Entity[] targets = context.Get<Entity[]>("target");
        string name = context.Get("effect", "clear");
        bool clear = name == "clear";
        Effect? effect = clear ? null : EffectPalette.Find(name.Contains(':') ? name : $"minecraft:{name}");
        if (!clear && effect is null) return new(false, $"Unknown effect {name}.");

        int duration = context.Get("seconds", 30) * 20;
        int amplifier = context.Get("amplifier", 0);
        bool showParticles = !context.Get("hideParticles", false);
        int affected = 0;
        foreach (Entity target in targets) {
            if (target.Dead || target.GetTrait<EntityEffectTrait>() is not { } effects) continue;

            bool changed = effect is null ? effects.Clear() > 0 : effects.Apply(effect, duration, amplifier, showParticles);
            if (changed) affected++;
        }

        if (affected == 0) return new(false, "No selected entities changed effects.");
        return new(true, clear ? $"Cleared effects on {affected} entities." : $"Applied {name} to {affected} entities.");
    }
}
