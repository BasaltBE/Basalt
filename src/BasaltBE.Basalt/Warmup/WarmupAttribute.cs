namespace BasaltBE.Basalt.Warmup;

[AttributeUsage(
    AttributeTargets.Class |
    AttributeTargets.Struct |
    AttributeTargets.Method |
    AttributeTargets.Constructor,
    Inherited = false
)]
public sealed class WarmupAttribute : Attribute {
    public bool Invoke { get; init; }
    public bool RunStaticConstructor { get; init; }
}
