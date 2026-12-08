using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI;

internal abstract class EntityGoal(int priority, int order) {
    public readonly int Priority = priority;
    public readonly int Order = order;
    public abstract EntityGoalControl Controls { get; }
    public virtual bool Instant => false;
    public abstract bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick);
    public virtual bool CanContinue(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) => true;
    public virtual void Start(Entity entity, ref EntityGoalState state, ulong tick) { }
    public virtual void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) { }
    public virtual void Stop(Entity entity, ref EntityGoalState state, ulong tick) { }
}
