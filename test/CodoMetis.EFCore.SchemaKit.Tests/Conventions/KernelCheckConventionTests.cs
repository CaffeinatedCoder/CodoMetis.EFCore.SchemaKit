using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Each registration of a package calls <see cref="SchemaKitPackages.RequireKernel" /> first,
/// from a method that calls nothing else of the kernel, and leaves the rest to a method marked
/// <c>NoInlining</c> (#113, #170). The runtime binds a method's calls when it compiles it, so a
/// kernel of another version fails the registration with a <c>MissingMethodException</c> that
/// names neither package before the check could say which versions they are.
/// </summary>
/// <remarks>
/// Read from the IL of the shipped assemblies, without a server: the consumer smoke test's
/// <c>Mixed/</c> consumer holds the same for <c>UseSchemaKit()</c> alone, and needs one.
/// </remarks>
[TestClass]
public sealed class KernelCheckConventionTests
{
    private static readonly Assembly Kernel = typeof(SchemaKitPackages).Assembly;

    private static readonly MethodInfo RequireKernel = typeof(SchemaKitPackages).GetMethod(nameof(SchemaKitPackages.RequireKernel))!;

    /// <summary>The assembly of every package under <c>src/</c> but the kernel, by its project's name.</summary>
    private static IEnumerable<Assembly> Packages()
        => RepositoryLayout.ShippingProjects()
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name != Kernel.GetName().Name)
            .Select(name => Assembly.Load(name!));

    /// <summary>A public extension method on what a consumer registers SchemaKit with: EF Core's options builder, a provider's, or a service collection.</summary>
    internal static IEnumerable<MethodInfo> Registrations(Assembly package)
        => package.GetExportedTypes()
            .Where(type => type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute)) && IsRegistrationTarget(method.GetParameters()[0].ParameterType));

    private static bool IsRegistrationTarget(Type type)
    {
        if (type == typeof(IServiceCollection) || typeof(DbContextOptionsBuilder).IsAssignableFrom(type)) return true;

        for (var current = type; current is not null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(RelationalDbContextOptionsBuilder<,>))
                return true;

        return false;
    }

    [TestMethod]
    public void Every_package_has_registrations_this_test_reads()
    {
        var packages = Packages().ToList();
        Assert.IsNotEmpty(packages, "No package beside the kernel was found under src/.");
        foreach (var package in packages)
            Assert.IsNotEmpty(Registrations(package).ToList(), $"{package.GetName().Name} has no registration this test recognizes.");
    }

    [TestMethod]
    public void Every_registration_calls_RequireKernel_first_and_nothing_else_of_the_kernel()
    {
        foreach (var registration in Packages().SelectMany(Registrations))
        {
            var where = $"{registration.DeclaringType!.FullName}.{registration.Name}";
            var calls = Calls(registration).ToList();

            CollectionAssert.AreEqual(
                new[] { RequireKernel },
                calls.Where(call => call.DeclaringType?.Assembly == Kernel).ToList(),
                $"{where} calls into the kernel otherwise than RequireKernel alone: {string.Join(", ", calls.Select(Name))}");

            var check = calls.IndexOf(RequireKernel);
            var own = calls.FindIndex(call => call.DeclaringType?.Assembly == registration.Module.Assembly);
            Assert.IsGreaterThanOrEqualTo(0, own, $"{where} leaves the registration to no method of its own package.");
            Assert.IsLessThan(own, check, $"{where} calls its own package before RequireKernel.");

            foreach (var rest in calls.Where(call => call.DeclaringType?.Assembly == registration.Module.Assembly))
                Assert.IsTrue(
                    rest.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining),
                    $"{where} calls {Name(rest)}, which is not NoInlining: inlined, its calls into the kernel are bound with the registration's.");
        }
    }

    private static string Name(MethodBase method) => $"{method.DeclaringType?.Name}.{method.Name}";

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    /// <summary>Every method a method's body names, in order: calls, constructors and method pointers.</summary>
    internal static IEnumerable<MethodBase> Calls(MethodInfo method)
    {
        var il = method.GetMethodBody()!.GetILAsByteArray()!;
        var position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE) value = (short)(0xFE00 | il[position++]);
            var code = OpCodesByValue[value];

            var size = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, position),
                _ => 4,
            };

            if (code.OperandType == OperandType.InlineMethod)
                yield return method.Module.ResolveMethod(
                    BitConverter.ToInt32(il, position),
                    method.DeclaringType?.GetGenericArguments(),
                    method.GetGenericArguments())!;

            position += size;
        }
    }
}
