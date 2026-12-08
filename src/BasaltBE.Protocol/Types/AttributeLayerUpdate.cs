using BasaltBE.Protocol.Enums;

namespace BasaltBE.Protocol.Types;

public abstract class AttributeLayerUpdate : DataType {
    internal abstract AttributeLayerUpdateKind Selector { get; }
}
