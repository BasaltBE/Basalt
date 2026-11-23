namespace BasaltBE.Protocol.Enums;

public enum UnlockedRecipesPacketType : uint {
    Empty = 0,
    InitiallyUnlockedRecipes = 1,
    NewlyUnlockedRecipes = 2,
    RemoveUnlockedRecipes = 3,
    RemoveAllUnlockedRecipes = 4
}
