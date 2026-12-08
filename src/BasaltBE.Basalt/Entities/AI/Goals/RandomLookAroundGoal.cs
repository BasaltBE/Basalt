using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class RandomLookAroundGoal(int priority, int order)
    : EntityGoal(priority, order) {
    private const int DecisionInterval = 40;

    public override EntityGoalControl Controls => EntityGoalControl.Look;
    public override bool Instant => true;

    public override bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) =>
        tick >= state.NextDecisionTick;

    public override void Start(Entity entity, ref EntityGoalState state, ulong tick) {
        entity.Rotation.Y = NextRandom(ref state) * 360f;
        entity.HeadRotation = entity.Rotation.Y;
        state.NextDecisionTick = tick + DecisionInterval + (ulong)(NextRandom(ref state) * DecisionInterval);
    }

    static float NextRandom(ref EntityGoalState state) {
        uint value = state.RandomState;
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        state.RandomState = value;
        return (value >> 8) * (1f / 16777216f);
    }
}
