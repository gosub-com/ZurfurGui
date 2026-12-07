using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;

namespace ZurfurGuiGen;

/// <summary>
/// Generates the remote type and the registrations for static methods marked with
/// [WorkerMethod].  Each containing class Foo gets a generated class RemoteFoo with an async
/// method per worker method (Bar becomes BarAsync), and a module initializer that registers the
/// methods, so registration is the same on every platform.  The user's class is not modified.
/// </summary>
internal static class ZuiEmitWorker
{
    const string AttributeName = "ZurfurGui.Workers.WorkerMethodAttribute";
    const string Runtime = "global::ZurfurGui.Generated.ZuiWorkerRuntime";

    /// <summary>
    /// Everything the emitter needs to know about one worker method.  Holds strings and
    /// diagnostics only, so no symbols are kept alive between generator runs.
    /// </summary>
    internal sealed class WorkerMethodInfo
    {
        public string Namespace = "";
        public string ClassName = "";
        public string MethodName = "";
        public string ProxyName = "";
        public bool IsPublic;
        public List<(string Type, string Name)> Parameters = new();
        public string? ResultType;
        public bool ReturnsTask;
        public List<Diagnostic> Diagnostics = new();

        public string Id => (Namespace == "" ? "" : Namespace + ".") + ClassName + "." + MethodName;
        public string QualifiedClass
            => "global::" + (Namespace == "" ? "" : Namespace + ".") + ClassName;
        public string RemoteName => "Remote" + ClassName;
    }

    /// <summary>
    /// Registers the pipeline that finds worker methods and generates their code.
    /// </summary>
    internal static void Register(IncrementalGeneratorInitializationContext context)
    {
        var methods = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeName,
            (node, _) => node is MethodDeclarationSyntax,
            Analyze);

        context.RegisterSourceOutput(methods.Collect(), Generate);
    }

    // Collects the method's shape and any problems with it
    static WorkerMethodInfo Analyze(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var method = (IMethodSymbol)context.TargetSymbol;
        var cls = method.ContainingType;
        var location = context.TargetNode.GetLocation();
        var info = new WorkerMethodInfo
        {
            Namespace = cls.ContainingNamespace.IsGlobalNamespace
                ? "" : cls.ContainingNamespace.ToDisplayString(),
            ClassName = cls.Name,
            MethodName = method.Name,
            ProxyName = method.Name.EndsWith("Async") ? method.Name : method.Name + "Async",
            IsPublic = cls.DeclaredAccessibility == Accessibility.Public,
        };

        void Error(string id, string title, string message)
            => info.Diagnostics.Add(ZuiDiagnostics.GetDiagnostic(location, id, title, message));

        // The generated RemoteFoo class is a separate type, so the class doesn't need to be partial
        if (cls.ContainingType != null || cls.TypeKind != TypeKind.Class || cls.IsGenericType)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', so it must be "
                + "a top-level, non-generic class.");
        else if (cls.DeclaredAccessibility != Accessibility.Public
            && cls.DeclaredAccessibility != Accessibility.Internal)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', so it must be "
                + "public or internal.");
        else if (cls.ContainingNamespace.GetTypeMembers(info.RemoteName).Length > 0)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', but the "
                + $"generated type '{info.RemoteName}' conflicts with an existing type.");

        if (!method.IsStatic || method.IsGenericMethod)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' must be a static, non-generic method.");
        if (method.DeclaredAccessibility != Accessibility.Public
            && method.DeclaredAccessibility != Accessibility.Internal)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' must be public or internal so the generated "
                + "registration can call it.");
        if (cls.GetMembers(method.Name).Length > 1)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' can't be overloaded.");
        if (HasWorkerMethodNamed(cls, method.Name.EndsWith("Async")
            ? method.Name.Substring(0, method.Name.Length - 5) : method.Name + "Async"))
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' and another [WorkerMethod] in '{cls.Name}' would "
                + $"both generate the method '{info.ProxyName}'.");
        if (method.IsAsync && method.ReturnsVoid)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' can't be 'async void'.  Return a Task instead.");

        foreach (var p in method.Parameters)
        {
            if (p.RefKind != RefKind.None)
                Error("ZUI009", "Unsupported Worker Type",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' can't be ref, out, or in.");
            else if (!IsSupportedType(p.Type))
                Error("ZUI009", "Unsupported Worker Type",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' has unsupported type "
                    + $"'{p.Type.ToDisplayString()}'. Supported types include primitives, strings, "
                    + "enums, arrays, List<T>, and Dictionary<K, V> with supported contents.");
            if (p.Name == "cancellationToken")
                Error("ZUI008", "Invalid Worker Method",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' conflicts with a "
                    + "parameter of the generated method.  Please rename it.");
            info.Parameters.Add((TypeName(p.Type), p.Name));
        }

        var result = AnalyzeReturn(method, info);
        if (result != null)
        {
            if (!IsSupportedType(result))
                Error("ZUI009", "Unsupported Worker Type",
                    $"[WorkerMethod] '{method.Name}' has unsupported result type "
                    + $"'{result.ToDisplayString()}'. Supported types include primitives, strings, "
                    + "enums, arrays, List<T>, and Dictionary<K, V> with supported contents.");
            info.ResultType = TypeName(result);
        }
        return info;
    }

    // True if the class has a [WorkerMethod] method with this name
    static bool HasWorkerMethodNamed(INamedTypeSymbol cls, string name)
        => cls.GetMembers(name).OfType<IMethodSymbol>().Any(m => m.GetAttributes()
            .Any(a => a.AttributeClass?.ToDisplayString() == AttributeName));

    // Returns the type of the result, or null if the method has no result
    static ITypeSymbol? AnalyzeReturn(IMethodSymbol method, WorkerMethodInfo info)
    {
        if (method.ReturnsVoid)
            return null;
        if (method.ReturnType is INamedTypeSymbol named)
        {
            var definition = named.OriginalDefinition.ToDisplayString();
            if (definition == "System.Threading.Tasks.Task")
            {
                info.ReturnsTask = true;
                return null;
            }
            if (definition == "System.Threading.Tasks.Task<TResult>")
            {
                info.ReturnsTask = true;
                return named.TypeArguments[0];
            }
        }
        return method.ReturnType;
    }

    // Supported value types and collections that can cross to a web worker
    static bool IsSupportedType(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Byte:
            case SpecialType.System_SByte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Char:
            case SpecialType.System_String:
                return true;
        }
        if (type.TypeKind == TypeKind.Enum)
            return true;
        if (type is IArrayTypeSymbol array)
            return array.Rank == 1 && IsSupportedType(array.ElementType);
        if (type is INamedTypeSymbol named
            && named.ContainingNamespace.ToDisplayString() == "System.Collections.Generic")
        {
            if (named.Name == "List" && named.Arity == 1)
                return IsSupportedType(named.TypeArguments[0]);
            if (named.Name == "Dictionary" && named.Arity == 2)
                return IsSupportedType(named.TypeArguments[0])
                    && IsSupportedType(named.TypeArguments[1]);
        }
        return false;
    }

    static string TypeName(ITypeSymbol type)
        => type.WithNullableAnnotation(NullableAnnotation.None)
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    // Reports problems and emits one file per worker class
    static void Generate(SourceProductionContext spc, ImmutableArray<WorkerMethodInfo> methods)
    {
        var valid = new List<WorkerMethodInfo>();
        foreach (var info in methods)
        {
            foreach (var diagnostic in info.Diagnostics)
                spc.ReportDiagnostic(diagnostic);
            if (info.Diagnostics.Count == 0)
                valid.Add(info);
        }

        foreach (var group in valid.GroupBy(m => (m.Namespace, m.ClassName)))
        {
            var hint = (group.Key.Namespace == "" ? "" : group.Key.Namespace + ".")
                + group.Key.ClassName + ".Worker.g.cs";
            spc.AddSource(hint, SourceText.From(EmitClass(group.ToList()), Encoding.UTF8));
        }
    }

    // Emits the remote class and the module initializer that registers the methods
    static string EmitClass(List<WorkerMethodInfo> methods)
    {
        var first = methods[0];
        var access = first.IsPublic ? "public" : "internal";
        var sb = new StringBuilder();
        sb.Append("#pragma warning disable CS1591, CA2255 // Missing XML comment, module initializer\r\n");
        if (first.Namespace != "")
            sb.Append($"namespace {first.Namespace};\r\n\r\n");

        sb.Append($"// Calls the [WorkerMethod] methods of {first.ClassName} on a worker\r\n");
        sb.Append($"{access} sealed class {first.RemoteName}\r\n{{\r\n");
        sb.AppendIndentedLine(1, "public global::ZurfurGui.Workers.Worker Worker { get; }");
        sb.Append("\r\n");
        sb.AppendIndentedLine(1,
            $"public {first.RemoteName}(global::ZurfurGui.Workers.Worker worker)");
        sb.AppendIndentedLine(2,
            "=> Worker = worker ?? throw new global::System.ArgumentNullException(nameof(worker));");
        sb.Append("\r\n");
        foreach (var m in methods)
            EmitProxy(sb, m);
        sb.Append("}\r\n\r\n");

        // The runtime calls this before any code in the assembly runs.  WorkerHost runs the
        // module constructor inside a worker that hasn't used the assembly yet.
        sb.Append($"// Registers the worker methods of {first.ClassName} on every platform\r\n");
        sb.Append($"static class Zui_Register{first.ClassName}\r\n{{\r\n");
        sb.AppendIndentedLine(1, "[global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendIndentedLine(1, "internal static void Register()");
        sb.AppendIndentedLine(1, "{");
        foreach (var m in methods)
            EmitRegistration(sb, m);
        sb.AppendIndentedLine(1, "}");
        sb.Append("}\r\n");
        return sb.ToString();
    }

    // Emits the method of the remote class that sends the call to the worker
    static void EmitProxy(StringBuilder sb, WorkerMethodInfo m)
    {
        var parameters = string.Concat(m.Parameters.Select(p => $"{p.Type} @{p.Name}, "));
        var taskType = m.ResultType == null
            ? "global::System.Threading.Tasks.Task"
            : $"global::System.Threading.Tasks.Task<{m.ResultType}>";
        var call = m.ResultType == null ? "CallVoid" : $"Call<{m.ResultType}>";
        var encode = string.Concat(m.Parameters.Select(
            p => $" {Runtime}.Write(zuiWriter, @{p.Name});"));

        sb.AppendIndentedLine(1, $"// Calls {m.MethodName} on the worker");
        sb.AppendIndentedLine(1, $"public {taskType} {m.ProxyName}(");
        sb.AppendIndentedLine(2, $"{parameters}"
            + "global::System.Threading.CancellationToken cancellationToken = default)");
        sb.AppendIndentedLine(2, $"=> {Runtime}.{call}(this.Worker, \"{m.Id}\",");
        sb.AppendIndentedLine(3, $"zuiWriter => {{{encode} }}, cancellationToken);");
        sb.Append("\r\n");
    }

    // Emits the registration that decodes a request and runs the method on the worker.  Whatever
    // the user wrote (sync or async, with or without a result), the handler returns a Task.
    static void EmitRegistration(StringBuilder sb, WorkerMethodInfo m)
    {
        var register = m.ResultType == null ? "RegisterVoid" : $"Register<{m.ResultType}>";
        var args = string.Join(", ", m.Parameters.Select(p => "@" + p.Name));
        var callMethod = $"{m.QualifiedClass}.{m.MethodName}({args})";
        sb.AppendIndentedLine(2, $"{Runtime}.{register}(\"{m.Id}\", zuiReader =>");
        sb.AppendIndentedLine(2, "{");
        foreach (var p in m.Parameters)
            sb.AppendIndentedLine(3, $"var @{p.Name} = {Runtime}.Read<{p.Type}>(zuiReader);");
        if (m.ReturnsTask)
            sb.AppendIndentedLine(3, $"return {callMethod};");
        else if (m.ResultType == null)
        {
            sb.AppendIndentedLine(3, $"{callMethod};");
            sb.AppendIndentedLine(3, "return global::System.Threading.Tasks.Task.CompletedTask;");
        }
        else
            sb.AppendIndentedLine(3,
                $"return global::System.Threading.Tasks.Task.FromResult({callMethod});");
        sb.AppendIndentedLine(2, "});");
    }
}
