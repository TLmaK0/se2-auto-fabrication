using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Se2DevBridge;

/// <summary>Handle table: objects the client refers to as {"ref":n}. The same reference object always gets the same n.</summary>
internal sealed class Handles
{
    private readonly object _lock = new();
    private readonly Dictionary<int, object> _byId = [];
    private readonly Dictionary<object, int> _byObject = new(ReferenceEqualityComparer.Instance);
    private int _next;

    public int Add(object value)
    {
        lock (_lock)
        {
            if (_byObject.TryGetValue(value, out var id)) return id;
            id = ++_next;
            _byId[id] = value;
            _byObject[value] = id;
            return id;
        }
    }

    public object Get(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var value) ? value : throw new KeyNotFoundException($"no handle {id} (released?)");
    }

    public bool Release(int id)
    {
        lock (_lock)
        {
            if (!_byId.Remove(id, out var value)) return false;
            _byObject.Remove(value);
            return true;
        }
    }

    public int ReleaseAll()
    {
        lock (_lock)
        {
            var count = _byId.Count;
            _byId.Clear();
            _byObject.Clear();
            return count;
        }
    }
}

/// <summary>An argument as the client sent it, before it is converted to a parameter type.</summary>
internal readonly record struct Arg(Arg.Kinds Kind, JsonElement Json, object? Value)
{
    public enum Kinds { Null, Bool, Number, String, Object }
}

/// <summary>Encodes results to JSON and decodes JSON arguments. Call it on the game thread.</summary>
internal sealed class Codec(Handles handles)
{
    private const int MaxStr = 300;
    private const int MaxItems = 50;
    private const int MaxCount = 100_000;

    public Handles Handles { get; } = handles;

    public JsonNode? Encode(object? value) => Encode(value, summarize: true);

    private JsonNode? Encode(object? value, bool summarize)
    {
        if (value is null) return null;
        if (TryPrimitive(value, out var primitive)) return primitive;

        var type = value.GetType();
        var node = new JsonObject
        {
            ["ref"] = Handles.Add(value),
            ["type"] = type.FullName ?? type.Name,
            ["str"] = SafeToString(value),
        };
        // Items are encoded without their own summary, so one result stays bounded.
        if (summarize && value is IEnumerable sequence) Summarize(sequence, node);
        return node;
    }

    private void Summarize(IEnumerable sequence, JsonObject node)
    {
        var items = new JsonArray();
        var count = 0;
        var known = sequence is ICollection collection ? collection.Count : -1;
        try
        {
            foreach (var item in sequence)
            {
                if (count < MaxItems) items.Add(Encode(item, summarize: false));
                count++;
                if (known >= 0 && count >= MaxItems) break;
                if (count >= MaxCount)
                {
                    node["count_capped"] = true;
                    break;
                }
            }
        }
        catch (Exception e)
        {
            node["enumerate_error"] = $"{e.GetType().FullName}: {e.Message}";
        }
        node["count"] = known >= 0 ? known : count;
        node["items"] = items;
    }

    private static string SafeToString(object value)
    {
        string? text;
        try
        {
            text = value.ToString();
        }
        catch (Exception e)
        {
            text = $"<ToString threw {e.GetType().FullName}>";
        }
        text ??= "";
        return text.Length <= MaxStr ? text : text[..MaxStr];
    }

    private static bool TryPrimitive(object value, out JsonNode? node)
    {
        node = value switch
        {
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            char c => JsonValue.Create(c.ToString()),
            Guid g => JsonValue.Create(g.ToString()),
            Enum e => JsonValue.Create(e.ToString()),
            sbyte n => JsonValue.Create(n),
            byte n => JsonValue.Create(n),
            short n => JsonValue.Create(n),
            ushort n => JsonValue.Create(n),
            int n => JsonValue.Create(n),
            uint n => JsonValue.Create(n),
            long n => JsonValue.Create(n),
            ulong n => JsonValue.Create(n),
            decimal n => JsonValue.Create(n),
            // JSON has no NaN or Infinity: those go out as strings.
            double n => double.IsFinite(n) ? JsonValue.Create(n) : JsonValue.Create(n.ToString(CultureInfo.InvariantCulture)),
            float n => float.IsFinite(n) ? JsonValue.Create(n) : JsonValue.Create(n.ToString(CultureInfo.InvariantCulture)),
            _ => null,
        };
        return node is not null;
    }

    /// <summary>Reads one argument: a JSON primitive, null, {"ref"}, {"guid"}, {"enum","value"} or {"type"}.</summary>
    public Arg Parse(JsonElement json)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return new Arg(Arg.Kinds.Null, json, null);
            case JsonValueKind.True:
            case JsonValueKind.False:
                return new Arg(Arg.Kinds.Bool, json, json.GetBoolean());
            case JsonValueKind.Number:
                return new Arg(Arg.Kinds.Number, json, null);
            case JsonValueKind.String:
                return new Arg(Arg.Kinds.String, json, json.GetString());
            case JsonValueKind.Object:
                if (json.TryGetProperty("ref", out var r)) return new Arg(Arg.Kinds.Object, json, Handles.Get(r.GetInt32()));
                if (json.TryGetProperty("guid", out var g)) return new Arg(Arg.Kinds.Object, json, Guid.Parse(g.GetString() ?? ""));
                if (json.TryGetProperty("enum", out var e))
                {
                    var enumType = TypeResolver.Resolve(e.GetString() ?? "");
                    if (!enumType.IsEnum) throw new ArgumentException($"{enumType.FullName} is not an enum");
                    var name = json.TryGetProperty("value", out var v) ? v.GetString() : null;
                    return new Arg(Arg.Kinds.Object, json, Enum.Parse(enumType, name ?? throw new ArgumentException("enum argument without \"value\"")));
                }
                if (json.TryGetProperty("type", out var t)) return new Arg(Arg.Kinds.Object, json, TypeResolver.Resolve(t.GetString() ?? ""));
                break;
        }
        throw new ArgumentException($"unsupported argument: {json.GetRawText()}");
    }

    /// <summary>
    /// Converts <paramref name="arg"/> to <paramref name="target"/>. Lower score is a better match:
    /// 0 exact, 1-2 a conversion, 3 only through object or an interface.
    /// </summary>
    public static bool TryConvert(Arg arg, Type target, out object? value, out int score)
    {
        value = null;
        score = 0;
        if (target.IsByRef)
        {
            target = target.GetElementType()!;
            // null for a ref/out parameter means "start from default"; the value comes back in "byref".
            if (arg.Kind == Arg.Kinds.Null)
            {
                value = target.IsValueType ? Activator.CreateInstance(target) : null;
                return true;
            }
        }
        var nullable = Nullable.GetUnderlyingType(target);
        var type = nullable ?? target;
        var isObject = target == typeof(object);

        switch (arg.Kind)
        {
            case Arg.Kinds.Null:
                if (target.IsValueType && nullable is null) return false;
                score = isObject ? 1 : 0;
                return true;

            case Arg.Kinds.Object:
                value = arg.Value;
                if (value!.GetType() == type) return true;
                score = isObject ? 3 : 1;
                return type.IsInstanceOfType(value);

            case Arg.Kinds.Bool:
                value = arg.Value;
                if (type == typeof(bool)) return true;
                score = 3;
                return target.IsInstanceOfType(value);

            case Arg.Kinds.String:
                var s = (string)arg.Value!;
                value = s;
                if (type == typeof(string)) return true;
                score = 1;
                if (type == typeof(char) && s.Length == 1) { value = s[0]; return true; }
                if (type.IsEnum && Enum.TryParse(type, s, out var parsed)) { value = parsed; return true; }
                if (type == typeof(Guid) && Guid.TryParse(s, out var guid)) { value = guid; return true; }
                if (type == typeof(Type)) { value = TypeResolver.TryResolve(s); return value is not null; }
                value = s;
                score = 3;
                return target.IsInstanceOfType(s);

            case Arg.Kinds.Number:
                return TryNumber(arg.Json, type, target, out value, out score);
        }
        return false;
    }

    private static bool TryNumber(JsonElement json, Type type, Type target, out object? value, out int score)
    {
        value = null;
        score = 1;
        var integral = json.TryGetInt64(out var l);
        var unsigned = !integral && json.TryGetUInt64(out var ul) ? ul : (ulong?)null;
        try
        {
            if (type.IsEnum)
            {
                if (!integral) return false;
                value = Enum.ToObject(type, l);
                score = 2;
                return true;
            }
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32
                    or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64:
                    if (!integral && unsigned is null) return false;
                    value = Convert.ChangeType(integral ? l : unsigned!.Value, type, CultureInfo.InvariantCulture);
                    score = type == typeof(int) ? 0 : type == typeof(long) ? 1 : 2;
                    return true;
                case TypeCode.Double:
                    value = json.GetDouble();
                    score = integral ? 2 : 0;
                    return true;
                case TypeCode.Single:
                    value = (float)json.GetDouble();
                    score = 2;
                    return true;
                case TypeCode.Decimal:
                    if (!json.TryGetDecimal(out var d)) return false;
                    value = d;
                    score = 2;
                    return true;
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        // Only through object, ValueType or an interface such as IComparable.
        value = integral ? l : unsigned is not null ? unsigned.Value : json.GetDouble();
        score = 3;
        return target.IsInstanceOfType(value);
    }
}
