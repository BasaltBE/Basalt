namespace BasaltBE.Protocol.Enums;

public static class GameTypeExtensions {
    extension(GameType) {
        public static GameType FromString(string value) => value.ToLowerInvariant() switch {
            "s" or "survival" => GameType.Survival,
            "c" or "creative" => GameType.Creative,
            "a" or "adventure" => GameType.Adventure,
            "sp" or "spectator" => GameType.Spectator,
            _ => GameType.Undefined
        };
    }
}
