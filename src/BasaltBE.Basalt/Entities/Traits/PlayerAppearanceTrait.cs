using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

public abstract class PlayerAppearanceTrait(Entity entity) : EntityTrait(entity) {
    internal readonly Uuid ProfileId = new() {
        MostSignificantBits = (ulong)Random.Shared.NextInt64(),
        LeastSignificantBits = (ulong)Random.Shared.NextInt64()
    };

    public abstract ReadOnlyMemory<byte> SkinBytes { get; }
}
