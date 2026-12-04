using System.Diagnostics;
using System.Runtime;
using BasaltBE.Basalt;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.BlockActors;
using BasaltBE.Basalt.Blocks.Traits;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Commands;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Commands.Vanilla;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Entities.Permissions;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Properties;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Providers;
using BasaltBE.Basalt.Worlds.Types;
using BasaltBE.Basalt.Worlds.Ticking;
using BasaltBE.Basalt.Worlds.Structures;
using BasaltBE.Logging;
using BasaltBE.Plugins;
using BasaltBE.Logging.Enums;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.DedicatedServer;

internal static class Program {
    private const int TickRate = 20;
    private const double WarningTickRate = 18;
    private static readonly ScopedLogger Log = Logger.Scoped("DedicatedServer");

    private static void Main(string[] args) {
        long startupStarted = Stopwatch.GetTimestamp();

        #region Startup

        Profiler.Enabled = args.Contains("--tracy", StringComparer.OrdinalIgnoreCase);
        try {
            Profiler.SetThreadName("DedicatedServer");
        } catch (DllNotFoundException error) {
            Console.Error.WriteLine($"Could not load the Tracy client. Build Basalt with Tracy enabled for this platform. {error.Message}");
            Environment.ExitCode = 1;
            return;
        }
        Logger.MinimumLevel = LogLevel.Info;

        using ManualResetEventSlim shutdown = new(false);
        using CancellationTokenSource startup = new();
        ConsoleCancelEventHandler cancel = (_, eventArgs) => {
            eventArgs.Cancel = true;
            Log.Info("Shutdown requested.");
            shutdown.Set();
            startup.Cancel();
        };
        Console.CancelKeyPress += cancel;

        #endregion

        try {
            #region Server Setup

            const string propertiesPath = "server.properties";
            ServerProperties properties = ServerPropertiesFile.LoadFromPath(propertiesPath);
            ServerPropertiesFile.SaveToPath(propertiesPath, properties);

            _ = BlockPalette.Types;
            foreach (BlockType type in BlockPalette.Types) {
                type.Solid |= type.Identifier is "minecraft:farmland" or "minecraft:grass_path" ||
                    type.Identifier.EndsWith("_stairs", StringComparison.Ordinal) ||
                    type.Identifier.EndsWith("_slab", StringComparison.Ordinal);
            }

            _ = EntityPalette.Types;

            EntityPalette.RegisterTrait<PlayerInventoryTrait>();
            EntityPalette.RegisterTrait<PlayerChunkRenderingTrait>();
            EntityPalette.RegisterTrait<PlayerBucketTrait>();
            EntityPalette.RegisterTrait<EntityArmorTrait>();
            EntityPalette.RegisterTrait<PlayerToolTrait>();
            EntityPalette.RegisterAiTraits();
            EntityPalette.RegisterTrait<RideableTrait>();
            EntityPalette.RegisterTrait<FarmAnimalTrait>();
            EntityPalette.RegisterTrait<EntityMovementTrait>();
            EntityPalette.RegisterTrait<ProjectileTrait>();
            EntityPalette.RegisterTrait<PrimedTntTrait>();
            EntityPalette.RegisterTrait<EntityHealthTrait>();
            EntityPalette.RegisterTrait<EntityEffectTrait>();
            EntityPalette.RegisterTrait<PlayerHungerTrait>();
            EntityPalette.RegisterTrait<PlayerExperienceTrait>();
            EntityPalette.RegisterTrait<ExperienceOrbTrait>();

            _ = ItemPalette.Types;
            ItemPalette.RegisterBlockPlacement("minecraft:repeater", "minecraft:unpowered_repeater");
            ItemPalette.RegisterBlockPlacement("minecraft:comparator", "minecraft:unpowered_comparator");

            BlockPalette.RegisterTrait<CraftingTableTrait>();
            BlockPalette.RegisterTrait<EnchantingTableTrait>();
            BlockPalette.RegisterTrait<GrindstoneTrait>();
            BlockPalette.RegisterTrait<AnvilTrait>();
            BlockPalette.RegisterTrait<FarmingTrait>();
            BlockPalette.RegisterTrait<CactusTrait>();
            BlockPalette.RegisterTrait<SugarCaneTrait>();
            BlockPalette.RegisterTrait<BambooTrait>();
            BlockPalette.RegisterTrait<RedstoneWireTrait>();
            BlockPalette.RegisterTrait<FluidTrait>();
            BlockPalette.RegisterTrait<FrostedIceTrait>();
            BlockPalette.RegisterTrait<RedstoneTorchTrait>();
            BlockPalette.RegisterTrait<RedstoneDeviceTrait>();
            BlockPalette.RegisterTrait<ObserverTrait>();
            BlockPalette.RegisterTrait<LightningRodTrait>();
            BlockPalette.RegisterTrait<PistonTrait>();
            BlockPalette.RegisterTrait<HopperTrait>();
            BlockPalette.RegisterTrait<DispenserTrait>();
            BlockPalette.RegisterTrait<TntTrait>();
            BlockPalette.RegisterTrait<DaylightDetectorTrait>();
            BlockPalette.RegisterTrait<LeverTrait>();
            BlockPalette.RegisterTrait<ButtonTrait>(BlockPalette.Types
                .Where(type => Array.IndexOf(type.States, "button_pressed_bit") >= 0 &&
                    Array.IndexOf(type.States, "facing_direction") >= 0)
                .Select(type => type.Identifier)
                .ToArray());
            BlockPalette.RegisterTrait<FenceTrait>();
            BlockPalette.RegisterTrait<FenceGateTrait>();
            BlockPalette.RegisterTrait<PaneConnectionTrait>();
            BlockPalette.RegisterTrait<StairShapeTrait>("minecraft:cornerable_stairs");
            BlockPalette.RegisterTrait<DoorTrait>(BlockPalette.Types
                .Where(type => Array.IndexOf(type.States, "door_hinge_bit") >= 0)
                .Select(type => type.Identifier)
                .ToArray());
            BlockPalette.RegisterTrait<TrapdoorTrait>(BlockPalette.Types
                .Where(type => Array.IndexOf(type.States, "direction") >= 0 &&
                    Array.IndexOf(type.States, "open_bit") >= 0 &&
                    Array.IndexOf(type.States, "upside_down_bit") >= 0)
                .Select(type => type.Identifier)
                .ToArray());

            PermissionStore permissions = new();
            using PermissionFile permissionFile = new(permissions, "permissions.json");
            using Server server = new(properties, permissions: permissions);
            server.Providers.Register("leveldb", static path => new LevelDbProvider(Path.Combine(path, "db")));
            server.Providers.Register("memory", static _ => new InMemoryProvider());
            server.BlockActors.Register("minecraft:chest", static context => new ChestBlockActor(context));
            server.BlockActors.Register("minecraft:barrel", static context => new BarrelBlockActor(context));
            server.BlockActors.Register("minecraft:hopper", static context => new HopperBlockActor(context), tick: true);
            server.BlockActors.Register("minecraft:dispenser", static context => new DispenserBlockActor(context));
            server.BlockActors.Register("minecraft:dropper", static context => new DropperBlockActor(context));
            server.BlockActors.Register("minecraft:mob_spawner", static context => new MobSpawnerBlockActor(context), tick: true);
            server.BlockActors.Register("minecraft:brewing_stand", static context => new BrewingStandBlockActor(context), tick: true);
            server.BlockActors.Register("minecraft:cauldron", static context => new CauldronBlockActor(context));
            server.BlockActors.Register("minecraft:piston", static context => new PistonArmBlockActor(context));
            server.BlockActors.Register("minecraft:sticky_piston", static context => new PistonArmBlockActor(context));
            server.BlockActors.Register("minecraft:powered_comparator", static context => new ComparatorBlockActor(context));
            server.BlockActors.Register("minecraft:unpowered_comparator", static context => new ComparatorBlockActor(context));
            foreach (string identifier in new[] {
                "minecraft:furnace", "minecraft:lit_furnace",
                "minecraft:blast_furnace", "minecraft:lit_blast_furnace",
                "minecraft:smoker", "minecraft:lit_smoker"
            })
                server.BlockActors.Register(identifier, static context => new FurnaceBlockActor(context), tick: true);
            foreach (BlockType type in BlockPalette.Types) {
                if (type.Identifier.EndsWith("_shulker_box", StringComparison.Ordinal))
                    server.BlockActors.Register(type.Identifier, static context => new ShulkerBoxBlockActor(context));
            }

            #endregion

            #region Commands and Permissions

            server.Commands.Register(new StatusCommand());
            server.Commands.Register(new GiveCommand());
            server.Commands.Register(new ExperienceCommand());
            server.Commands.Register(new EffectCommand());
            server.Commands.Register(new EnchantCommand(server.Enchantments));
            server.Commands.Register(new ListCommand());
            server.Commands.Register(new OpCommand());
            server.Commands.Register(new DeopCommand());
            server.Commands.Register(new StopCommand());
            server.Commands.Register(new SaveAllCommand());
            server.Commands.Register(new SummonCommand());
            server.Commands.Register(new GameModeCommand());
            server.Commands.Register(new GameRuleCommand());
            server.Commands.Register(new WeatherCommand());
            server.Commands.Register(new WorldsCommand());
            server.Commands.Register(new TeleportCommand());
            server.Commands.Register(new SetWorldSpawnCommand());
            server.Commands.Register(new FillCommand());
            server.Commands.Register(new FeatureCommand(server.Features));

            string[] operators = args.Where(argument => argument.StartsWith("--operator=", StringComparison.Ordinal))
                .Select(argument => argument[11..]).ToArray();

            server.Events.Subscribe<PlayerJoinEvent>(joined => {
                if (operators.Contains(joined.Player.Username, StringComparer.OrdinalIgnoreCase) ||
                    operators.Contains(joined.Player.Xuid, StringComparer.Ordinal))
                    joined.Player.Permissions.Add("basalt.operator");
            });

            // server.Events.Subscribe<PlayerSpawnEvent>(spawned =>
            // {
            //     Entity zombie = new("minecraft:zombie");
            //     zombie.Position.X = spawned.Player.Position.X;
            //     zombie.Position.Y = spawned.Player.Position.Y + 2;
            //     zombie.Position.Z = spawned.Player.Position.Z;
            //     zombie.Spawn(spawned.Player.Dimension);
            // });

            #endregion

            #region Worlds and Generators

            server.Generators.Register<SuperflatGenerator>("superflat");
            server.Generators.Register<VoidGenerator>("void");
            server.Generators.SetDefault("superflat");

            PluginManager plugins = new(server) { CompileSource = args.Contains("--roslyn", StringComparer.OrdinalIgnoreCase) };
            plugins.LoadAll(startup.Token);

            string structuresDirectory = Path.Combine(Environment.CurrentDirectory, "structures");
            int loadedStructures = StructureFileLoader.LoadDirectory(server.Structures, structuresDirectory);
            if (loadedStructures > 0) Log.Info($"Loaded {loadedStructures} structures.");
            server.Commands.Register(new StructureCommand(server.Structures.Values));

            World? world = server.Worlds.FirstOrDefault(world =>
                string.Equals(world.Identifier, properties.DefaultWorldName, StringComparison.OrdinalIgnoreCase)
            );
            if (world is null) {
                world = server.CreateWorld(properties.DefaultWorldName, static world => {
                    world.CreateDimension("minecraft:overworld", DimensionType.Overworld);
                }, providerName: properties.WorldProvider);
            }
            _ = world.GetDimension(DimensionType.Overworld)
                ?? world.CreateDimension("minecraft:overworld", DimensionType.Overworld);

            #endregion

            plugins.Enable();

            server.Start();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            Log.Info(FormattableString.Invariant($"Server started in {Stopwatch.GetElapsedTime(startupStarted).TotalMilliseconds:F3} ms."));

            #region Console Input

            ServerCommandExecutor console = new(server);
            Action<CommandResult> commandCompleted = result => {
                if (result.Success) Log.Info(result.Message);
                else Log.Warn(result.Message);
            };

            Thread input = new(() => {
                try {
                    while (Console.ReadLine() is { } command) {
                        if (string.IsNullOrWhiteSpace(command)) continue;
                        if (!server.Commands.Enqueue(command, console, commandCompleted)) Log.Warn("Console command queue is full.");
                    }
                } catch (IOException error) {
                    Log.Warn($"Console input stopped: {error.Message}");
                }
            }) {
                IsBackground = true,
                Name = "Console input"
            };
            input.Start();

            #endregion

            #region Tick Loop

            try {
                Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
            } catch {
            }

            long tickDuration = Stopwatch.Frequency / TickRate;
            long reportStart = 0;
            long reportedServerPeak = 0;
            long reportedWorldPeak = 0;
            long maxWakeDelay = 0;
            int skippedTicks = 0;
            double tickBudgetMilliseconds = 1000.0 / TickRate;
            bool worldTicking = properties.Ticking == "world";
            using TickTimer timer = new(shutdown, worldTicking ? server.Poll : null);
            int ticks = 0;
            TimeSpan lastGcPauseDuration = GC.GetTotalPauseDuration();
            int lastGen0CollectionCount = GC.CollectionCount(0);
            int lastGen1CollectionCount = GC.CollectionCount(1);
            int lastGen2CollectionCount = GC.CollectionCount(2);
            long nextTick = Stopwatch.GetTimestamp();

            while (!shutdown.IsSet && !server.Stopping) {
                if (!timer.Wait(nextTick)) break;

                long tickStart = Stopwatch.GetTimestamp();
                if (server.Stopping) break;

                long wakeDelay = tickStart - nextTick;
                if (wakeDelay > maxWakeDelay) maxWakeDelay = wakeDelay;

                server.Tick();

                if (ticks == 0) {
                    reportStart = tickStart;
                    ticks = 1;
                } else {
                    ticks++;
                    long reportDuration = tickStart - reportStart;
                    if (reportDuration >= Stopwatch.Frequency) {
                        double ticksPerSecond = (ticks - 1) * (double)Stopwatch.Frequency / reportDuration;
                        TimeSpan gcPauseDuration = GC.GetTotalPauseDuration();
                        double gcPauseMilliseconds = Math.Max(
                            (gcPauseDuration - lastGcPauseDuration).TotalMilliseconds,
                            0
                        );
                        lastGcPauseDuration = gcPauseDuration;
                        int gen0Collections = GC.CollectionCount(0);
                        int gen1Collections = GC.CollectionCount(1);
                        int gen2Collections = GC.CollectionCount(2);
                        int gen0CollectionsInSample = gen0Collections - lastGen0CollectionCount;
                        int gen1CollectionsInSample = gen1Collections - lastGen1CollectionCount;
                        int gen2CollectionsInSample = gen2Collections - lastGen2CollectionCount;
                        lastGen0CollectionCount = gen0Collections;
                        lastGen1CollectionCount = gen1Collections;
                        lastGen2CollectionCount = gen2Collections;
                        if (worldTicking) {
                            World? slowestWorld = null;
                            double slowestTick = 0;
                            foreach (World candidate in server.Worlds) {
                                double candidatePeak = candidate.Ticks.MaximumMilliseconds;
                                if (candidatePeak < tickBudgetMilliseconds || candidatePeak <= slowestTick) continue;

                                slowestWorld = candidate;
                                slowestTick = candidatePeak;
                            }

                            if (slowestWorld is not null) {
                                var worldPeak = slowestWorld.Ticks.DescribePeak();
                                if (worldPeak.Start > reportedWorldPeak && worldPeak.Milliseconds >= tickBudgetMilliseconds) {
                                    reportedWorldPeak = worldPeak.Start;
                                    Log.Warn(FormattableString.Invariant(
                                        $"World {slowestWorld.Identifier} peak tick ({worldPeak.Milliseconds:F3} ms)\n` {worldPeak.Breakdown}"
                                    ));
                                }
                            }
                        }

                        double maximumTick = server.Ticks.MaximumMilliseconds;
                        var peak = ticksPerSecond < WarningTickRate || maximumTick >= tickBudgetMilliseconds
                            ? server.Ticks.DescribePeak()
                            : default;
                        if (ticksPerSecond < WarningTickRate ||
                            peak.Milliseconds >= tickBudgetMilliseconds && peak.Start > reportedServerPeak) {
                            double averageMilliseconds = server.Ticks.AverageMilliseconds;
                            double lastMilliseconds = server.Ticks.LastMilliseconds;
                            double peakMilliseconds = peak.Milliseconds;
                            double wakeDelayMilliseconds = maxWakeDelay * 1000.0 / Stopwatch.Frequency;
                            reportedServerPeak = Math.Max(reportedServerPeak, peak.Start);
                            string clock = worldTicking ? "Control TPS" : "TPS";
                            string averageColor = averageMilliseconds >= 40 ? "§c" : averageMilliseconds >= 20 ? "§e" : "§a";
                            string lastColor = lastMilliseconds >= 40 ? "§c" : lastMilliseconds >= 20 ? "§e" : "§a";
                            string peakColor = peakMilliseconds >= 40 ? "§c" : peakMilliseconds >= 20 ? "§e" : "§a";
                            string gcColor = gcPauseMilliseconds >= 40 ? "§c" : gcPauseMilliseconds >= 20 ? "§e" : "§a";
                            string phases = string.IsNullOrEmpty(peak.Breakdown)
                                ? string.Empty
                                : $"\n§8` §7Peak phases ({peak.Breakdown})§r";
                            string schedule = wakeDelayMilliseconds >= 5 || skippedTicks > 0
                                ? FormattableString.Invariant($"\n§8` §7Schedule ({wakeDelayMilliseconds:F3} ms max wakeup delay, {skippedTicks} skipped)§r")
                                : string.Empty;
                            Log.Warn(FormattableString.Invariant(
                                $"""
                                §6Server Performance§r
                                §8` §7{clock} (§c{ticksPerSecond:F2}§7)  MSPT ({averageColor}{averageMilliseconds:F3}§7)§r
                                §8` §7Tick ({lastColor}{lastMilliseconds:F3}§7 ms last, {peakColor}{peakMilliseconds:F3}§7 ms peak)§r{phases}{schedule}
                                §8` §7GC ({gcColor}{gcPauseMilliseconds:F2}§7 ms pause, Gen0/1/2 {gen0CollectionsInSample}/{gen1CollectionsInSample}/{gen2CollectionsInSample})§r
                                """
                            ));
                        }

                        ticks = 1;
                        reportStart = tickStart;
                        maxWakeDelay = 0;
                        skippedTicks = 0;
                    }
                }

                nextTick += tickDuration;
                long now = Stopwatch.GetTimestamp();
                if (nextTick <= now) {
                    long skipped = (now - nextTick) / tickDuration + 1;
                    skippedTicks += (int)Math.Min(skipped, int.MaxValue - skippedTicks);
                    nextTick += skipped * tickDuration;
                }
            }

            #endregion
        } catch (OperationCanceledException) when (shutdown.IsSet) {
        } finally {
            Console.CancelKeyPress -= cancel;
        }
    }

}
