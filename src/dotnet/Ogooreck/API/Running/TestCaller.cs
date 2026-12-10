using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ogooreck.API;

internal readonly record struct TestCaller(string Test, string File, int Line)
{
    private static readonly (string Type, string Current, string[] ClassPath, string[] MethodPath)[] Frameworks =
    [
        ("Xunit.TestContext, xunit.v3.core", "Current", ["TestClass", "TestClassName"], ["TestMethod", "MethodName"]),
        ("NUnit.Framework.TestContext, nunit.framework", "CurrentContext", ["Test", "ClassName"], ["Test", "MethodName"]),
        ("TUnit.Core.TestContext, TUnit.Core", "Current", ["Metadata", "TestDetails", "ClassType", "FullName"], ["Metadata", "TestDetails", "MethodName"])
    ];

    public static TestCaller Of(StackFrame caller, string method, string file, int line)
    {
        var type = caller.GetMethod()!.DeclaringType!;
        while (type.DeclaringType is not null && type.IsDefined(typeof(CompilerGeneratedAttribute), false))
            type = type.DeclaringType;
        return new(CurrentTest() ?? $"{type.FullName}.{method}", file, line);
    }

    private static string? CurrentTest()
    {
        foreach (var (typeName, current, classPath, methodPath) in Frameworks)
        {
            if (Type.GetType(typeName) is not { } contextType)
                continue;
            var context = contextType.GetProperty(current)!.GetValue(null);
            if (Read(context, classPath) is string className)
                return $"{className}.{Read(context, methodPath)}";
        }

        return null;
    }

    private static object? Read(object? value, string[] path)
    {
        foreach (var property in path)
        {
            if (value is null)
                return null;
            value = PropertyOf(value.GetType(), property).GetValue(value);
        }

        return value;
    }

    private static PropertyInfo PropertyOf(Type type, string name) =>
        type.GetProperty(name) ?? type.GetInterfaces().Select(iface => iface.GetProperty(name)).First(property => property is not null)!;
}
