using BasaltBE.Protocol.Enums;

namespace BasaltBE.Protocol.Types;

public abstract class AttributeValueSource : DataType {
    internal abstract AttributeValueSourceKind Selector { get; }
}
