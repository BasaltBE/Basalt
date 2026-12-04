using BasaltBE.Basalt.Items;

namespace BasaltBE.Basalt.Entities.Types;

public sealed class ProjectileLaunchOptions {
    public float Damage = 2;
    public int Knockback;
    public int FireTicks;
    public bool Critical;
    public int Piercing;
    public bool Pickup = true;
    internal uint? PotionMetadata;
    internal uint ArrowMetadata;
    internal ItemStack? Trident;
}
