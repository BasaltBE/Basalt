using Basalt.Binary;
using BasaltBE.Basalt.Blocks.Traits.Types;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Blocks;

public sealed class CustomBlock {
    private const int MaxCollisionBoxes = 5;
    private const int MaxStateValues = 16;
    private const int MaxPermutations = 65536;
    private const int MolangVersion = 13;
    private const float BlockPixels = 16f;

    internal readonly Dictionary<string, object[]> States = new(StringComparer.Ordinal);
    private readonly int ownerThread = Environment.CurrentManagedThreadId;

    private readonly CompoundTag components = new();
    private readonly BlockPermutation defaults;
    public readonly CustomItem Item;
    public readonly BlockType Type;

    internal CustomBlock(BlockType type, BlockPermutation permutation, CustomItem item) {
        Type = type;
        defaults = permutation;
        Item = item
            .SetPlacedBlock(type.Identifier)
            .SetCreativeCategory(CreativeItemCategory.Construction);

        SetGeometry("minecraft:geometry.full_block");
        SetHardness(type.Hardness);
        SetFriction(type.Friction);
        SetCollisionBox(new BlockCollisionBox(0, 0, 0, 1, 1, 1));
        SetSelectionBox(new BlockCollisionBox(0, 0, 0, 1, 1, 1));
    }

    public CustomBlock SetDisplayName(string name) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Item.SetDisplayName(name);

        CompoundTag component = new CompoundTag()
            .Add("value", new StringTag { Value = name });

        return SetComponent("minecraft:display_name", component);
    }

    public CustomBlock SetHardness(float value) {
        if (!float.IsFinite(value) || value < 0 || value > float.MaxValue / 1.5f) {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        EnsureMutable();
        Type.Hardness = value;

        CompoundTag component = new CompoundTag()
            .Add("value", new FloatTag { Value = value * 1.5f });

        return SetComponent("minecraft:destructible_by_mining", component);
    }

    public CustomBlock SetBlastResistance(float value) {
        if (!float.IsFinite(value) || value < 0) {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        EnsureMutable();
        Type.BlastResistance = value;
        return this;
    }

    public CustomBlock SetFriction(float value) {
        if (!float.IsFinite(value) || value < 0 || value > 1) {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        EnsureMutable();
        Type.Friction = value;

        CompoundTag component = new CompoundTag()
            .Add("value", new FloatTag { Value = value });

        return SetComponent("minecraft:friction", component);
    }

    public CustomBlock SetLightEmission(int value) {
        if (value is < 0 or > 15) {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        EnsureMutable();
        Type.Brightness = value;

        CompoundTag component = new CompoundTag()
            .Add("emission", new ByteTag { Value = (byte)value });

        return SetComponent("minecraft:light_emission", component);
    }

    public CustomBlock SetLightDampening(int value) {
        if (value is < 0 or > 15) {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        EnsureMutable();
        Type.Opacity = value / 15f;

        CompoundTag component = new CompoundTag()
            .Add("lightLevel", new ByteTag { Value = (byte)value });

        return SetComponent("minecraft:light_dampening", component);
    }

    public CustomBlock SetGeometry(string identifier) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

        CompoundTag component = new CompoundTag()
            .Add("identifier", new StringTag { Value = identifier })
            .Add("bone_visibility", new CompoundTag())
            .Add("culling", new StringTag { Value = string.Empty })
            .Add("culling_layer", new StringTag { Value = "minecraft:culling_layer.undefined" })
            .Add("culling_shape", new StringTag { Value = string.Empty })
            .Add("ignoreGeometryForIsSolid", new ByteTag())
            .Add("isV1Fullblock", new ByteTag())
            .Add("needsLegacyTopRotation", new ByteTag())
            .Add("useBlockTypeLightAbsorption", new ByteTag())
            .Add("uv_lock", new ByteTag());

        return SetComponent("minecraft:geometry", component);
    }

    public CustomBlock SetMaterial(string texture, string renderMethod = "opaque", string face = "*") {
        ArgumentException.ThrowIfNullOrWhiteSpace(texture);
        ArgumentException.ThrowIfNullOrWhiteSpace(face);
        if (renderMethod is not ("opaque" or "alpha_test" or "blend" or "double_sided")) {
            throw new ArgumentException("Use a supported block render method.", nameof(renderMethod));
        }

        EnsureMutable();

        CompoundTag materialInstances = GetOrCreateMaterialInstances();
        CompoundTag materials = GetOrCreateChildCompound(materialInstances, "materials");

        CompoundTag material = new CompoundTag()
            .Add("texture", new StringTag { Value = texture })
            .Add("render_method", new StringTag { Value = renderMethod })
            .Add("ambient_occlusion", new FloatTag { Value = 1 })
            .Add("packed_bools", new ByteTag { Value = 1 })
            .Add("tint_method", new StringTag { Value = "none" });

        materials.Add(face, material);
        components.Add("minecraft:material_instances", materialInstances);
        return this;
    }

    public CustomBlock SetCollisionBox(params BlockCollisionBox[] boxes) {
        ArgumentNullException.ThrowIfNull(boxes);
        if (boxes.Length > MaxCollisionBoxes) {
            throw new ArgumentException("Use at most five collision boxes.", nameof(boxes));
        }

        foreach (BlockCollisionBox box in boxes) {
            ValidateBox(box);
        }

        EnsureMutable();

        Type.CollisionBoxes = (BlockCollisionBox[])boxes.Clone();
        Type.Solid = boxes.Length > 0;

        ListTag entries = new() { ElementType = TagType.Compound };
        foreach (BlockCollisionBox box in boxes) {
            entries.Value.Add(CreateCollisionBoxTag(box));
        }

        CompoundTag component = new CompoundTag()
            .Add("enabled", CreateBoolTag(boxes.Length > 0))
            .Add("boxes", entries);

        return SetComponent("minecraft:collision_box", component);
    }

    public CustomBlock SetSelectionBox(BlockCollisionBox box) {
        ValidateBox(box);
        EnsureMutable();

        Type.SelectionBox = box;

        ListTag origin = CreateFloatList(
            box.MinX * BlockPixels - 8f,
            box.MinY * BlockPixels,
            box.MinZ * BlockPixels - 8f
        );
        ListTag size = CreateFloatList(
            (box.MaxX - box.MinX) * BlockPixels,
            (box.MaxY - box.MinY) * BlockPixels,
            (box.MaxZ - box.MinZ) * BlockPixels
        );

        CompoundTag component = new CompoundTag()
            .Add("enabled", CreateBoolTag(true))
            .Add("origin", origin)
            .Add("size", size);

        return SetComponent("minecraft:selection_box", component);
    }

    public CustomBlock SetTags(params string[] tags) {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Any(string.IsNullOrWhiteSpace)) {
            throw new ArgumentException("Use non-empty block tags.", nameof(tags));
        }

        EnsureMutable();

        string[] uniqueTags = tags.Distinct(StringComparer.Ordinal).ToArray();
        Type.Tags = uniqueTags;
        Type.ToolTypes = ResolveToolTypes(uniqueTags);
        return this;
    }

    public CustomBlock AddTrait<TTrait>() where TTrait : BlockTrait, new() {
        EnsureMutable();
        BlockPalette.RegisterCustomTrait<TTrait>(Type.Identifier);
        return this;
    }

    public CustomBlock AddState(string identifier, params bool[] values) {
        return AddState(identifier, values.Cast<object>().ToArray());
    }

    public CustomBlock AddState(string identifier, params int[] values) {
        return AddState(identifier, values.Cast<object>().ToArray());
    }

    public CustomBlock AddState(string identifier, params string[] values) {
        return AddState(identifier, values.Cast<object>().ToArray());
    }

    private CustomBlock AddState(string identifier, object[] values) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        if (!IsValidStateIdentifier(identifier) || !AreValidStateValues(values)) {
            throw new ArgumentException("Use a state name and 1 to 16 non-empty values.", nameof(values));
        }

        EnsureMutable();

        if (States.ContainsKey(identifier)) {
            throw new InvalidOperationException($"State '{identifier}' is already defined.");
        }

        object[] uniqueValues = values.Distinct().ToArray();
        int permutationCount = CalculatePermutationCount(uniqueValues.Length);
        if (permutationCount > MaxPermutations) {
            throw new ArgumentException($"A block can have at most {MaxPermutations} permutations.", nameof(values));
        }

        States.Add(identifier, uniqueValues);
        Type.States = States.Keys.ToArray();
        return this;
    }

    public CustomBlock SetComponent(string identifier, CompoundTag data) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        ArgumentNullException.ThrowIfNull(data);

        EnsureMutable();
        components.Add(identifier, CloneTag(data));
        return this;
    }

    internal BlockPermutation[] Prepare(int blockId, out ServerBlockProperty property) {
        if (!HasMaterial()) {
            throw new InvalidOperationException($"Custom block '{Type.Identifier}' requires a material.");
        }

        List<BlockState> states = BuildStatePermutations(out ListTag properties);
        BlockPermutation[] permutations = CreatePermutations(states);
        CompoundTag definition = BuildBlockDefinition(blockId, properties);

        property = new ServerBlockProperty {
            BlockName = Type.Identifier,
            BlockDefinition = definition
        };
        return permutations;
    }

    private bool HasMaterial() {
        CompoundTag? materialInstances = components.Get<CompoundTag>("minecraft:material_instances");
        CompoundTag? materials = materialInstances?.Get<CompoundTag>("materials");
        return materials is not null && materials.Tags.Count > 0;
    }

    private CompoundTag GetOrCreateMaterialInstances() {
        if (components.Get<CompoundTag>("minecraft:material_instances") is { } existing) {
            return existing;
        }

        return new CompoundTag()
            .Add("mappings", new CompoundTag())
            .Add("materials", new CompoundTag());
    }

    private static CompoundTag GetOrCreateChildCompound(CompoundTag parent, string name) {
        if (parent.Get<CompoundTag>(name) is { } existing) {
            return existing;
        }

        CompoundTag child = new();
        parent.Add(name, child);
        return child;
    }

    private List<BlockState> BuildStatePermutations(out ListTag properties) {
        List<BlockState> permutations = [new()];
        properties = new ListTag { ElementType = TagType.Compound };

        foreach ((string name, object[] values) in States.OrderBy(entry => entry.Key, StringComparer.Ordinal)) {
            permutations = ExpandStates(permutations, name, values);
            properties.Value.Add(CreateStatePropertyTag(name, values));
        }

        return permutations;
    }

    private static List<BlockState> ExpandStates(List<BlockState> existing, string name, object[] values) {
        List<BlockState> expanded = new(existing.Count * values.Length);

        foreach (BlockState state in existing) {
            foreach (object value in values) {
                BlockState next = new() {
                    Values = new Dictionary<string, object>(state.Values, StringComparer.Ordinal)
                };
                next.Values.Add(name, value);
                expanded.Add(next);
            }
        }

        return expanded;
    }

    private static CompoundTag CreateStatePropertyTag(string name, object[] values) {
        ListTag entries = new();
        foreach (object value in values) {
            entries.Value.Add(CreateStateValueTag(value));
        }

        return new CompoundTag()
            .Add("name", new StringTag { Value = name })
            .Add("enum", entries);
    }

    private static Tag CreateStateValueTag(object value) {
        return value switch {
            bool bit => CreateBoolTag(bit),
            int number => new IntTag { Value = number },
            string text => new StringTag { Value = text },
            _ => throw new InvalidOperationException("Unsupported custom state type.")
        };
    }

    private BlockPermutation[] CreatePermutations(List<BlockState> states) {
        BlockPermutation[] result = new BlockPermutation[states.Count];

        for (int index = 0; index < result.Length; index++) {
            BlockPermutation permutation = index == 0
                ? defaults
                : new BlockPermutation { Identifier = Type.Identifier };

            permutation.State = states[index];
            int hash = BlockPermutation.CalculateHash(Type.Identifier, permutation.State);
            permutation.Hash = hash;
            permutation.NetworkId = hash;
            result[index] = permutation;
        }

        return result;
    }

    private CompoundTag BuildBlockDefinition(int blockId, ListTag properties) {
        CompoundTag vanillaBlockData = new CompoundTag()
            .Add("block_id", new IntTag { Value = blockId })
            .Add("material", new StringTag { Value = "dirt" });

        CompoundTag menuCategory = new CompoundTag()
            .Add("category", new StringTag { Value = Item.Type.Catalog?.CategoryName ?? "none" })
            .Add("group", new StringTag { Value = Item.Type.Catalog?.GroupIdentifier?.Name ?? string.Empty })
            .Add("is_hidden_in_commands", new ByteTag());

        ListTag blockTags = new() { ElementType = TagType.String };
        foreach (string tag in Type.Tags) {
            blockTags.Value.Add(new StringTag { Value = tag });
        }

        return new CompoundTag()
            .Add("components", components)
            .Add("molangVersion", new IntTag { Value = MolangVersion })
            .Add("vanilla_block_data", vanillaBlockData)
            .Add("menu_category", menuCategory)
            .Add("properties", properties)
            .Add("blockTags", blockTags);
    }

    private int CalculatePermutationCount(int newStateValues) {
        int count = newStateValues;
        foreach (object[] existing in States.Values) {
            count = checked(count * existing.Length);
        }

        return count;
    }

    private static bool IsValidStateIdentifier(string identifier) {
        foreach (char character in identifier) {
            bool valid = char.IsAsciiLetterOrDigit(character) || character is ':' or '_' or '-' or '.' or '/';
            if (!valid) {
                return false;
            }
        }

        return true;
    }

    private static bool AreValidStateValues(object[] values) {
        if (values.Length is < 1 or > MaxStateValues) {
            return false;
        }

        foreach (object value in values) {
            if (value is null) {
                return false;
            }
            if (value is string text && string.IsNullOrWhiteSpace(text)) {
                return false;
            }
        }

        return true;
    }

    private static ToolType ResolveToolTypes(string[] tags) {
        ToolType tools = ToolType.None;

        foreach (string tag in tags) {
            switch (tag) {
                case "minecraft:is_pickaxe_item_destructible":
                    tools |= ToolType.Pickaxe;
                    break;
                case "minecraft:is_axe_item_destructible":
                    tools |= ToolType.Axe;
                    break;
                case "minecraft:is_shovel_item_destructible":
                    tools |= ToolType.Shovel;
                    break;
                case "minecraft:is_hoe_item_destructible":
                    tools |= ToolType.Hoe;
                    break;
            }
        }

        return tools;
    }

    private static CompoundTag CreateCollisionBoxTag(BlockCollisionBox box) {
        return new CompoundTag()
            .Add("minX", new FloatTag { Value = box.MinX * BlockPixels })
            .Add("minY", new FloatTag { Value = box.MinY * BlockPixels })
            .Add("minZ", new FloatTag { Value = box.MinZ * BlockPixels })
            .Add("maxX", new FloatTag { Value = box.MaxX * BlockPixels })
            .Add("maxY", new FloatTag { Value = box.MaxY * BlockPixels })
            .Add("maxZ", new FloatTag { Value = box.MaxZ * BlockPixels });
    }

    private static ListTag CreateFloatList(float x, float y, float z) {
        return new ListTag {
            ElementType = TagType.Float,
            Value = [
                new FloatTag { Value = x },
                new FloatTag { Value = y },
                new FloatTag { Value = z }
            ]
        };
    }

    private static ByteTag CreateBoolTag(bool value) {
        return new ByteTag { Value = value ? (byte)1 : (byte)0 };
    }

    private static CompoundTag CloneTag(CompoundTag data) {
        using BinaryStream stream = BinaryStream.Rent(data.GetSize());
        BinaryWriter writer = stream.GetWriter();
        BasaltBE.Nbt.Nbt.Write(data, ref writer);

        int offset = 0;
        return (CompoundTag)BasaltBE.Nbt.Nbt.Read(stream.Buffer.Span[..stream.Offset], ref offset);
    }

    private static void ValidateBox(BlockCollisionBox box) {
        bool valid =
            IsValidAxisRange(box.MinX, box.MaxX) &&
            IsValidAxisRange(box.MinY, box.MaxY) &&
            IsValidAxisRange(box.MinZ, box.MaxZ);

        if (!valid) {
            throw new ArgumentException("Block boxes must have positive size within 0 to 1.", nameof(box));
        }
    }

    private static bool IsValidAxisRange(float min, float max) {
        return float.IsFinite(min) &&
            float.IsFinite(max) &&
            min >= 0f &&
            max <= 1f &&
            min < max;
    }

    private void EnsureMutable() {
        if (BlockPalette.Frozen || Environment.CurrentManagedThreadId != ownerThread) {
            throw new InvalidOperationException("Configure blocks on their creating thread before starting the server.");
        }
    }
}
