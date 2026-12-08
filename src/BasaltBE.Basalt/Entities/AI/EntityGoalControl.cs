namespace BasaltBE.Basalt.Entities.AI;

[Flags]
internal enum EntityGoalControl : byte {
    None = 0,
    Move = 1,
    Look = 2,
    Jump = 4
}
