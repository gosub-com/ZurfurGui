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
/// Generates the worker proxies and registrations for static methods marked with
/// [WorkerMethod].  Each containing class gets an extension method per worker method (for
/// example Foo becomes worker.FooAsync) and a registration function.  ZurfurMain gets an
/// InitializeWorkers function that calls every registration function.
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
        public List<(string Type, string Name)> Parameters = new();
        public string? ResultType;
        public bool ReturnsTask;
        public List<Diagnostic> Diagnostics = new();

        public string Id => (Namespace == "" ? "" : Namespace + ".") + ClassName + "." + MethodName;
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

        context.RegisterSourceOutput(methods.Collect().Combine(context.CompilationProvider),
            (spc, pair) => Generate(spc, pair.Right, pair.Left));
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
        };

        void Error(string id, string title, string message)
            => info.Diagnostics.Add(ZuiDiagnostics.GetDiagnostic(location, id, title, message));

        // The generated extension methods are added to the class as another partial part
        var isPartial = cls.DeclaringSyntaxReferences.Any(r =>
            r.GetSyntax(ct) is ClassDeclarationSyntax c
            && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)));
        if (cls.ContainingType != null || !cls.IsStatic || cls.IsGenericType || !isPartial)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', so it must be "
                + "a top-level, non-generic, 'static partial' class.");

        if (!method.IsStatic || method.IsGenericMethod)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' must be a static, non-generic method.");
        if (method.Name.EndsWith("Async"))
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' must not end with 'Async' because the generated "
                + $"extension method is named '{method.Name}Async'.");
        if (cls.GetMembers(method.Name).Length > 1)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' can't be overloaded.");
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
            if (p.Name == "worker" || p.Name == "cancellationToken")
                Error("ZUI008", "Invalid Worker Method",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' conflicts with a "
                    + "parameter of the generated extension method.  Please rename it.");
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

    // Reports problems and emits one file per worker class plus the InitializeWorkers function
    static void Generate(SourceProductionContext spc, Compilation compilation,
        ImmutableArray<WorkerMethodInfo> methods)
    {
        var valid = new List<WorkerMethodInfo>();
        foreach (var info in methods)
        {
            foreach (var diagnostic in info.Diagnostics)
                spc.ReportDiagnostic(diagnostic);
            if (info.Diagnostics.Count == 0)
                valid.Add(info);
        }

        var zurfurMain = compilation.GetSymbolsWithName("ZurfurMain")
            .OfType<INamedTypeSymbol>()
            .FirstOrDefault(symbol => symbol.TypeKind == TypeKind.Class);
        if (zurfurMain == null)
        {
            if (methods.Length > 0)
                spc.ReportDiagnostic(ZuiDiagnostics.GetDiagnostic(Location.None,
                    "ZUI005", "Missing ZurfurMain Class",
                    $"The project '{compilation.AssemblyName}' contains [WorkerMethod] methods "
                    + "and needs a 'ZurfurMain' class. Add \"static partial class ZurfurMain\" "
                    + "to your project."));
            return;
        }

        var classes = valid.GroupBy(m => (m.Namespace, m.ClassName)).ToList();
        foreach (var group in classes)
        {
            var hint = (group.Key.Namespace == "" ? "" : group.Key.Namespace + ".")
                + group.Key.ClassName + ".Worker.g.cs";
            spc.AddSource(hint, SourceText.From(EmitClass(group.ToList()), Encoding.UTF8));
        }

        var mainNamespace = zurfurMain.ContainingNamespace.ToDisplayString();
        spc.AddSource("ZurfurWorkers.g.cs",
            SourceText.From(EmitInitializeWorkers(mainNamespace, classes.Select(c => c.Key)),
                Encoding.UTF8));
    }

    // Emits ZurfurMain.InitializeWorkers, which the browser host runs inside each web worker
    static string EmitInitializeWorkers(string mainNamespace,
        IEnumerable<(string Namespace, string ClassName)> classes)
    {
        var sb = new StringBuilder();
        sb.Append("#pragma warning disable CS1591 // Missing XML comment\r\n");
        sb.Append($"namespace {mainNamespace};\r\n\r\n");
        sb.Append("static partial class ZurfurMain\r\n{\r\n");
        sb.AppendIndentedLine(1, "// Registers the worker methods.  Pass this to the browser startup,");
        sb.AppendIndentedLine(1, "// where it runs inside each web worker.  Windows doesn't need it.");
        sb.AppendIndentedLine(1, "public static void InitializeWorkers()");
        sb.AppendIndentedLine(1, "{");
        foreach (var (ns, name) in classes)
            sb.AppendIndentedLine(2, $"global::{(ns == "" ? "" : ns + ".")}{name}.Zui_RegisterWorkerMethods();");
        sb.AppendIndentedLine(1, "}");
        sb.Append("}\r\n");
        return sb.ToString();
    }

    // Emits the other part of a worker class: proxies, local adapters, and registrations
    static string EmitClass(List<WorkerMethodInfo> methods)
    {
        var sb = new StringBuilder();
        sb.Append("#pragma warning disable CS1591 // Missing XML comment\r\n");
        if (methods[0].Namespace != "")
            sb.Append($"namespace {methods[0].Namespace};\r\n\r\n");
        sb.Append($"static partial class {methods[0].ClassName}\r\n{{\r\n");

        foreach (var m in methods)
            EmitProxy(sb, m);

        sb.AppendIndentedLine(1, "// Called inside a browser web worker to register the methods");
        sb.AppendIndentedLine(1, "internal static void Zui_RegisterWorkerMethods()");
        sb.AppendIndentedLine(1, "{");
        foreach (var m in methods)
            EmitRegistration(sb, m);
        sb.AppendIndentedLine(1, "}");
        sb.Append("}\r\n");
        return sb.ToString();
    }

    // Emits the extension method that calls the worker, and the adapter that makes the method a Task
    static void EmitProxy(StringBuilder sb, WorkerMethodInfo m)
    {
        var parameters = string.Concat(m.Parameters.Select(p => $"{p.Type} @{p.Name}, "));
        var args = string.Join(", ", m.Parameters.Select(p => "@" + p.Name));
        var taskType = m.ResultType == null
            ? "global::System.Threading.Tasks.Task"
            : $"global::System.Threading.Tasks.Task<{m.ResultType}>";
        var call = m.ResultType == null ? "CallVoid" : "Call";
        var encode = string.Concat(m.Parameters.Select(
            p => $" {Runtime}.Write(zuiWriter, @{p.Name});"));

        sb.AppendIndentedLine(1, $"// Calls {m.MethodName} on the worker");
        sb.AppendIndentedLine(1, $"public static {taskType} {m.MethodName}Async(");
        sb.AppendIndentedLine(2, $"this global::ZurfurGui.Workers.Worker worker, {parameters}"
            + "global::System.Threading.CancellationToken cancellationToken = default)");
        sb.AppendIndentedLine(2, $"=> {Runtime}.{call}(worker, \"{m.Id}\",");
        sb.AppendIndentedLine(3, $"() => Zui_{m.MethodName}_Local({args}),");
        sb.AppendIndentedLine(3, $"zuiWriter => {{{encode} }}, cancellationToken);");
        sb.Append("\r\n");

        // Adapts the method so it always returns a Task, whatever the user wrote
        var typedParameters = string.Join(", ", m.Parameters.Select(p => $"{p.Type} @{p.Name}"));
        sb.AppendIndentedLine(1, "// Makes the method look async so the worker can run any kind of method");
        if (m.ResultType == null && !m.ReturnsTask)
        {
            sb.AppendIndentedLine(1, $"static {taskType} Zui_{m.MethodName}_Local({typedParameters})");
            sb.AppendIndentedLine(1, "{");
            sb.AppendIndentedLine(2, $"{m.MethodName}({args});");
            sb.AppendIndentedLine(2, "return global::System.Threading.Tasks.Task.CompletedTask;");
            sb.AppendIndentedLine(1, "}");
        }
        else
        {
            var body = m.ReturnsTask
                ? $"{m.MethodName}({args})"
                : $"global::System.Threading.Tasks.Task.FromResult({m.MethodName}({args}))";
            sb.AppendIndentedLine(1, $"static {taskType} Zui_{m.MethodName}_Local({typedParameters})");
            sb.AppendIndentedLine(2, $"=> {body};");
        }
        sb.Append("\r\n");
    }

    // Emits the registration that decodes a request and runs the method inside a web worker
    static void EmitRegistration(StringBuilder sb, WorkerMethodInfo m)
    {
        var register = m.ResultType == null ? "RegisterVoid" : $"Register<{m.ResultType}>";
        var args = string.Join(", ", m.Parameters.Select(p => "@" + p.Name));
        sb.AppendIndentedLine(2, $"{Runtime}.{register}(\"{m.Id}\", zuiReader =>");
        sb.AppendIndentedLine(2, "{");
        foreach (var p in m.Parameters)
            sb.AppendIndentedLine(3, $"var @{p.Name} = {Runtime}.Read<{p.Type}>(zuiReader);");
        sb.AppendIndentedLine(3, $"return Zui_{m.MethodName}_Local({args});");
        sb.AppendIndentedLine(2, "});");
    }
}
