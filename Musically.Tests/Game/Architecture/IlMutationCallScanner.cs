using System.Reflection;
using System.Reflection.Emit;
using Musically.API.Game;

namespace Musically.Tests.Game;

internal static class IlMutationCallScanner
{
    private static readonly (OpCode[] SingleByte, OpCode[] TwoByte) OpCodeTables = BuildOpCodeTables();

    public static IReadOnlyList<string> FindDirectRecordAndApplyCalls(IEnumerable<Type> rootTypes)
    {
        List<string> violations = [];
        const BindingFlags declaredAll =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in CollectTypesWithNested(rootTypes))
        {
            foreach (MethodBase member in type.GetConstructors(declaredAll).Cast<MethodBase>().Concat(type.GetMethods(declaredAll)))
            {
                foreach (MethodBase called in EnumerateCalledMethods(type, member))
                {
                    if (called.DeclaringType == typeof(RoomRuntimeState) &&
                        called.Name is nameof(RoomRuntimeState.RecordAndApplyEvent) or nameof(RoomRuntimeState.RecordAndApplyEvents))
                    {
                        violations.Add($"{type.FullName}.{member.Name} -> {called.Name}");
                    }
                }
            }
        }

        return violations;
    }

    private static IEnumerable<Type> CollectTypesWithNested(IEnumerable<Type> roots)
    {
        Queue<Type> pending = new(roots);
        HashSet<Type> seen = [];
        while (pending.Count > 0)
        {
            Type next = pending.Dequeue();
            if (!seen.Add(next))
            {
                continue;
            }

            yield return next;
            foreach (Type nested in next.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                pending.Enqueue(nested);
            }
        }
    }

    private static IEnumerable<MethodBase> EnumerateCalledMethods(Type declaringType, MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        Type[]? typeArgs = declaringType.IsGenericType ? declaringType.GetGenericArguments() : null;
        Type[]? methodArgs = method is MethodInfo { IsGenericMethod: true } mi ? mi.GetGenericArguments() : null;
        Module module = declaringType.Module;
        int offset = 0;

        while (offset < il.Length)
        {
            OpCode opCode = ReadNextOpCode(il, ref offset);
            if (opCode.OperandType == OperandType.InlineMethod && offset + 4 <= il.Length)
            {
                int token = BitConverter.ToInt32(il, offset);
                if (module.ResolveMethod(token, typeArgs, methodArgs) is { } target)
                {
                    yield return target;
                }
            }

            offset += GetOperandByteLength(opCode.OperandType, il, offset);
        }
    }

    private static (OpCode[] SingleByte, OpCode[] TwoByte) BuildOpCodeTables()
    {
        OpCode[] single = new OpCode[256];
        OpCode[] twoByte = new OpCode[256];
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode op)
            {
                continue;
            }

            ushort value = unchecked((ushort)op.Value);
            if (value < 0x100)
            {
                single[value] = op;
            }
            else if ((value & 0xFF00) == 0xFE00)
            {
                twoByte[value & 0xFF] = op;
            }
        }

        return (single, twoByte);
    }

    private static OpCode ReadNextOpCode(byte[] il, ref int offset)
    {
        byte first = il[offset++];
        return first == 0xFE && offset < il.Length
            ? OpCodeTables.TwoByte[il[offset++]]
            : OpCodeTables.SingleByte[first];
    }

    private static int GetOperandByteLength(OperandType operandType, byte[] il, int offset) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (BitConverter.ToInt32(il, offset) * 4),
        _ => 4
    };
}
