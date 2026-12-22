using System.Reflection;
using System.Runtime.CompilerServices;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;

namespace Musically.Tests.Game;

public sealed class EngineArchitectureDagTests
{
    private static readonly IReadOnlyDictionary<string, int> NamespaceLayers =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Musically.API.Game"] = 0,          // RoomRuntimeState, RoomStateMachine, SelectedTrack, IRoomEventSink
            ["Musically.API.Game.Events"] = 0,   // RoomEvent, RoomEventReducer, RoomEventStream
            ["Musically.API.Game.Rules"] = 0,    // GuessMatcher, RevealScheduleBuilder, ScoreCalculator, TitleSanitizer, RoomDomainRules
            ["Musically.API.Game.Chat"] = 0,     // ChatSpoilerFilter, RoomChatBuffer
            ["Musically.API.Game.Engine"] = 0,   // Shared kernel metadata, EngineLayer, GameTimeProvider, RoomStateHydration
            ["Musically.API.Game.Shared"] = 1,   // Shared Layer 1 HostAuthorization, RoundEndTransition, LifecycleDecisions, RoomCreationRuntimePlanner
            ["Musically.API.Game.Flow"] = 2,     // Pure Layer 2 round & song progression decisions
            ["Musically.API.Game.Tick"] = 2,     // Pure Layer 2 250ms & summary tick evaluators
            ["Musically.API.Game.Stage"] = 2,
            ["Musically.API.Game.Options"] = 2,
            ["Musically.API.Game.Moderation"] = 2,
            ["Musically.API.Game.Queue"] = 2,
            ["Musically.API.Game.Playback"] = 2,
            ["Musically.API.Game.Guessing"] = 2,
            ["Musically.API.Game.Recovery"] = 2,
            ["Musically.API.Game.Replay"] = 2,
            ["Musically.API.Game.Raffles"] = 2,
            ["Musically.API.Game.Teams"] = 2,
            ["Musically.API.Game.Theme"] = 2,
            ["Musically.API.Game.Leagues"] = 2,
            ["Musically.API.Game.Grains"] = 3,   // Orleans RoomGrain actor host sits at Layer 3 above pure feature rules & kernel
        };

    [Fact]
    public void GameNamespaces_FormStrictAcyclicLayerDag_WithoutServiceLocators()
    {
        Assembly apiAssembly = typeof(ActiveRoomRegistry).Assembly;
        Type[] gameTypes = apiAssembly
            .GetTypes()
            .Where(t => IsGameEngineNamespace(t.Namespace) &&
                        !t.IsNestedPrivate &&
                        !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .ToArray();

        Assert.NotEmpty(gameTypes);
        Dictionary<Type, HashSet<Type>> graph = [];

        foreach (Type sourceType in gameTypes)
        {
            Assert.True(
                NamespaceLayers.TryGetValue(sourceType.Namespace!, out int sourceLayer),
                $"Unregistered Game namespace '{sourceType.Namespace}' on type '{sourceType.FullName}'. Register every Musically.API.Game.* namespace in EngineArchitectureDagTests.");

            EngineLayerAttribute? layerAttribute = sourceType.GetCustomAttribute<EngineLayerAttribute>(inherit: false);
            Assert.True(
                layerAttribute is not null,
                $"Missing [EngineLayer] attribute on '{sourceType.FullName}' (namespace '{sourceType.Namespace}', expected Layer {sourceLayer}).");
            Assert.True(
                (int)layerAttribute!.Tier == sourceLayer,
                $"[EngineLayer] mismatch on '{sourceType.FullName}': attribute declares Layer {(int)layerAttribute.Tier} ({layerAttribute.Tier}), expected Layer {sourceLayer} for '{sourceType.Namespace}'.");

            HashSet<Type> edges = [];
            graph[sourceType] = edges;

            foreach ((Type depType, bool isStructural) in CollectInspectedDependencyTypes(sourceType))
            {
                Assert.False(
                    typeof(IServiceProvider).IsAssignableFrom(depType),
                    $"{sourceType.FullName} injects {depType.FullName} (service locator bypasses DAG).");

                Assert.False(
                    depType == typeof(SemaphoreSlim),
                    $"{sourceType.FullName} holds a SemaphoreSlim member/parameter in zero-lock grain engine.");

                AssertInfrastructurePurity(sourceType, sourceLayer, depType);

                if (depType == sourceType || !IsGameEngineNamespace(depType.Namespace))
                {
                    continue;
                }

                Assert.True(
                    NamespaceLayers.TryGetValue(depType.Namespace!, out int targetLayer),
                    $"Unregistered dependency Game namespace '{depType.Namespace}' on '{depType.FullName}'.");

                Assert.True(
                    IsAllowedLayerEdge(sourceLayer, sourceType.Namespace!, targetLayer, depType.Namespace!),
                    $"Layer boundary violation: {sourceType.FullName} ({sourceType.Namespace}, Layer {sourceLayer}) depends on {depType.FullName} ({depType.Namespace}, Layer {targetLayer}). Layers 1-3 may only depend downward (targetLayer < sourceLayer) or within the same namespace.");

                // Enforce strict structural acyclicity across all layers and method-signature acyclicity outside intra-Layer-0 entity helpers.
                if (isStructural || sourceLayer > 0 || targetLayer > 0)
                {
                    edges.Add(depType);
                }
            }
        }

        // Verify exact cycle absence across all inspected game types via DFS
        Dictionary<Type, int> visitState = []; // 1 = visiting, 2 = visited
        foreach (Type node in graph.Keys)
        {
            AssertAcyclicDfs(node, graph, visitState, []);
        }
    }

    [Theory]
    [InlineData(0, "Musically.API.Game.Events", 0, "Musically.API.Game", true)]
    [InlineData(0, "Musically.API.Game.Engine", 1, "Musically.API.Game.Shared", false)]
    [InlineData(1, "Musically.API.Game.Shared", 0, "Musically.API.Game.Engine", true)]
    [InlineData(1, "Musically.API.Game.Shared", 1, "Musically.API.Game.Shared", true)]
    [InlineData(1, "Musically.API.Game.Shared", 1, "Musically.API.Game.OtherShared", false)]
    [InlineData(2, "Musically.API.Game.Flow", 1, "Musically.API.Game.Shared", true)]
    [InlineData(2, "Musically.API.Game.Flow", 2, "Musically.API.Game.Flow", true)]
    [InlineData(2, "Musically.API.Game.Flow", 2, "Musically.API.Game.Tick", false)]
    [InlineData(2, "Musically.API.Game.Stage", 1, "Musically.API.Game.Shared", true)]
    [InlineData(2, "Musically.API.Game.Stage", 2, "Musically.API.Game.Stage", true)]
    [InlineData(2, "Musically.API.Game.Stage", 2, "Musically.API.Game.Queue", false)]
    [InlineData(2, "Musically.API.Game.Stage", 3, "Musically.API.Game.Grains", false)]
    [InlineData(3, "Musically.API.Game.Grains", 2, "Musically.API.Game.Stage", true)]
    [InlineData(3, "Musically.API.Game.Grains", 3, "Musically.API.Game.Grains", true)]
    [InlineData(3, "Musically.API.Game.Grains", 3, "Musically.API.Game.OtherHost", false)]
    public void IsAllowedLayerEdge_EnforcesUniformLayerRuleAcrossAllLayers(
        int sourceLayer,
        string sourceNamespace,
        int targetLayer,
        string targetNamespace,
        bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, IsAllowedLayerEdge(sourceLayer, sourceNamespace, targetLayer, targetNamespace));
    }

    internal static bool IsAllowedLayerEdge(
        int sourceLayer,
        string sourceNamespace,
        int targetLayer,
        string targetNamespace)
    {
        if (sourceLayer == 0)
        {
            return targetLayer == 0;
        }

        return targetLayer < sourceLayer ||
               string.Equals(sourceNamespace, targetNamespace, StringComparison.Ordinal);
    }

    private static bool IsGameEngineNamespace(string? @namespace) =>
        @namespace is not null &&
        (string.Equals(@namespace, "Musically.API.Game", StringComparison.Ordinal) ||
         @namespace.StartsWith("Musically.API.Game.", StringComparison.Ordinal));

    [Fact]
    public void EngineTier_DefinesStrictFourLayerHierarchy_0Through3()
    {
        EngineTier[] tiers = Enum.GetValues<EngineTier>();
        Assert.Equal([EngineTier.Kernel, EngineTier.Shared, EngineTier.Feature, EngineTier.Host], tiers);
        Assert.Equal(0, (int)EngineTier.Kernel);
        Assert.Equal(1, (int)EngineTier.Shared);
        Assert.Equal(2, (int)EngineTier.Feature);
        Assert.Equal(3, (int)EngineTier.Host);
    }

    private static void AssertInfrastructurePurity(Type sourceType, int sourceLayer, Type depType)
    {
        string? ns = depType.Namespace;
        if (string.IsNullOrEmpty(ns))
        {
            return;
        }

        bool isPersistenceOrNpgsql =
            IsNamespaceOrChild(ns, "Musically.API.Persistence") ||
            IsNamespaceOrChild(ns, "Npgsql");
        bool isMusicOrGateway =
            IsNamespaceOrChild(ns, "Musically.API.Music") ||
            IsNamespaceOrChild(ns, "Musically.API.Gateways");

        if (sourceLayer <= 2)
        {
            bool isForbiddenPureEngineDep =
                isPersistenceOrNpgsql ||
                isMusicOrGateway ||
                IsNamespaceOrChild(ns, "Orleans") ||
                IsNamespaceOrChild(ns, "Microsoft.AspNetCore.SignalR") ||
                IsNamespaceOrChild(ns, "Musically.API.Hubs");

            Assert.False(
                isForbiddenPureEngineDep,
                $"Purity violation in Layer {sourceLayer} ({sourceType.FullName}): pure engine layers 0–2 must not reference '{depType.FullName}' ({ns}).");
        }
        else if (sourceLayer == 3)
        {
            Assert.False(
                isPersistenceOrNpgsql || isMusicOrGateway,
                $"Host-layer boundary violation in Layer 3 ({sourceType.FullName}): Grains must delegate DB/music I/O through GrainGatewayPorts rather than referencing '{depType.FullName}' ({ns}).");
        }
    }

    private static bool IsNamespaceOrChild(string @namespace, string prefix) =>
        string.Equals(@namespace, prefix, StringComparison.Ordinal) ||
        @namespace.StartsWith($"{prefix}.", StringComparison.Ordinal);

    [Fact]
    public void GameAssembly_ContainsZeroLegacyRoomLocksRegistriesOrTickScanners()
    {
        Assembly apiAssembly = typeof(ActiveRoomRegistry).Assembly;
        string[] forbiddenTypeNames =
        [
            "RoomRegistry",
            "RoomLockHandle",
            "RoomTickProcessor",
            "RoomTickHostedService",
            "SummaryAutoAdvanceService"
        ];

        Type[] allTypes = apiAssembly.GetTypes();
        foreach (string forbidden in forbiddenTypeNames)
        {
            Assert.DoesNotContain(allTypes, t => string.Equals(t.Name, forbidden, StringComparison.Ordinal));
        }

        Assert.Null(typeof(RoomRuntimeState).GetProperty("SyncLock", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.Null(typeof(RoomRuntimeState).GetMethod("AcquireLockAsync", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
    }

    private static IEnumerable<(Type DepType, bool IsStructural)> CollectInspectedDependencyTypes(Type type)
    {
        if (type.BaseType is { } baseType && baseType != typeof(object) && baseType != typeof(ValueType))
        {
            foreach (Type unwrapped in UnwrapGenericWrappers(baseType))
            {
                yield return (unwrapped, true);
            }
        }

        foreach (Type iface in type.GetInterfaces())
        {
            foreach (Type unwrapped in UnwrapGenericWrappers(iface))
            {
                yield return (unwrapped, true);
            }
        }

        foreach (ConstructorInfo ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            foreach (ParameterInfo param in ctor.GetParameters())
            {
                foreach (Type unwrapped in UnwrapGenericWrappers(param.ParameterType))
                {
                    yield return (unwrapped, true);
                }
            }
        }

        const BindingFlags nonPrivateMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (FieldInfo field in type.GetFields(nonPrivateMembers))
        {
            if (field.DeclaringType?.Assembly != type.Assembly ||
                field.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            {
                continue;
            }

            foreach (Type unwrapped in UnwrapGenericWrappers(field.FieldType))
            {
                yield return (unwrapped, !field.IsPrivate);
            }
        }

        foreach (PropertyInfo prop in type.GetProperties(nonPrivateMembers))
        {
            MethodInfo? accessor = prop.GetMethod ?? prop.SetMethod;
            if (accessor is null ||
                accessor.IsPrivate ||
                prop.DeclaringType?.Assembly != type.Assembly)
            {
                continue;
            }

            foreach (Type unwrapped in UnwrapGenericWrappers(prop.PropertyType))
            {
                yield return (unwrapped, true);
            }
        }

        foreach (MethodInfo method in type.GetMethods(nonPrivateMembers | BindingFlags.DeclaredOnly))
        {
            if (method.IsPrivate ||
                method.IsSpecialName ||
                method.DeclaringType?.Assembly != type.Assembly ||
                method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            {
                continue;
            }

            foreach (Type unwrapped in UnwrapGenericWrappers(method.ReturnType))
            {
                yield return (unwrapped, false);
            }

            foreach (ParameterInfo param in method.GetParameters())
            {
                foreach (Type unwrapped in UnwrapGenericWrappers(param.ParameterType))
                {
                    yield return (unwrapped, false);
                }
            }
        }
    }

    private static IEnumerable<Type> UnwrapGenericWrappers(Type type)
    {
        if (!type.IsGenericType)
        {
            yield return type;
            yield break;
        }

        Type genericDef = type.GetGenericTypeDefinition();
        if (genericDef == typeof(Lazy<>) ||
            genericDef == typeof(Task<>) ||
            genericDef == typeof(ValueTask<>) ||
            genericDef.FullName?.StartsWith("System.Func`", StringComparison.Ordinal) == true)
        {
            foreach (Type arg in type.GetGenericArguments())
            {
                foreach (Type inner in UnwrapGenericWrappers(arg))
                {
                    yield return inner;
                }
            }
            yield break;
        }

        yield return type;
    }

    [Fact]
    public void Layer3Grains_DoNotInvokeRecordAndApplyEventDirectly()
    {
        Type[] layer3Roots = typeof(ActiveRoomRegistry).Assembly
            .GetTypes()
            .Where(t => string.Equals(t.Namespace, "Musically.API.Game.Grains", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(layer3Roots);
        IReadOnlyList<string> violations = IlMutationCallScanner.FindDirectRecordAndApplyCalls(layer3Roots);
        Assert.True(
            violations.Count == 0,
            $"Layer 3 Grains must mutate state through Layer 1/2 decisions instead of calling RecordAndApplyEvent directly: {string.Join(", ", violations)}");
    }

    [Fact]
    public void RecordAndApplyEventIlScanner_DetectsSyncAndAsyncStateMachineCalls()
    {
        IReadOnlyList<string> detected = IlMutationCallScanner.FindDirectRecordAndApplyCalls([typeof(SyntheticLayer3MutationProbe)]);
        Assert.Contains(detected, call => call.Contains(nameof(SyntheticLayer3MutationProbe.SyncCall), StringComparison.Ordinal));
        Assert.Contains(detected, call => call.Contains(nameof(SyntheticLayer3MutationProbe.AsyncCall), StringComparison.Ordinal));
    }

    private sealed class SyntheticLayer3MutationProbe
    {
        public static void SyncCall(RoomRuntimeState state) =>
            state.RecordAndApplyEvent(new ScoreboardRevealCompletedEvent(), DateTimeOffset.UtcNow);

        public static async Task AsyncCall(RoomRuntimeState state)
        {
            await Task.Yield();
            state.RecordAndApplyEvent(new ScoreboardRevealCompletedEvent(), DateTimeOffset.UtcNow);
        }
    }

    private static void AssertAcyclicDfs(
        Type current,
        Dictionary<Type, HashSet<Type>> graph,
        Dictionary<Type, int> visitState,
        List<Type> stack)
    {
        int state = visitState.GetValueOrDefault(current, 0);
        if (state == 2)
        {
            return;
        }

        Assert.True(state != 1, $"Cycle detected in Game DAG: {string.Join(" -> ", stack.Append(current).Select(t => t.Name))}");

        visitState[current] = 1;
        stack.Add(current);

        if (graph.TryGetValue(current, out HashSet<Type>? deps))
        {
            foreach (Type dep in deps)
            {
                AssertAcyclicDfs(dep, graph, visitState, stack);
            }
        }

        stack.RemoveAt(stack.Count - 1);
        visitState[current] = 2;
    }
}
