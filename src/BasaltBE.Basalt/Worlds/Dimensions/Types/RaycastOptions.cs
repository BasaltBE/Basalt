using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public sealed class RaycastOptions {
    public bool Blocks = true;
    public bool Entities = true;
    public int BlockLayer;
    public Entity? IgnoredEntity;
    public Predicate<Entity>? EntityFilter;
}
