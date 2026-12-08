using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class WeatherCommand : Command {
    public WeatherCommand() : base("weather", "Sets the weather.", "basalt.command.weather") {
        AddOverload(new CommandParameter("weather", new CustomEnum("Weather", ["clear", "rain", "thunder"])));
    }

    public override CommandResult Execute(CommandContext context) {
        Dimension? dimension = context.Player?.Dimension ?? context.Server.GetWorld().Dimensions.Values
            .FirstOrDefault(candidate => candidate.Type == DimensionType.Overworld);
        if (dimension?.Type != DimensionType.Overworld) return new(false, "Weather requires an Overworld dimension.");

        string weather = context.Get<string>("weather");
        dimension.SetWeather(weather != "clear", weather == "thunder");
        return new(true, $"Set the weather to {weather}.");
    }
}
