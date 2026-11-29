using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public class BlockFilter
{
    public IReadOnlyList<string>? IncludeTypes;
    public IReadOnlyList<string>? ExcludeTypes;
    public IReadOnlyList<string>? IncludeTags;
    public IReadOnlyList<string>? ExcludeTags;
    public IReadOnlyList<BlockPermutation>? IncludePermutations;
    public IReadOnlyList<BlockPermutation>? ExcludePermutations;
    public Predicate<BlockPermutation>? Predicate;

    public bool Matches(BlockPermutation permutation)
    {
        ArgumentNullException.ThrowIfNull(permutation);

        BlockType? type = null;
        bool hasInclude =
            IncludeTypes is { Count: > 0 } ||
            IncludeTags is { Count: > 0 } ||
            IncludePermutations is { Count: > 0 };

        if (hasInclude)
        {
            bool matched =
                ContainsString(IncludeTypes, permutation.Identifier) ||
                ContainsPermutation(IncludePermutations, permutation);

            if (!matched && IncludeTags is { Count: > 0 })
            {
                type = BlockPalette.FindType(permutation.Identifier);
                matched = ContainsAnyTag(type, IncludeTags);
            }

            if (!matched) return false;
        }

        if (ContainsString(ExcludeTypes, permutation.Identifier) ||
            ContainsPermutation(ExcludePermutations, permutation))
            return false;

        if (ExcludeTags is { Count: > 0 })
        {
            type ??= BlockPalette.FindType(permutation.Identifier);
            if (ContainsAnyTag(type, ExcludeTags)) return false;
        }

        return Predicate is null || Predicate(permutation);
    }

    static bool ContainsString(IReadOnlyList<string>? values, string target)
    {
        if (values is null) return false;
        for (int index = 0; index < values.Count; index++)
        {
            if (string.Equals(values[index], target, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    static bool ContainsAnyTag(BlockType? type, IReadOnlyList<string> tags)
    {
        if (type is null || type.Tags.Length == 0) return false;
        for (int index = 0; index < tags.Count; index++)
        {
            if (Array.IndexOf(type.Tags, tags[index]) >= 0) return true;
        }

        return false;
    }

    static bool ContainsPermutation(IReadOnlyList<BlockPermutation>? values, BlockPermutation target)
    {
        if (values is null) return false;
        for (int index = 0; index < values.Count; index++)
        {
            BlockPermutation candidate = values[index];
            if (ReferenceEquals(candidate, target) ||
                (candidate is not null && candidate.Hash == target.Hash &&
                 string.Equals(candidate.Identifier, target.Identifier, StringComparison.Ordinal)))
                return true;
        }

        return false;
    }
}
