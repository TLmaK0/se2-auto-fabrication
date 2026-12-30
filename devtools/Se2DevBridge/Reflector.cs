using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Se2DevBridge;

/// <summary>The reflection ops. Every public method here runs on the game thread.</summary>
internal sealed class Reflector(Codec codec)
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const int MaxTypes = 200;

    public JsonNode FindTypes(JsonElement req)
    {
        var pattern = Str(req, "pattern");
        var result = new JsonArray();
        foreach (var type in TypeResolver.AllTypes())
        {
            var name = type.FullName;
            if (name is null || !name.Contains(pattern, StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(name);
            if (result.Count >= MaxTypes) break;
        }
        return result;
    }

    public JsonNode Members(JsonElement req)
    {
        var type = TypeResolver.Resolve(Str(req, "type"));
        var pattern = req.TryGetProperty("pattern", out var p) ? p.GetString() ?? "" : "";
        var result = new JsonArray();
        foreach (var (member, _) in Walk(type))
        {
            if (member is Type) continue; // nested types are found with find_types
            if (pattern.Length > 0 && !member.Name.Contains(pattern, StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(new JsonObject
            {
                ["kind"] = Kind(member),
                ["name"] = member.Name,
                ["static"] = IsStatic(member),
                ["access"] = Access(member),
                ["declaring_type"] = member.DeclaringType?.FullName,
                ["signature"] = Signature(member),
            });
        }
        return result;
    }

    public JsonNode? Get(JsonElement req)
    {
        var (type, instance) = Target(req);
        var name = Str(req, "member");
        var isStatic = instance is null;

        if (req.TryGetProperty("index", out var indexJson) && indexJson.ValueKind != JsonValueKind.Null)
        {
            var index = Args(indexJson.ValueKind == JsonValueKind.Array ? indexJson.EnumerateArray() : [indexJson]);
            var getters = Walk(type)
                .Where(m => m.Member is PropertyInfo pi && pi.Name == name && pi.GetIndexParameters().Length > 0)
                .Select(m => (Method: (MethodBase?)((PropertyInfo)m.Member).GetGetMethod(true), m.Depth))
                .Where(m => m.Method is not null && m.Method.IsStatic == isStatic)
                .Select(m => (m.Method!, m.Depth));
            var (getter, values) = Pick(getters, index, $"indexer {type.FullName}.{name}");
            return codec.Encode(Call(getter, instance, values));
        }

        var member = FindFieldOrProperty(type, name, isStatic);
        return codec.Encode(member switch
        {
            FieldInfo f => f.GetValue(instance),
            PropertyInfo pi => Call(pi.GetGetMethod(true) ?? throw new MissingMethodException($"{name} has no getter"), instance, []),
            _ => null,
        });
    }

    public JsonNode? Set(JsonElement req)
    {
        var (type, instance) = Target(req);
        var name = Str(req, "member");
        if (!req.TryGetProperty("value", out var valueJson)) throw new ArgumentException("missing \"value\"");
        var arg = codec.Parse(valueJson);
        var member = FindFieldOrProperty(type, name, instance is null);
        var memberType = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
        if (!Codec.TryConvert(arg, memberType, out var value, out _))
            throw new ArgumentException($"cannot convert {valueJson.GetRawText()} to {TypeName(memberType)}");

        if (member is FieldInfo field) field.SetValue(instance, value);
        else Call(((PropertyInfo)member).GetSetMethod(true) ?? throw new MissingMethodException($"{name} has no setter"), instance, [value]);
        return null;
    }

    public JsonNode? Invoke(JsonElement req)
    {
        var (type, instance) = Target(req);
        var name = Str(req, "member");
        var args = Args(req.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : []);
        var generic = req.TryGetProperty("generic", out var g) && g.ValueKind == JsonValueKind.Array
            ? g.EnumerateArray().Select(x => TypeResolver.Resolve(x.GetString() ?? "")).ToArray()
            : [];
        var isStatic = instance is null;

        var candidates = new List<(MethodBase, int)>();
        foreach (var (member, depth) in Walk(type))
        {
            if (member is not MethodInfo method || method.Name != name || method.IsStatic != isStatic) continue;
            if (generic.Length == 0)
            {
                if (!method.ContainsGenericParameters) candidates.Add((method, depth));
            }
            else if (method.IsGenericMethodDefinition && method.GetGenericArguments().Length == generic.Length)
            {
                try { candidates.Add((method.MakeGenericMethod(generic), depth)); }
                catch (ArgumentException) { /* constraints not met: not a candidate */ }
            }
        }

        var (picked, values) = Pick(candidates, args, $"{(isStatic ? "static" : "instance")} method {type.FullName}.{name}");
        var result = Call(picked, instance, values);
        return WithByRef(picked, result, values);
    }

    public JsonNode? New(JsonElement req)
    {
        var type = TypeResolver.Resolve(Str(req, "type"));
        var args = Args(req.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : []);
        if (args.Length == 0 && type.IsValueType) return codec.Encode(Activator.CreateInstance(type));

        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Select(c => ((MethodBase)c, 0));
        var (ctor, values) = Pick(ctors, args, $"constructor of {type.FullName}");
        try
        {
            return codec.Encode(((ConstructorInfo)ctor).Invoke(values));
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(e.InnerException);
            throw;
        }
    }

    public JsonNode Release(JsonElement req)
    {
        var released = 0;
        if (req.TryGetProperty("refs", out var refs) && refs.ValueKind == JsonValueKind.Array)
            foreach (var r in refs.EnumerateArray())
                if (codec.Handles.Release(r.GetInt32())) released++;
        return released;
    }

    public JsonNode ReleaseAll() => codec.Handles.ReleaseAll();

    // ---- await --------------------------------------------------------------------------------

    /// <summary>
    /// Starts awaiting the object behind {"ref"} with the C# await pattern, the same one the compiler uses:
    /// GetAwaiter(), IsCompleted, OnCompleted(Action), GetResult(). That covers System Task / ValueTask and
    /// the game's Keen.VRage.Library.Threading.Task / Task&lt;T&gt; (structs whose TaskAwaiter has exactly
    /// these members). Returns the encoded result when already complete, or a Task that completes later.
    /// </summary>
    public object? StartAwait(JsonElement req)
    {
        if (!req.TryGetProperty("ref", out var r)) throw new ArgumentException("missing \"ref\"");
        var awaitable = codec.Handles.Get(r.GetInt32());
        var getAwaiter = awaitable.GetType().GetMethod("GetAwaiter", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
            ?? throw new ArgumentException($"{awaitable.GetType().FullName} has no GetAwaiter()");
        var awaiter = Call(getAwaiter, awaitable, [])
            ?? throw new InvalidOperationException("GetAwaiter() returned null");
        var awaiterType = awaiter.GetType();
        var isCompleted = awaiterType.GetProperty("IsCompleted", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new ArgumentException($"{awaiterType.FullName} has no IsCompleted");
        var getResult = awaiterType.GetMethod("GetResult", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
            ?? throw new ArgumentException($"{awaiterType.FullName} has no GetResult()");
        var onCompleted = awaiterType.GetMethod("OnCompleted", BindingFlags.Public | BindingFlags.Instance, [typeof(Action)])
            ?? throw new ArgumentException($"{awaiterType.FullName} has no OnCompleted(Action)");

        if ((bool)isCompleted.GetValue(awaiter)!) return codec.Encode(Call(getResult, awaiter, []));

        var pending = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Call(onCompleted, awaiter, [(Action)(() => Completed(awaiter, getResult, pending))]);
        return pending.Task;
    }

    private void Completed(object awaiter, MethodInfo getResult, TaskCompletionSource<JsonNode?> pending)
    {
        // GetResult runs right in the continuation, as compiler-generated code does: the game pools its
        // tasks, so the result is taken before anything else can recycle it. Encoding (ToString, handles)
        // goes back to the game thread.
        try
        {
            var result = Call(getResult, awaiter, []);
            if (pending.Task.IsCompleted) return;
            GameThread.Post(() =>
            {
                try { pending.TrySetResult(codec.Encode(result)); }
                catch (Exception e) { pending.TrySetException(e); }
            });
        }
        catch (Exception e)
        {
            pending.TrySetException(e);
        }
    }

    // ---- helpers ------------------------------------------------------------------------------

    private static string Str(JsonElement req, string name) =>
        req.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!
            : throw new ArgumentException($"missing string \"{name}\"");

    private Arg[] Args(IEnumerable<JsonElement> args) => args.Select(codec.Parse).ToArray();

    /// <summary>{"target":{"type":"Full.Name"}} for static access or {"target":{"ref":n}} for an instance.</summary>
    private (Type Type, object? Instance) Target(JsonElement req)
    {
        if (!req.TryGetProperty("target", out var target) || target.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("missing \"target\": {\"type\":...} or {\"ref\":n}");
        if (target.TryGetProperty("ref", out var r))
        {
            var instance = codec.Handles.Get(r.GetInt32());
            return (instance.GetType(), instance);
        }
        if (target.TryGetProperty("type", out var t)) return (TypeResolver.Resolve(t.GetString() ?? ""), null);
        throw new ArgumentException("target needs \"type\" or \"ref\"");
    }

    /// <summary>Members of the type and every base type (private ones included), with depth 0 = most derived.
    /// Interfaces add their inherited interfaces.</summary>
    private static IEnumerable<(MemberInfo Member, int Depth)> Walk(Type type)
    {
        var depth = 0;
        for (var current = type; current is not null; current = current.BaseType, depth++)
            foreach (var member in current.GetMembers(All))
                yield return (member, depth);
        if (type.IsInterface)
            foreach (var parent in type.GetInterfaces())
                foreach (var member in parent.GetMembers(All))
                    yield return (member, 1);
    }

    private static MemberInfo FindFieldOrProperty(Type type, string name, bool isStatic)
    {
        foreach (var (member, _) in Walk(type))
        {
            if (member.Name != name) continue;
            if (member is FieldInfo f && f.IsStatic == isStatic) return f;
            if (member is PropertyInfo p && p.GetIndexParameters().Length == 0 && IsStatic(p) == isStatic) return p;
        }
        throw new MissingMemberException($"no {(isStatic ? "static" : "instance")} field or property {name} on {type.FullName}");
    }

    /// <summary>Overload resolution by argument count and convertibility; ties go to the most derived type.</summary>
    private static (MethodBase Method, object?[] Values) Pick(IEnumerable<(MethodBase Method, int Depth)> candidates, Arg[] args, string what)
    {
        (MethodBase Method, object?[] Values, int Score, int Depth)? best = null;
        var tied = new List<MethodBase>();
        var seen = 0;
        foreach (var (method, depth) in candidates)
        {
            seen++;
            var parameters = method.GetParameters();
            if (args.Length > parameters.Length || parameters.Skip(args.Length).Any(p => !p.IsOptional)) continue;

            var values = new object?[parameters.Length];
            var score = 0;
            var ok = true;
            for (var i = 0; i < args.Length && ok; i++)
            {
                ok = Codec.TryConvert(args[i], parameters[i].ParameterType, out values[i], out var s);
                score += s;
            }
            if (!ok) continue;
            for (var i = args.Length; i < parameters.Length; i++) values[i] = Type.Missing; // the parameter's default

            if (best is null || score < best.Value.Score || (score == best.Value.Score && depth < best.Value.Depth))
            {
                best = (method, values, score, depth);
                tied.Clear();
            }
            else if (score == best.Value.Score && depth == best.Value.Depth)
            {
                tied.Add(method);
            }
        }

        if (best is null)
            throw new MissingMethodException(seen == 0 ? $"no {what}" : $"no {what} accepts these {args.Length} argument(s) ({seen} candidate(s))");
        if (tied.Count > 0)
            throw new AmbiguousMatchException($"{what} is ambiguous: {string.Join(" | ", tied.Prepend(best.Value.Method).Select(Signature))}");
        return (best.Value.Method, best.Value.Values);
    }

    private static object? Call(MethodBase method, object? instance, object?[] values)
    {
        try
        {
            return method.Invoke(instance, values);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(e.InnerException);
            throw;
        }
    }

    /// <summary>A method with ref/out parameters answers {"return":..,"byref":[..one per parameter, null when not by-ref]}.</summary>
    private JsonNode? WithByRef(MethodBase method, object? result, object?[] values)
    {
        var parameters = method.GetParameters();
        if (!parameters.Any(p => p.ParameterType.IsByRef)) return codec.Encode(result);
        var byRef = new JsonArray();
        for (var i = 0; i < parameters.Length; i++)
            byRef.Add(parameters[i].ParameterType.IsByRef ? codec.Encode(values[i]) : null);
        return new JsonObject { ["return"] = codec.Encode(result), ["byref"] = byRef };
    }

    // ---- description ----------------------------------------------------------------------------

    private static string Kind(MemberInfo m) => m.MemberType switch
    {
        MemberTypes.Field => "field",
        MemberTypes.Property => "property",
        MemberTypes.Method => "method",
        MemberTypes.Event => "event",
        MemberTypes.Constructor => "constructor",
        _ => m.MemberType.ToString().ToLowerInvariant(),
    };

    private static MethodBase? Accessor(MemberInfo m) => m switch
    {
        MethodBase b => b,
        PropertyInfo p => p.GetGetMethod(true) ?? p.GetSetMethod(true),
        EventInfo e => e.GetAddMethod(true),
        _ => null,
    };

    private static bool IsStatic(MemberInfo m) => m is FieldInfo f ? f.IsStatic : Accessor(m)?.IsStatic ?? false;

    private static string Access(MemberInfo m)
    {
        if (m is FieldInfo f)
            return f.IsPublic ? "public" : f.IsPrivate ? "private" : f.IsFamily ? "protected" : f.IsAssembly ? "internal"
                : f.IsFamilyOrAssembly ? "protected internal" : "private protected";
        if (m is PropertyInfo p)
        {
            // The most accessible accessor.
            var accessors = new[] { p.GetGetMethod(true), p.GetSetMethod(true) }.Where(a => a is not null).Select(a => Access(a!));
            return accessors.OrderBy(a => Array.IndexOf(Order, a)).FirstOrDefault() ?? "private";
        }
        var b = Accessor(m);
        if (b is null) return "public";
        return b.IsPublic ? "public" : b.IsPrivate ? "private" : b.IsFamily ? "protected" : b.IsAssembly ? "internal"
            : b.IsFamilyOrAssembly ? "protected internal" : "private protected";
    }

    private static readonly string[] Order = ["public", "protected internal", "internal", "protected", "private protected", "private"];

    private static string Signature(MemberInfo m)
    {
        var sb = new StringBuilder();
        sb.Append(Access(m)).Append(' ');
        if (IsStatic(m)) sb.Append("static ");
        switch (m)
        {
            case FieldInfo f:
                if (f.IsLiteral) sb.Append("const ");
                else if (f.IsInitOnly) sb.Append("readonly ");
                sb.Append(TypeName(f.FieldType)).Append(' ').Append(f.Name);
                break;
            case PropertyInfo p:
                sb.Append(TypeName(p.PropertyType)).Append(' ').Append(p.Name);
                var index = p.GetIndexParameters();
                if (index.Length > 0) sb.Append('[').Append(Parameters(index)).Append(']');
                sb.Append(" {");
                if (p.GetGetMethod(true) is { } get) sb.Append(' ').Append(Access(get)).Append(" get;");
                if (p.GetSetMethod(true) is { } set) sb.Append(' ').Append(Access(set)).Append(" set;");
                sb.Append(" }");
                break;
            case EventInfo e:
                sb.Append("event ").Append(e.EventHandlerType is null ? "?" : TypeName(e.EventHandlerType)).Append(' ').Append(e.Name);
                break;
            case ConstructorInfo c:
                sb.Append(c.Name).Append('(').Append(Parameters(c.GetParameters())).Append(')');
                break;
            case MethodInfo mi:
                if (mi.IsAbstract) sb.Append("abstract ");
                else if (mi.IsVirtual && !mi.IsFinal) sb.Append("virtual ");
                sb.Append(TypeName(mi.ReturnType)).Append(' ').Append(mi.Name);
                if (mi.IsGenericMethod) sb.Append('<').Append(string.Join(", ", mi.GetGenericArguments().Select(TypeName))).Append('>');
                sb.Append('(').Append(Parameters(mi.GetParameters())).Append(')');
                break;
            default:
                sb.Append(m.Name);
                break;
        }
        return sb.ToString();
    }

    private static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(p =>
    {
        var prefix = p.ParameterType.IsByRef ? p.IsOut ? "out " : p.IsIn ? "in " : "ref " : "";
        var suffix = p.HasDefaultValue ? $" = {p.DefaultValue ?? "null"}" : p.IsOptional ? " = ?" : "";
        return $"{prefix}{TypeName(p.ParameterType)} {p.Name}{suffix}";
    }));

    /// <summary>C#-like full name: System.Collections.Generic.List&lt;System.Int32&gt;.</summary>
    private static string TypeName(Type t)
    {
        if (t.IsByRef || t.IsPointer)
            return TypeName(t.GetElementType()!) + (t.IsPointer ? "*" : "");
        if (t.IsArray)
            return TypeName(t.GetElementType()!) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        if (t.IsGenericParameter) return t.Name;
        if (t.IsGenericType)
        {
            var definition = t.GetGenericTypeDefinition();
            var name = definition.FullName ?? definition.Name;
            var tick = name.IndexOf('`');
            if (tick >= 0) name = name[..tick] + StripArity(name[tick..]);
            return name + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">";
        }
        return t.FullName ?? t.Name;
    }

    private static string StripArity(string rest)
    {
        // "`1+Inner`2" -> "+Inner"
        var sb = new StringBuilder();
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == '`')
            {
                while (i + 1 < rest.Length && char.IsDigit(rest[i + 1])) i++;
                continue;
            }
            sb.Append(rest[i]);
        }
        return sb.ToString();
    }
}
