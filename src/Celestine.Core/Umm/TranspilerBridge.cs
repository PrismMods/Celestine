using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// UMM mods write transpilers against 0Harmony_UMM's <c>HarmonyLib.CodeInstruction</c>; HarmonyX has its own type of
/// the same name. Each such transpiler is wrapped in a generated HarmonyX-signature method: instructions are converted
/// on the way in, the mod's transpiler runs against 0Harmony_UMM's own instances, and the result is converted back.
/// The transpiler then lives on HarmonyX with every other patch on that method.
/// Ported from UMMBridge (MIT, (c) 2026 HitMargin), TranspilerBridge. Settings come from the environment only.
/// </summary>
internal static class TranspilerBridge
{
    /// <summary>On unless <c>CELESTINE_UMM_TRANSPILER_BRIDGE</c> is 0/false/off/no.</summary>
    internal static bool Enabled { get; } = ReadSetting("CELESTINE_UMM_TRANSPILER_BRIDGE", true);

    static readonly object Gate = new();
    static readonly Dictionary<MethodInfo, MethodInfo> WrapperCache = new();
    static readonly Dictionary<Type, InstructionShape> Shapes = new();
    static readonly Dictionary<Type, BlockShape> BlockShapes = new();
    static readonly List<Entry> Entries = new();
    static ModuleBuilder? _module;
    static int _typeCounter;

    /// <summary>True for a wrapper this bridge generated: a UMM transpiler mirrored onto HarmonyX.</summary>
    internal static bool IsWrapper(MethodInfo m) => _module != null && m.DeclaringType?.Assembly == _module.Assembly;

    internal static bool ReadSetting(string envName, bool fallback)
    {
        var env = Environment.GetEnvironmentVariable(envName);
        return string.IsNullOrEmpty(env) ? fallback : !IsFalse(env!);
    }

    static bool IsFalse(string value)
        => value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase)
           || value.Equals("off", StringComparison.OrdinalIgnoreCase) || value.Equals("no", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Wraps a 0Harmony_UMM transpiler (as a HarmonyX HarmonyMethod) in a HarmonyX-compatible method. False, with a
    /// reason, when it cannot be bridged.
    /// </summary>
    internal static bool TryWrap(HarmonyMethod? source, out HarmonyMethod? wrapped, out string? error)
    {
        wrapped = null;
        error = null;
        if (!Enabled) { error = "bridge disabled"; return false; }
        var transpiler = source?.method;
        if (source == null || transpiler == null) { error = "transpiler has no method"; return false; }
        if (!transpiler.IsStatic) { error = $"{transpiler.Name} is not static"; return false; }
        if (transpiler.ContainsGenericParameters) { error = $"{transpiler.Name} is generic"; return false; }

        try
        {
            var wrapper = GetOrCreateWrapper(transpiler, out error);
            if (wrapper == null) return false;
            wrapped = new HarmonyMethod(wrapper) { priority = source.priority, before = source.before, after = source.after, debug = source.debug };
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    static MethodInfo? GetOrCreateWrapper(MethodInfo transpiler, out string? error)
    {
        error = null;
        lock (Gate)
        {
            if (WrapperCache.TryGetValue(transpiler, out var cached)) return cached;

            // 0Harmony_UMM's CodeInstruction, found through the transpiler's own signature.
            var ummInstruction = FindInstructionType(transpiler);
            if (ummInstruction == null) { error = "cannot locate the transpiler's CodeInstruction type"; return null; }

            var args = BindArguments(transpiler, ummInstruction, out error);
            if (args == null) return null;

            var entry = new Entry(transpiler, args, ShapeOf(typeof(CodeInstruction)), ShapeOf(ummInstruction),
                $"{transpiler.DeclaringType?.FullName}.{transpiler.Name}");
            var id = Entries.Count;
            Entries.Add(entry);

            MethodInfo wrapper;
            try { wrapper = BuildWrapper(id); }
            catch (Exception ex)
            {
                Entries.RemoveAt(id);
                error = $"could not generate wrapper: {ex.GetType().Name}: {ex.Message}";
                return null;
            }

            WrapperCache[transpiler] = wrapper;
            UmmBridge.Trace($"transpiler bridge: wrapped {entry.Name} (wrapper #{id})");
            return wrapper;
        }
    }

    static Type? FindInstructionType(MethodInfo transpiler)
    {
        static Type? From(Type type)
        {
            if (!type.IsGenericType) return null;
            var definition = type.GetGenericTypeDefinition();
            if (definition != typeof(IEnumerable<>) && definition != typeof(IEnumerator<>)) return null;
            var argument = type.GetGenericArguments()[0];
            return argument.Name == "CodeInstruction" && argument.Namespace == "HarmonyLib" ? argument : null;
        }

        foreach (var parameter in transpiler.GetParameters())
            if (From(parameter.ParameterType) is { } fromParameter) return fromParameter;
        return From(transpiler.ReturnType);
    }

    static ArgKind[]? BindArguments(MethodInfo transpiler, Type ummInstruction, out string? error)
    {
        error = null;
        var parameters = transpiler.GetParameters();
        var kinds = new ArgKind[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var pt = parameters[i].ParameterType;
            if (pt == typeof(ILGenerator)) kinds[i] = ArgKind.Generator;
            else if (typeof(MethodBase).IsAssignableFrom(pt)) kinds[i] = ArgKind.Original;
            else if (pt == typeof(IEnumerable)
                     || pt.IsGenericType && pt.GetGenericTypeDefinition() == typeof(IEnumerable<>) && pt.GetGenericArguments()[0] == ummInstruction)
                kinds[i] = ArgKind.Instructions;
            else
            {
                error = $"unsupported transpiler parameter '{pt.Name} {parameters[i].Name}'";
                return null;
            }
        }
        return kinds;
    }

    static MethodInfo BuildWrapper(int id)
    {
        _module ??= AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Celestine.UmmTranspilers"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Celestine.UmmTranspilers");

        var type = _module.DefineType("BridgeTranspiler" + _typeCounter++, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Abstract);
        var method = type.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Static, typeof(IEnumerable<CodeInstruction>),
            new[] { typeof(IEnumerable<CodeInstruction>), typeof(ILGenerator), typeof(MethodBase) });
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4, id);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, typeof(TranspilerBridgeRuntime).GetMethod(nameof(TranspilerBridgeRuntime.Run))!);
        il.Emit(OpCodes.Ret);
        return type.CreateTypeInfo()!.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Static)!;
    }

    /// <summary>Every generated wrapper calls this: HarmonyX input to 0Harmony_UMM instructions, the mod's transpiler, and back.</summary>
    internal static IEnumerable<CodeInstruction> Run(int id, IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
    {
        Entry entry;
        lock (Gate) entry = Entries[id];

        // Materialised once: a null result replays it, and the caller's sequence can be single-pass.
        var source = AsList(instructions);
        var args = new object?[entry.Args.Length];
        IList? ummInstructions = null;
        for (var i = 0; i < entry.Args.Length; i++)
            args[i] = entry.Args[i] switch
            {
                ArgKind.Instructions => ummInstructions ??= ConvertAll(source, entry.From, entry.To),
                ArgKind.Generator => generator,
                _ => original,
            };

        object? result;
        try { result = entry.Transpiler.Invoke(null, args); }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"UMM transpiler '{entry.Name}' failed: {inner.GetType().Name}: {inner.Message}", inner);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"UMM transpiler '{entry.Name}' could not be invoked: {ex.GetType().Name}: {ex.Message}", ex);
        }

        // Null means "keep the original stream"; an empty sequence would delete the method body.
        if (result == null)
        {
            if (source == null) yield break;
            foreach (var instruction in source) yield return instruction;
            yield break;
        }

        if (result is not IEnumerable output)
            throw new InvalidOperationException($"UMM transpiler '{entry.Name}' returned '{result.GetType().FullName}', which is not an " +
                                                $"instruction sequence; expected an IEnumerable of '{entry.To.Type.FullName}'.");

        foreach (var item in output)
        {
            if (item == null) continue;
            if (!entry.To.Type.IsInstanceOfType(item))
                throw new InvalidOperationException($"UMM transpiler '{entry.Name}' produced an element of type " +
                                                    $"'{item.GetType().FullName}'; expected '{entry.To.Type.FullName}'.");
            yield return (CodeInstruction)Convert(item, entry.To, entry.From);
        }
    }

    static List<CodeInstruction>? AsList(IEnumerable<CodeInstruction>? source)
        => source == null ? null : source as List<CodeInstruction> ?? source.Where(i => i != null).ToList();

    static IList ConvertAll(IEnumerable<CodeInstruction>? source, InstructionShape from, InstructionShape to)
    {
        var list = to.NewList();
        if (source == null) return list;
        foreach (var instruction in source)
            if (instruction != null) list.Add(Convert(instruction, from, to));
        return list;
    }

    static object Convert(object source, InstructionShape from, InstructionShape to)
    {
        var target = to.New((OpCode)from.GetOpcode(source)!, from.GetOperand(source));
        CopyLabels(source, target, from, to);
        CopyBlocks(source, target, from, to);
        return target;
    }

    static void CopyLabels(object source, object target, InstructionShape from, InstructionShape to)
    {
        if (from.GetLabels == null || to.GetLabels == null || to.SetLabels == null || to.NewLabels == null) return;
        if (from.GetLabels(source) is not IEnumerable labels) return;
        if (to.GetLabels(target) is not IList list) to.SetLabels(target, list = to.NewLabels());
        foreach (var label in labels) list.Add(label);
    }

    static void CopyBlocks(object source, object target, InstructionShape from, InstructionShape to)
    {
        if (from.GetBlocks == null || to.GetBlocks == null || to.SetBlocks == null || to.NewBlocks == null) return;
        if (from.GetBlocks(source) is not IEnumerable blocks) return;
        var fromShape = BlockShapeOf(from);
        var toShape = BlockShapeOf(to);
        if (fromShape == null || toShape == null) return;
        if (to.GetBlocks(target) is not IList list) to.SetBlocks(target, list = to.NewBlocks());
        foreach (var block in blocks)
            if (ConvertBlock(block, fromShape, toShape) is { } converted) list.Add(converted);
    }

    static object? ConvertBlock(object? source, BlockShape from, BlockShape to)
    {
        if (source == null) return null;
        // Both runtimes build blocks through ExceptionBlock(ExceptionBlockType, Type): the catch type transfers as-is,
        // only the enum is re-parsed into the other assembly's type.
        var raw = from.GetKind(source);
        object? kind = null;
        if (raw == null || to.KindValues?.TryGetValue(raw.ToString(), out kind) != true || kind == null)
        {
            UmmBridge.Warn($"transpiler bridge: could not convert exception block '{raw ?? "?"}', block dropped");
            return null;
        }

        try
        {
            if (to.New != null) return to.New(kind, from.GetCatchType?.Invoke(source));
            var created = to.Create!();
            to.SetKind?.Invoke(created, kind);
            return created;
        }
        catch (Exception ex)
        {
            UmmBridge.Warn($"transpiler bridge: could not rebuild exception block '{raw}' ({ex.GetType().Name}: {ex.Message}), block dropped");
            return null;
        }
    }

    static InstructionShape ShapeOf(Type type)
    {
        lock (Gate)
        {
            if (Shapes.TryGetValue(type, out var shape)) return shape;

            // Reflection only discovers the shape; every per-instruction operation is a compiled delegate.
            var ctor = type.GetConstructor(new[] { typeof(OpCode), typeof(object) });
            var opcode = type.GetField("opcode");
            var operand = type.GetField("operand");
            var labels = type.GetField("labels");
            var blocks = type.GetField("blocks");
            if (ctor == null || opcode == null || operand == null)
                throw new InvalidOperationException($"Unsupported CodeInstruction type '{type.FullName}'");

            shape = new InstructionShape(type, labels, blocks, InstructionFactory(ctor), ListFactory(typeof(List<>).MakeGenericType(type))!,
                FieldGetter(opcode)!, FieldGetter(operand)!)
            {
                GetLabels = FieldGetter(labels),
                SetLabels = FieldSetter(labels),
                NewLabels = ListFactory(labels?.FieldType),
                GetBlocks = FieldGetter(blocks),
                SetBlocks = FieldSetter(blocks),
                NewBlocks = ListFactory(blocks?.FieldType),
            };
            if (labels != null && (shape.GetLabels == null || shape.SetLabels == null || shape.NewLabels == null))
                throw new InvalidOperationException($"Unsupported label storage on '{type.FullName}'");
            if (blocks != null && (shape.GetBlocks == null || shape.SetBlocks == null || shape.NewBlocks == null))
                throw new InvalidOperationException($"Unsupported exception block storage on '{type.FullName}'");
            return Shapes[type] = shape;
        }
    }

    static BlockShape? BlockShapeOf(InstructionShape shape)
    {
        var element = shape.Blocks is { FieldType.IsGenericType: true } blocks ? blocks.FieldType.GetGenericArguments()[0] : null;
        if (element == null) return null;

        lock (Gate)
        {
            if (BlockShapes.TryGetValue(element, out var cached)) return cached;
            var kind = element.GetField("blockType");
            var catchType = element.GetField("catchType");
            if (kind == null) throw new InvalidOperationException($"Unsupported exception block type '{element.FullName}'");

            // Prefer the (blockType, catchType) ctor, then the enum-only one.
            ConstructorInfo? ctor = null;
            foreach (var candidate in element.GetConstructors())
            {
                var parameters = candidate.GetParameters();
                if (parameters.Length < 1 || parameters[0].ParameterType != kind.FieldType) continue;
                ctor ??= candidate;
                if (parameters.Length >= 2) { ctor = candidate; break; }
            }

            var block = new BlockShape(FieldGetter(kind)!, EnumValues(kind))
            {
                New = BlockFactory(ctor),
                Create = ObjectFactory(element),
                GetCatchType = FieldGetter(catchType),
                SetKind = FieldSetter(kind),
            };
            if (block.New == null && block.Create == null)
                throw new InvalidOperationException($"Unsupported exception block constructor on '{element.FullName}'");
            return BlockShapes[element] = block;
        }
    }

    // Compiled accessors: a transpiler over a 200-instruction method does thousands of gets and sets.

    static Func<OpCode, object?, object> InstructionFactory(ConstructorInfo ctor)
    {
        var parameters = ctor.GetParameters();
        var opcode = Expression.Parameter(typeof(OpCode), "opcode");
        var operand = Expression.Parameter(typeof(object), "operand");
        var body = Expression.New(ctor, Expression.Convert(opcode, parameters[0].ParameterType), Expression.Convert(operand, parameters[1].ParameterType));
        return Expression.Lambda<Func<OpCode, object?, object>>(Expression.Convert(body, typeof(object)), opcode, operand).Compile();
    }

    static Func<object, object?, object>? BlockFactory(ConstructorInfo? ctor)
    {
        if (ctor == null) return null;
        var parameters = ctor.GetParameters();
        var kind = Expression.Parameter(typeof(object), "kind");
        var catchType = Expression.Parameter(typeof(object), "catchType");
        Expression body = parameters.Length >= 2
            ? Expression.New(ctor, Expression.Convert(kind, parameters[0].ParameterType), Expression.Convert(catchType, parameters[1].ParameterType))
            : Expression.New(ctor, Expression.Convert(kind, parameters[0].ParameterType));
        return Expression.Lambda<Func<object, object?, object>>(Expression.Convert(body, typeof(object)), kind, catchType).Compile();
    }

    static Func<object>? ObjectFactory(Type type)
    {
        var ctor = type.GetConstructor(Type.EmptyTypes);
        return ctor == null ? null : Expression.Lambda<Func<object>>(Expression.Convert(Expression.New(ctor), typeof(object))).Compile();
    }

    static Func<object, object?>? FieldGetter(FieldInfo? field)
    {
        if (field == null) return null;
        var target = Expression.Parameter(typeof(object), "target");
        var instance = field.IsStatic ? null : Expression.Convert(target, field.DeclaringType!);
        return Expression.Lambda<Func<object, object?>>(Expression.Convert(Expression.Field(instance, field), typeof(object)), target).Compile();
    }

    static Action<object, object?>? FieldSetter(FieldInfo? field)
    {
        if (field == null || field.IsInitOnly) return null;
        var target = Expression.Parameter(typeof(object), "target");
        var value = Expression.Parameter(typeof(object), "value");
        var instance = field.IsStatic ? null : Expression.Convert(target, field.DeclaringType!);
        var body = Expression.Assign(Expression.Field(instance, field), Expression.Convert(value, field.FieldType));
        return Expression.Lambda<Action<object, object?>>(body, target, value).Compile();
    }

    static Func<IList>? ListFactory(Type? fieldType)
    {
        if (fieldType is not { IsGenericType: true }) return null;
        var ctor = typeof(List<>).MakeGenericType(fieldType.GetGenericArguments()[0]).GetConstructor(Type.EmptyTypes);
        return ctor == null ? null : Expression.Lambda<Func<IList>>(Expression.Convert(Expression.New(ctor), typeof(IList))).Compile();
    }

    static Dictionary<string, object> EnumValues(FieldInfo kind)
    {
        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var value in Enum.GetValues(kind.FieldType)) map[value.ToString()!] = value;
        return map;
    }

    enum ArgKind { Instructions, Generator, Original }

    sealed record Entry(MethodInfo Transpiler, ArgKind[] Args, InstructionShape From, InstructionShape To, string Name);

    sealed record InstructionShape(Type Type, FieldInfo? Labels, FieldInfo? Blocks, Func<OpCode, object?, object> New, Func<IList> NewList,
        Func<object, object?> GetOpcode, Func<object, object?> GetOperand)
    {
        public Func<object, object?>? GetLabels;
        public Action<object, object?>? SetLabels;
        public Func<IList>? NewLabels;
        public Func<object, object?>? GetBlocks;
        public Action<object, object?>? SetBlocks;
        public Func<IList>? NewBlocks;
    }

    sealed record BlockShape(Func<object, object?> GetKind, Dictionary<string, object>? KindValues)
    {
        public Func<object, object?, object>? New;
        public Func<object>? Create;
        public Func<object, object?>? GetCatchType;
        public Action<object, object?>? SetKind;
    }
}

/// <summary>
/// What the generated transpiler wrappers call: they live in a dynamic assembly, outside Celestine.Core's internals.
/// Not for mods.
/// </summary>
public static class TranspilerBridgeRuntime
{
    public static IEnumerable<CodeInstruction> Run(int id, IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        => TranspilerBridge.Run(id, instructions, generator, original);
}
