using System.Reflection;

namespace Se2DevBridge;

/// <summary>Finds a type by full name across every loaded assembly. Accepts generic syntax such as
/// System.Collections.Generic.List`1[[System.String]] and nested types as Outer+Inner.</summary>
internal static class TypeResolver
{
    public static Type Resolve(string name) =>
        TryResolve(name) ?? throw new TypeLoadException($"type not found in any loaded assembly: {name}");

    public static Type? TryResolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Type.GetType(name, ResolveAssembly, ResolveType, throwOnError: false);
    }

    private static Assembly? ResolveAssembly(AssemblyName name) =>
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name.Name);

    private static Type? ResolveType(Assembly? assembly, string name, bool ignoreCase)
    {
        if (assembly is not null) return assembly.GetType(name, false, ignoreCase);
        foreach (var candidate in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = candidate.GetType(name, false, ignoreCase);
            if (type is not null) return type;
        }
        return null;
    }

    /// <summary>Every type of every loaded assembly; assemblies that fail to load some types give the rest.</summary>
    public static IEnumerable<Type> AllTypes()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var type in types)
                if (type is not null) yield return type;
        }
    }
}
