using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

internal static class LegacyBlockNames {
    private static readonly string[] OldLogs = [
        "minecraft:oak_log", "minecraft:spruce_log", "minecraft:birch_log", "minecraft:jungle_log"
    ];
    private static readonly string[] NewLogs = ["minecraft:acacia_log", "minecraft:dark_oak_log"];

    internal static string? ResolveLog(string name, uint metadata) {
        if (name == "minecraft:log" && metadata < OldLogs.Length) return OldLogs[metadata];
        if (name == "minecraft:log2" && metadata < NewLogs.Length) return NewLogs[metadata];

        return null;
    }

    internal static string Resolve(string name, CompoundTag states) {
        if (name == "minecraft:coral_block") {
            string? coral = states.Get<StringTag>("coral_color")?.Value switch {
                "blue" => "tube",
                "pink" => "brain",
                "purple" => "bubble",
                "red" => "fire",
                "yellow" => "horn",
                _ => null
            };
            if (coral is not null) {
                bool dead = states.Get<ByteTag>("dead_bit") is { Value: not 0 };
                return $"minecraft:{(dead ? "dead_" : "")}{coral}_coral_block";
            }
        }

        string? color = states.Get<StringTag>("color")?.Value;
        if (color == "silver") color = "light_gray";
        if (color is not null) {
            switch (name) {
                case "minecraft:wool": return $"minecraft:{color}_wool";
                case "minecraft:stained_hardened_clay": return $"minecraft:{color}_terracotta";
                case "minecraft:concrete": return $"minecraft:{color}_concrete";
                case "minecraft:concrete_powder": return $"minecraft:{color}_concrete_powder";
                case "minecraft:stained_glass": return $"minecraft:{color}_stained_glass";
                case "minecraft:stained_glass_pane": return $"minecraft:{color}_stained_glass_pane";
                case "minecraft:carpet": return $"minecraft:{color}_carpet";
            }
        }

        string? wood = states.Get<StringTag>("wood_type")?.Value;
        if (wood is not null) {
            switch (name) {
                case "minecraft:planks": return $"minecraft:{wood}_planks";
                case "minecraft:fence": return $"minecraft:{wood}_fence";
                case "minecraft:wooden_slab": return $"minecraft:{wood}_slab";
                case "minecraft:double_wooden_slab": return $"minecraft:{wood}_double_slab";
                case "minecraft:wood": return $"minecraft:{wood}_wood";
            }
        }

        string? tree = states.Get<StringTag>("old_log_type")?.Value ?? states.Get<StringTag>("new_log_type")?.Value;
        if (name is "minecraft:log" or "minecraft:log2" && tree is not null)
            return $"minecraft:{tree}_log";
        tree = states.Get<StringTag>("old_leaf_type")?.Value ?? states.Get<StringTag>("new_leaf_type")?.Value;
        if (name is "minecraft:leaves" or "minecraft:leaves2" && tree is not null)
            return $"minecraft:{tree}_leaves";

        if (name is "minecraft:stone_slab" or "minecraft:stone_slab2" or "minecraft:stone_slab3" or "minecraft:stone_slab4"
            or "minecraft:double_stone_slab" or "minecraft:double_stone_slab2" or "minecraft:double_stone_slab3" or "minecraft:double_stone_slab4") {
            string? material = states.Get<StringTag>("stone_slab_type")?.Value
                ?? states.Get<StringTag>("stone_slab_type_2")?.Value
                ?? states.Get<StringTag>("stone_slab_type_3")?.Value
                ?? states.Get<StringTag>("stone_slab_type_4")?.Value;
            if (material == "wood") material = "petrified_oak";
            if (material is not null)
                return name.StartsWith("minecraft:double_", StringComparison.Ordinal)
                    ? $"minecraft:{material}_double_slab"
                    : $"minecraft:{material}_slab";
        }

        if (name == "minecraft:tallgrass") {
            return states.Get<StringTag>("tall_grass_type")?.Value switch {
                "tall" => "minecraft:short_grass",
                "fern" => "minecraft:fern",
                _ => name
            };
        }

        if (name == "minecraft:double_plant") {
            return states.Get<StringTag>("double_plant_type")?.Value switch {
                "grass" => "minecraft:tall_grass",
                "fern" => "minecraft:large_fern",
                "sunflower" => "minecraft:sunflower",
                "syringa" => "minecraft:lilac",
                "rose" => "minecraft:rose_bush",
                "paeonia" => "minecraft:peony",
                _ => name
            };
        }

        if (name == "minecraft:sapling" && states.Get<StringTag>("sapling_type") is { } sapling)
            return $"minecraft:{sapling.Value}_sapling";

        if (name == "minecraft:red_flower") {
            return states.Get<StringTag>("flower_type")?.Value switch {
                "poppy" => "minecraft:poppy",
                "orchid" => "minecraft:blue_orchid",
                "allium" => "minecraft:allium",
                "houstonia" => "minecraft:azure_bluet",
                "tulip_red" => "minecraft:red_tulip",
                "tulip_orange" => "minecraft:orange_tulip",
                "tulip_white" => "minecraft:white_tulip",
                "tulip_pink" => "minecraft:pink_tulip",
                "oxeye" => "minecraft:oxeye_daisy",
                "cornflower" => "minecraft:cornflower",
                "lily_of_the_valley" => "minecraft:lily_of_the_valley",
                _ => name
            };
        }

        return (name, states.Get<StringTag>("stone_brick_type")?.Value) switch {
            ("minecraft:pistonArmCollision", _) => "minecraft:piston_arm_collision",
            ("minecraft:stickyPistonArmCollision", _) => "minecraft:sticky_piston_arm_collision",
            ("minecraft:chain", _) => "minecraft:iron_chain",
            ("minecraft:tripWire", _) => "minecraft:trip_wire",
            ("minecraft:seaLantern", _) => "minecraft:sea_lantern",
            ("minecraft:yellow_flower", _) => "minecraft:dandelion",
            ("minecraft:grass", _) => "minecraft:grass_block",
            ("minecraft:stonebrick", "default") => "minecraft:stone_bricks",
            ("minecraft:stonebrick", "mossy") => "minecraft:mossy_stone_bricks",
            ("minecraft:stonebrick", "cracked") => "minecraft:cracked_stone_bricks",
            ("minecraft:stonebrick", "chiseled") => "minecraft:chiseled_stone_bricks",
            _ => name
        };
    }
}
