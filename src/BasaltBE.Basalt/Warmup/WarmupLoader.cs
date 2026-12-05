using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Warmup;

public static class WarmupLoader {
    private const BindingFlags DeclaredConstructors =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic |
        BindingFlags.DeclaredOnly;

    private const BindingFlags DeclaredMethods =
        BindingFlags.Instance |
        BindingFlags.Static |
        BindingFlags.Public |
        BindingFlags.NonPublic |
        BindingFlags.DeclaredOnly;

    private static readonly ConcurrentDictionary<Assembly, byte> warmedAssemblies = [];
    private static readonly ConcurrentDictionary<Assembly, byte> warmedPacketAssemblies = [];
    private static readonly ConcurrentDictionary<RuntimeMethodHandle, byte> preparedMethods = [];
    private static readonly Lock hookSync = new();
    private static readonly List<Action<Server>> serverHooks = [];

    public static void Run(Server server) {
        ArgumentNullException.ThrowIfNull(server);

        using ProfilerZone zone = Profiler.Zone("WarmupLoader.Run");
        WarmAssembly(typeof(Server).Assembly);
        WarmPackets(typeof(DataPacket).Assembly);

        Action<Server>[] hooks;
        lock (hookSync) {
            hooks = [.. serverHooks];
        }

        foreach (Action<Server> hook in hooks) {
            hook(server);
        }
    }

    public static void WarmAssembly(Assembly assembly) {
        ArgumentNullException.ThrowIfNull(assembly);
        if (!warmedAssemblies.TryAdd(assembly, 0)) {
            return;
        }

        List<Action> staticHooks = [];
        List<Action<Server>> discoveredServerHooks = [];

        foreach (Type type in assembly.GetTypes()) {
            WarmupAttribute? typeAttribute = type.GetCustomAttribute<WarmupAttribute>();
            if (typeAttribute is not null) {
                PrepareType(type);
                if (typeAttribute.RunStaticConstructor && !type.ContainsGenericParameters) {
                    RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                }
            }

            foreach (ConstructorInfo constructor in type.GetConstructors(DeclaredConstructors)) {
                if (constructor.IsDefined(typeof(WarmupAttribute), inherit: false)) {
                    PrepareMethod(constructor);
                }
            }

            foreach (MethodInfo method in type.GetMethods(DeclaredMethods)) {
                WarmupAttribute? methodAttribute = method.GetCustomAttribute<WarmupAttribute>();
                if (methodAttribute is null) {
                    continue;
                }

                if (!methodAttribute.Invoke) {
                    PrepareMethod(method);
                    continue;
                }

                RegisterInvokeHook(method, staticHooks, discoveredServerHooks);
            }
        }

        if (discoveredServerHooks.Count > 0) {
            lock (hookSync) {
                serverHooks.AddRange(discoveredServerHooks);
            }
        }

        foreach (Action hook in staticHooks) {
            hook();
        }
    }

    public static void WarmPackets(Assembly assembly) {
        ArgumentNullException.ThrowIfNull(assembly);
        if (!warmedPacketAssemblies.TryAdd(assembly, 0)) {
            return;
        }

        foreach (Type type in assembly.GetTypes()) {
            if (type.IsAbstract || type.ContainsGenericParameters) {
                continue;
            }
            if (!typeof(DataPacket).IsAssignableFrom(type)) {
                continue;
            }
            if (!type.IsDefined(typeof(PacketIdAttribute), inherit: false)) {
                continue;
            }

            PrepareMethods(type, nameof(DataPacket.Serialize), nameof(DataPacket.Deserialize));
        }
    }

    public static void PrepareType(Type type) {
        ArgumentNullException.ThrowIfNull(type);
        if (type.ContainsGenericParameters) {
            return;
        }

        foreach (ConstructorInfo constructor in type.GetConstructors(DeclaredConstructors)) {
            PrepareMethod(constructor);
        }

        foreach (MethodInfo method in type.GetMethods(DeclaredMethods)) {
            PrepareMethod(method);
        }
    }

    public static void PrepareMethods(Type type, params ReadOnlySpan<string> names) {
        ArgumentNullException.ThrowIfNull(type);
        if (type.ContainsGenericParameters) {
            return;
        }

        foreach (MethodInfo method in type.GetMethods(DeclaredMethods)) {
            foreach (string name in names) {
                if (method.Name == name) {
                    PrepareMethod(method);
                    break;
                }
            }
        }
    }

    public static void PrepareMethod(MethodBase method, params ReadOnlySpan<RuntimeTypeHandle> instantiation) {
        ArgumentNullException.ThrowIfNull(method);
        if (method.IsAbstract || method.IsGenericMethodDefinition || method.ContainsGenericParameters ||
            (method.Attributes & MethodAttributes.PinvokeImpl) != 0) {
            return;
        }

        RuntimeMethodHandle handle = method.MethodHandle;
        if (instantiation.IsEmpty) {
            if (preparedMethods.TryAdd(handle, 0)) {
                RuntimeHelpers.PrepareMethod(handle);
            }
            return;
        }

        RuntimeHelpers.PrepareMethod(handle, instantiation.ToArray());
    }

    public static void PrepareDelegate(Delegate target) {
        ArgumentNullException.ThrowIfNull(target);
        RuntimeHelpers.PrepareDelegate(target);
    }

    private static void RegisterInvokeHook(
        MethodInfo method,
        List<Action> staticHooks,
        List<Action<Server>> discoveredServerHooks
    ) {
        if (!method.IsStatic || method.IsGenericMethodDefinition || method.ContainsGenericParameters) {
            throw new InvalidOperationException(
                $"[Warmup(Invoke = true)] method '{method.DeclaringType?.FullName}.{method.Name}' must be a non-generic static method."
            );
        }

        ParameterInfo[] parameters = method.GetParameters();
        if (parameters.Length == 0) {
            staticHooks.Add(method.CreateDelegate<Action>());
            return;
        }

        if (parameters.Length == 1 && parameters[0].ParameterType == typeof(Server)) {
            discoveredServerHooks.Add(method.CreateDelegate<Action<Server>>());
            return;
        }

        throw new InvalidOperationException(
            $"[Warmup(Invoke = true)] method '{method.DeclaringType?.FullName}.{method.Name}' must take either no parameters or a single Server parameter."
        );
    }
}
