namespace BasaltBE.Basalt.Events.Players;

public enum PlayerItemUseAction : byte {
    Use,
    UseOnBlock,
    UseOnEntity,
    Attack,
    BreakBlock,
    Release
}
