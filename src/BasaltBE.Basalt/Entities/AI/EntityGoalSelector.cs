using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI;

internal sealed class EntityGoalSelector {
    private const ulong EvaluationInterval = 4;
    private readonly EntityGoal[] goals;
    private readonly EntityGoalState[] states;
    private ulong nextEvaluationTick;

    public EntityGoalSelector(EntityGoal[] goals, ulong runtimeId) {
        this.goals = goals;
        states = new EntityGoalState[goals.Length];
        nextEvaluationTick = runtimeId % EvaluationInterval;
        for (int index = 0; index < states.Length; index++) {
            states[index].RandomState = RandomSeed(runtimeId, index);
            states[index].NextDecisionTick = nextEvaluationTick;
        }
    }

    public void Tick(Entity entity, Dimension dimension, ulong tick, EntityMovementTrait movement) {
        using ProfilerZone profile = Profiler.Zone("EntityAI.Tick");
        for (int index = 0; index < goals.Length; index++) {
            ref EntityGoalState state = ref states[index];
            if (state.JumpTicks > 0) state.JumpTicks--;
            if (state.JumpCooldown > 0) state.JumpCooldown--;
            if (!state.Running) continue;

            EntityGoal goal = goals[index];
            if (goal.CanContinue(entity, dimension, movement, ref state, tick)) {
                goal.Tick(entity, movement, ref state, tick);
                continue;
            }

            Stop(goal, entity, ref state, tick, movement);
        }

        if (tick < nextEvaluationTick) return;

        for (int index = 0; index < goals.Length; index++) {
            EntityGoal goal = goals[index];
            ref EntityGoalState state = ref states[index];
            if (state.Running || !CanClaim(goal)) continue;
            if (!goal.CanStart(entity, dimension, movement, ref state, tick)) continue;

            if (goal.Controls != 0) StopConflicts(goal, entity, tick, movement);
            goal.Start(entity, ref state, tick);
            if (goal.Instant) continue;
            state.Running = true;
        }

        nextEvaluationTick = tick + EvaluationInterval;
    }

    public void Stop(Entity entity, ulong tick, EntityMovementTrait? movement) {
        for (int index = 0; index < goals.Length; index++) {
            ref EntityGoalState state = ref states[index];
            if (state.Running) Stop(goals[index], entity, ref state, tick, movement);
        }
    }

    public void Reset(Entity entity, ulong runtimeId, ulong tick, EntityMovementTrait? movement) {
        Stop(entity, tick, movement);
        nextEvaluationTick = tick + runtimeId % EvaluationInterval;
        for (int index = 0; index < states.Length; index++) {
            states[index] = new EntityGoalState {
                NextDecisionTick = nextEvaluationTick,
                RandomState = RandomSeed(runtimeId, index)
            };
        }

        if (movement is not null) {
            movement.AiMotionX = 0;
            movement.AiMotionZ = 0;
            movement.AiJump = false;
        }
    }

    bool CanClaim(EntityGoal candidate) {
        if (candidate.Controls == 0) return true;

        for (int index = 0; index < goals.Length; index++) {
            if (!states[index].Running) continue;
            EntityGoal active = goals[index];
            if ((active.Controls & candidate.Controls) != 0 &&
                active.Priority <= candidate.Priority)
                return false;
        }

        return true;
    }

    void StopConflicts(EntityGoal candidate, Entity entity, ulong tick, EntityMovementTrait movement) {
        for (int index = 0; index < goals.Length; index++) {
            ref EntityGoalState state = ref states[index];
            if (!state.Running ||
                (goals[index].Controls & candidate.Controls) == 0 ||
                goals[index].Priority <= candidate.Priority)
                continue;

            Stop(goals[index], entity, ref state, tick, movement);
        }
    }

    static void Stop(EntityGoal goal, Entity entity, ref EntityGoalState state, ulong tick, EntityMovementTrait? movement) {
        goal.Stop(entity, ref state, tick);
        if ((goal.Controls & EntityGoalControl.Move) != 0 && movement is not null) {
            movement.AiMotionX = 0;
            movement.AiMotionZ = 0;
        }
        if ((goal.Controls & EntityGoalControl.Jump) != 0) {
            if (movement is not null) movement.AiJump = false;
            state.JumpTicks = 0;
            state.JumpRequested = false;
        }
        state.Running = false;
    }

    static uint RandomSeed(ulong runtimeId, int index) {
        uint seed = unchecked((uint)(runtimeId + (ulong)(index + 1) * 0x9E3779B9));
        return seed == 0 ? 0xA341316C : seed;
    }
}
