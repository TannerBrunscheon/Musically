using System.Reflection;
using Musically.API.Contracts;
using Orleans;

namespace Musically.Tests.Contracts;

public sealed class SerializerIdMonotonicityTests
{
    [Fact]
    public void AllGenerateSerializerContracts_HaveUniqueContiguousZeroBasedIds()
    {
        Assembly apiAssembly = typeof(RoomOptionsDto).Assembly;
        Type[] serializableTypes = apiAssembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<GenerateSerializerAttribute>() is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(serializableTypes);

        List<string> violations = [];

        foreach (Type type in serializableTypes)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            IEnumerable<int> memberIds = type
                .GetProperties(flags)
                .SelectMany(p => p.GetCustomAttributes<IdAttribute>())
                .Concat(type.GetFields(flags).SelectMany(f => f.GetCustomAttributes<IdAttribute>()))
                .Select(attr => checked((int)attr.Id));

            int[] ids = [.. memberIds];
            if (ids.Length == 0)
            {
                continue;
            }

            int[] sorted = [.. ids.OrderBy(id => id)];
            if (sorted[0] != 0)
            {
                violations.Add($"{type.FullName}: expected [Id(0)] first ordinal, found {sorted[0]}.");
                continue;
            }

            for (int i = 0; i < sorted.Length; i++)
            {
                if (sorted[i] != i)
                {
                    violations.Add(
                        $"{type.FullName}: non-contiguous or duplicate [Id(N)] ordinals [{string.Join(", ", sorted)}]; expected 0..{sorted.Length - 1}.");
                    break;
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Orleans [GenerateSerializer] wire-stability violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }
}
