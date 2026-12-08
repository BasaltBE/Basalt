using BasaltBE.Protocol.Enums;

namespace BasaltBE.Protocol.Types;

public abstract class AttributeValue : DataType {
    internal abstract AttributeValueKind Selector { get; }
}
