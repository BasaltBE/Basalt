namespace BasaltBE.Basalt.Entities.AI;

internal struct EntityGoalState {
    public ulong NextDecisionTick;
    public ulong NextTargetScanTick;
    public ulong TargetEvaluatedStamp;
    public ulong? TargetLostSightTick;
    public ulong? TargetInvalidTick;
    public Entity? Target;
    public uint RandomState;
    public float DestinationX;
    public float DestinationY;
    public float DestinationZ;
    public float Speed;
    public byte JumpTicks;
    public byte JumpCooldown;
    public bool JumpRequested;
    public bool DirectPath;
    public float DirectPathX;
    public float DirectPathZ;
    public bool Running;
    public (int X, int Y, int Z)[]? Path;
    public int PathIndex;
    public int PathLength;
    public ulong PathTick;
}
