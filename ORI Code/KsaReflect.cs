using System.Reflection;
using KSA;

namespace PentARA;

/// <summary>
/// The game calls the test bridge makes, found by name at run time instead of compiled in.
/// <para>KSA changes its API often, and these calls are only needed for testing. A renamed method then
/// turns one bridge command into a refusal that names what is missing, instead of stopping the whole mod
/// from building or loading.</para>
/// </summary>
internal static class KsaReflect
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static readonly Assembly Game = typeof(Universe).Assembly;

    /// <summary>A type from the game, by its name with or without the KSA namespace.</summary>
    public static Type GameType(string name)
    {
        var type = Game.GetType("KSA." + name) ?? Game.GetType(name);
        if (type != null) return type;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(name) ?? assembly.GetType("KSA." + name);
            if (type != null) return type;
        }
        throw new MissingMemberException($"the game has no type {name}");
    }

    /// <summary>A property or field. Pass a null target for a static one.</summary>
    public static object? Get(object? target, Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
        {
            var property = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
            if (property != null) return property.GetValue(target);
            var field = t.GetField(name, Any | BindingFlags.DeclaredOnly);
            if (field != null) return field.GetValue(target);
        }
        throw new MissingMemberException($"{type.Name} has no {name}");
    }

    public static object? Get(object target, string name) => Get(target, target.GetType(), name);

    public static object? GetStatic(string typeName, string name) => Get(null, GameType(typeName), name);

    /// <summary>Calls the method with this name whose parameters fit the arguments. A null target calls a static one.</summary>
    public static object? Call(object? target, Type type, string name, params object?[] args)
    {
        foreach (var method in type.GetMethods(Any))
        {
            if (method.Name != name || method.IsStatic != (target == null)) continue;
            var parameters = method.GetParameters();
            if (parameters.Length != args.Length || !Fits(parameters, args)) continue;
            return method.Invoke(target, args);
        }
        throw new MissingMethodException($"{type.Name} has no {name} taking {args.Length} argument(s) of these types");
    }

    public static object? Call(object target, string name, params object?[] args) => Call(target, target.GetType(), name, args);

    public static object? CallStatic(string typeName, string name, params object?[] args) => Call(null, GameType(typeName), name, args);

    private static bool Fits(ParameterInfo[] parameters, object?[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var wanted = parameters[i].ParameterType;
            if (wanted.IsByRef) return false;
            if (args[i] == null)
            {
                if (wanted.IsValueType && Nullable.GetUnderlyingType(wanted) == null) return false;
            }
            else if (!wanted.IsInstanceOfType(args[i])) return false;
        }
        return true;
    }

    /// <summary>
    /// Presses or releases one of a vehicle's controls, the way a key does (<c>Vehicle.ProcessInput</c>).
    /// The enum types are read off the method itself, so the bridge needs no reference to the input library.
    /// </summary>
    public static void Press(Vehicle vehicle, string action, bool down)
    {
        foreach (var method in typeof(Vehicle).GetMethods(Any))
        {
            if (method.Name != "ProcessInput" || method.IsStatic) continue;
            var parameters = method.GetParameters();
            if (parameters.Length < 2 || !parameters[0].ParameterType.IsEnum || !parameters[1].ParameterType.IsEnum) continue;

            var args = new object?[parameters.Length];
            args[0] = Enum.Parse(parameters[0].ParameterType, action);
            args[1] = Enum.Parse(parameters[1].ParameterType, down ? "Press" : "Release");
            for (var i = 2; i < parameters.Length; i++)
                args[i] = parameters[i].ParameterType.IsValueType ? Activator.CreateInstance(parameters[i].ParameterType) : null;
            method.Invoke(vehicle, args);
            return;
        }
        throw new MissingMethodException("Vehicle has no ProcessInput(action, key action, ...)");
    }

    /// <summary>A number from whatever the game returned: a plain number, or a wrapper such as SimSpeed.</summary>
    public static double Number(object? value)
    {
        switch (value)
        {
            case null: return double.NaN;
            case double d: return d;
            case float f: return f;
            case int i: return i;
            case long l: return l;
            case bool b: return b ? 1 : 0;
        }

        var type = value.GetType();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if ((method.Name == "op_Implicit" || method.Name == "op_Explicit") && method.ReturnType == typeof(double)
                && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == type)
                return (double)method.Invoke(null, new[] { value })!;
        }
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            if (field.FieldType == typeof(double)) return (double)field.GetValue(value)!;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (property.PropertyType == typeof(double) && property.GetIndexParameters().Length == 0) return (double)property.GetValue(value)!;

        return value is IConvertible c ? c.ToDouble(System.Globalization.CultureInfo.InvariantCulture) : double.NaN;
    }
}
