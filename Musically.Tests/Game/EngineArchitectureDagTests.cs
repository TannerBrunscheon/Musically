using System.Reflection;
using System.Runtime.CompilerServices;
using Musically.API.Game;
using Musically.API.Game.Engine;

namespace Musically.Tests.Game;

public sealed class EngineArchitectureDagTests
{
    private static readonly IReadOnlyDictionary<string, int> NamespaceLayers =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Musically.API.Game"] = 0,          // RoomRuntimeState, RoomStateMachine, RoundPersistenceHostedService
            ["Musically.API.Game.Events"] = 0,   // RoomEvent, RoomEventReducer, RoomEventStream
            ["Musically.API.Game.Rules"] = 0,    // GuessMatcher, RevealScheduleBuilder, ScoreCalculator, TitleSanitizer
            ["Musically.API.Game.Engine"] = 0,   // Shared kernel & Layer 0 IRoomGrain contracts
            ["Musically.API.Game.Lifecycle"] = 1,
            ["Musically.API.Game.Flow"] = 2,
            ["Musically.API.Game.Stage"] = 3,
            ["Musically.API.Game.Options"] = 3,
            ["Musically.API.Game.Moderation"] = 3,
            ["Musically.API.Game.Queue"] = 3,
            ["Musically.API.Game.Playback"] = 3,
            ["Musically.API.Game.Guessing"] = 3,
            ["Musically.API.Game.Recovery"] = 3,
            ["Musically.API.Game.Replay"] = 3,
            ["Musically.API.Game.Hosting"] = 4,  // Legacy Hosting tier (scheduled for Layer 0 sink cleanup in Slice 5)
            ["Musically.API.Game.Grains"] = 4,   // Orleans RoomGrain actor host sits at Layer 4 above engine collaborators & kernel
        };

    [Fact]
    public void GameNamespaces_FormStrictAcyclicLayerDag_WithoutServiceLocators()
    {
        Assembly apiAssembly = typeof(ActiveRoomRegistry).Assembly;
        Type[] gameTypes = apiAssembly
            .GetTypes()
            .Where(t => t.Namespace is not null &&
                        NamespaceLayers.ContainsKey(t.Namespace) &&
                        !t.IsNestedPrivate &&
                        !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .ToArray();

        Assert.NotEmpty(gameTypes);
        Dictionary<Type, HashSet<Type>> graph = [];

        foreach (Type sourceType in gameTypes)
        {
            int sourceLayer = ResolveTypeLayer(sourceType);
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

                if (depType == sourceType || depType.Namespace is null || !NamespaceLayers.ContainsKey(depType.Namespace))
                {
                    continue;
                }

                int targetLayer = ResolveTypeLayer(depType);
                Assert.True(
                    targetLayer <= sourceLayer,
                    $"Upward DAG violation: {sourceType.FullName} (Layer {sourceLayer}) depends on {depType.FullName} (Layer {targetLayer}).");

                // Within Layer 3, collaborators must NEVER depend on sibling Layer 3 collaborators
                if (sourceLayer == 3 && targetLayer == 3 && sourceType.Namespace != depType.Namespace)
                {
                    Assert.Fail(
                        $"Cross-collaborator Layer 3 violation: {sourceType.FullName} depends on sibling {depType.FullName}.");
                }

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

    private static int ResolveTypeLayer(Type type) =>
        NamespaceLayers[type.Namespace!];

    private static IEnumerable<(Type DepType, bool IsStructural)> CollectInspectedDependencyTypes(Type type)
    {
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
            if (field.IsPrivate ||
                field.DeclaringType?.Assembly != type.Assembly ||
                field.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            {
                continue;
            }

            foreach (Type unwrapped in UnwrapGenericWrappers(field.FieldType))
            {
                yield return (unwrapped, true);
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
