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
/// Generates the worker proxy type and registrations for static methods marked with
/// [WorkerMethod].  Each containing class Foo gets a generated class FooProxy with an async
/// method per worker method (Bar becomes BarAsync).  The registration of the methods is emitted
/// into ZurfurMain.InitializeWorkers by ZuiEmitMain, so it is the same on every platform.  The
/// user's class is not modified.
/// </summary>
internal static class ZuiEmitWorker
{
    const string AttributeName = "ZurfurGui.Workers.WorkerMethodAttribute";
    const string MemoryPackableAttributeName = "MemoryPack.MemoryPackableAttribute";
    const string Runtime = "global::ZurfurGui.Generated.ZuiWorkerRuntime";
    const int MaxParameters = 8;  // The most elements MemoryPack serializes in a ValueTuple
    static readonly HashSet<string> s_memoryPackBuiltInTypes = new()
    {
        "System.Half", "System.Int128", "System.UInt128", "System.Numerics.BigInteger",
        "System.TimeSpan", "System.DateTime", "System.DateTimeOffset", "System.TimeOnly",
        "System.DateOnly", "System.TimeZoneInfo", "System.Numerics.Complex",
        "System.Numerics.Plane", "System.Numerics.Quaternion", "System.Numerics.Matrix3x2",
        "System.Numerics.Matrix4x4", "System.Numerics.Vector2", "System.Numerics.Vector3",
        "System.Numerics.Vector4", "System.Uri", "System.Version", "System.Text.Rune",
        "System.Text.StringBuilder", "System.Type", "System.Collections.BitArray",
        "System.Globalization.CultureInfo",
        "System.Memory`1", "System.ReadOnlyMemory`1", "System.ArraySegment`1",
        "System.Buffers.ReadOnlySequence`1", "System.Nullable`1", "System.Lazy`1",
        "System.Collections.Generic.KeyValuePair`2", "System.Tuple`1", "System.Tuple`2",
        "System.Tuple`3", "System.Tuple`4", "System.Tuple`5", "System.Tuple`6",
        "System.Tuple`7", "System.Tuple`8", "System.ValueTuple`1", "System.ValueTuple`2",
        "System.ValueTuple`3", "System.ValueTuple`4", "System.ValueTuple`5",
        "System.ValueTuple`6", "System.ValueTuple`7", "System.ValueTuple`8",
        "System.Collections.Generic.List`1", "System.Collections.Generic.LinkedList`1",
        "System.Collections.Generic.Queue`1", "System.Collections.Generic.Stack`1",
        "System.Collections.Generic.HashSet`1", "System.Collections.Generic.SortedSet`1",
        "System.Collections.Generic.PriorityQueue`2", "System.Collections.Generic.Dictionary`2",
        "System.Collections.Generic.SortedList`2", "System.Collections.Generic.SortedDictionary`2",
        "System.Collections.ObjectModel.ReadOnlyDictionary`2",
        "System.Collections.ObjectModel.Collection`1",
        "System.Collections.ObjectModel.ReadOnlyCollection`1",
        "System.Collections.ObjectModel.ObservableCollection`1",
        "System.Collections.ObjectModel.ReadOnlyObservableCollection`1",
        "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.ICollection`1",
        "System.Collections.Generic.IList`1",
        "System.Collections.Generic.IReadOnlyCollection`1",
        "System.Collections.Generic.IReadOnlyList`1", "System.Collections.Generic.ISet`1",
        "System.Collections.Generic.IDictionary`2",
        "System.Collections.Generic.IReadOnlyDictionary`2",
        "System.Collections.Generic.ILookup`2", "System.Linq.IGrouping`2",
        "System.Collections.Concurrent.ConcurrentBag`1",
        "System.Collections.Concurrent.ConcurrentQueue`1",
        "System.Collections.Concurrent.ConcurrentStack`1",
        "System.Collections.Concurrent.ConcurrentDictionary`2",
        "System.Collections.Concurrent.BlockingCollection`1",
        "System.Collections.Immutable.ImmutableArray`1",
        "System.Collections.Immutable.ImmutableList`1",
        "System.Collections.Immutable.ImmutableQueue`1",
        "System.Collections.Immutable.ImmutableStack`1",
        "System.Collections.Immutable.ImmutableHashSet`1",
        "System.Collections.Immutable.ImmutableSortedSet`1",
        "System.Collections.Immutable.ImmutableDictionary`2",
        "System.Collections.Immutable.ImmutableSortedDictionary`2",
        "System.Collections.Immutable.IImmutableList`1",
        "System.Collections.Immutable.IImmutableQueue`1",
        "System.Collections.Immutable.IImmutableStack`1",
        "System.Collections.Immutable.IImmutableSet`1",
        "System.Collections.Immutable.IImmutableDictionary`2",
    };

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
        public string ProxyTypeName => ClassName + "Proxy";
    }

    /// <summary>
    /// Registers the pipeline that finds worker methods and generates the proxy classes.  Returns
    /// the collected methods so ZurfurMain.InitializeWorkers can register them.
    /// </summary>
    internal static IncrementalValueProvider<ImmutableArray<WorkerMethodInfo>> Register(
        IncrementalGeneratorInitializationContext context)
    {
        var methods = context.SyntaxProvider.ForAttributeWithMetadataName(
                AttributeName,
                (node, _) => node is MethodDeclarationSyntax,
                Analyze)
            .Collect();

        context.RegisterSourceOutput(methods, Generate);
        return methods;
    }

    /// <summary>
    /// Emits the registration of every worker method without errors, for the body of
    /// ZurfurMain.InitializeWorkers.
    /// </summary>
    internal static void EmitRegistrations(StringBuilder sb, ImmutableArray<WorkerMethodInfo> methods)
    {
        foreach (var m in methods)
            if (m.Diagnostics.Count == 0)
                EmitRegistration(sb, m);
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

        // The generated FooProxy class is separate, so the class doesn't need to be partial
        if (cls.ContainingType != null || cls.TypeKind != TypeKind.Class || cls.IsGenericType)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', so it must be "
                + "a top-level, non-generic class.");
        else if (cls.DeclaredAccessibility != Accessibility.Public
            && cls.DeclaredAccessibility != Accessibility.Internal)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', so it must be "
                + "public or internal.");
        else if (cls.ContainingNamespace.GetTypeMembers(info.ProxyTypeName).Length > 0)
            Error("ZUI007", "Invalid Worker Class",
                $"Class '{cls.Name}' contains the [WorkerMethod] '{method.Name}', but the "
                + $"generated type '{info.ProxyTypeName}' conflicts with an existing type.");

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
        if (method.Parameters.Length > MaxParameters)
            Error("ZUI008", "Invalid Worker Method",
                $"[WorkerMethod] '{method.Name}' can have at most {MaxParameters} parameters "
                + "because they are sent as a tuple.  Group them into a [MemoryPackable] type.");

        foreach (var p in method.Parameters)
        {
            if (p.RefKind != RefKind.None)
                Error("ZUI009", "Unsupported Worker Type",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' can't be ref, out, or in.");
            else if (!IsSupportedType(p.Type))
                Error("ZUI009", "Unsupported Worker Type",
                    $"Parameter '{p.Name}' of [WorkerMethod] '{method.Name}' has unsupported type "
                    + $"'{p.Type.ToDisplayString()}'. Use a MemoryPack built-in type or decorate "
                    + "the type with [MemoryPackable].");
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
                    + $"'{result.ToDisplayString()}'. Use a MemoryPack built-in type or decorate "
                    + "the type with [MemoryPackable].");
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

    // Checks the documented MemoryPack built-ins and explicitly annotated custom types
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
            case SpecialType.System_Decimal:
                return true;
        }
        if (type.TypeKind == TypeKind.Enum)
            return true;
        if (type is IArrayTypeSymbol array)
            return IsSupportedType(array.ElementType);
        if (type is not INamedTypeSymbol named)
            return false;
        if (named.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString()
                == MemoryPackableAttributeName))
            return true;
        if (named.IsUnmanagedType)
            return true;

        var builtInName = named.ContainingNamespace.IsGlobalNamespace
            ? named.MetadataName
            : named.ContainingNamespace.ToDisplayString() + "." + named.MetadataName;
        if (s_memoryPackBuiltInTypes.Contains(builtInName))
            return named.TypeArguments.All(IsSupportedType);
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

    // Emits the proxy class
    static string EmitClass(List<WorkerMethodInfo> methods)
    {
        var first = methods[0];
        var access = first.IsPublic ? "public" : "internal";
        var sb = new StringBuilder();
        sb.Append("#pragma warning disable CS1591 // Missing XML comment\r\n");
        if (first.Namespace != "")
            sb.Append($"namespace {first.Namespace};\r\n\r\n");

        sb.Append($"// Calls the [WorkerMethod] methods of {first.ClassName} on a worker\r\n");
        sb.Append($"{access} sealed class {first.ProxyTypeName}\r\n{{\r\n");
        sb.AppendIndentedLine(1, "public global::ZurfurGui.Workers.Worker Worker { get; }");
        sb.Append("\r\n");
        sb.AppendIndentedLine(1,
            $"public {first.ProxyTypeName}(global::ZurfurGui.Workers.Worker worker)");
        sb.AppendIndentedLine(2,
            "=> Worker = worker ?? throw new global::System.ArgumentNullException(nameof(worker));");
        sb.Append("\r\n");
        foreach (var m in methods)
            EmitProxy(sb, m);
        sb.Append("}\r\n");
        return sb.ToString();
    }

    // Emits the proxy method that sends the call to the worker
    static void EmitProxy(StringBuilder sb, WorkerMethodInfo m)
    {
        var taskType = m.ResultType == null
            ? "global::System.Threading.Tasks.Task"
            : $"global::System.Threading.Tasks.Task<{m.ResultType}>";
        var argsType = ArgsType(m);
        var call = m.ResultType == null
            ? $"CallVoid<{argsType}>" : $"Call<{argsType}, {m.ResultType}>";

        sb.AppendIndentedLine(1, $"// Calls {m.MethodName} on the worker");
        sb.AppendIndentedLine(1, $"public {taskType} {m.ProxyName}(");
        foreach (var p in m.Parameters)
            sb.AppendIndentedLine(2, $"{p.Type} @{p.Name},");
        sb.AppendIndentedLine(2,
            "global::System.Threading.CancellationToken cancellationToken = default)");
        sb.AppendIndentedLine(2, $"=> {Runtime}.{call}(");
        sb.AppendIndentedLine(3, "this.Worker,");
        sb.AppendIndentedLine(3, $"\"{m.Id}\",");
        sb.AppendIndentedLine(3, $"{ArgsValue(m)},");
        sb.AppendIndentedLine(3, "cancellationToken);");
        sb.Append("\r\n");
    }

    // The type of the request: a tuple with one element per parameter.  A tuple literal with
    // zero or one element isn't possible, so those use ValueTuple directly.
    static string ArgsType(WorkerMethodInfo m)
    {
        if (m.Parameters.Count == 0)
            return "global::System.ValueTuple";
        if (m.Parameters.Count == 1)
            return $"global::System.ValueTuple<{m.Parameters[0].Type}>";
        return "(" + string.Join(", ", m.Parameters.Select(p => p.Type)) + ")";
    }

    // The request value that holds the parameters of the proxy method
    static string ArgsValue(WorkerMethodInfo m)
    {
        var names = string.Join(", ", m.Parameters.Select(p => "@" + p.Name));
        return m.Parameters.Count < 2 ? $"new {ArgsType(m)}({names})" : $"({names})";
    }

    // Emits the registration that decodes a request and runs the method on the worker.  Whatever
    // the user wrote (sync or async, with or without a result), the handler returns a Task.
    static void EmitRegistration(StringBuilder sb, WorkerMethodInfo m)
    {
        var argsType = ArgsType(m);
        var register = m.ResultType == null
            ? $"RegisterVoid<{argsType}>" : $"Register<{argsType}, {m.ResultType}>";
        var items = string.Join(", ", m.Parameters.Select((p, i) => $"args.Item{i + 1}"));
        var call = $"{m.QualifiedClass}.{m.MethodName}({items})";

        sb.AppendIndentedLine(2, $"{Runtime}.{register}(");
        sb.AppendIndentedLine(3, $"\"{m.Id}\",");
        if (m.ReturnsTask)
            sb.AppendIndentedLine(3, $"args => {call});");
        else if (m.ResultType == null)
        {
            sb.AppendIndentedLine(3, "args =>");
            sb.AppendIndentedLine(3, "{");
            sb.AppendIndentedLine(4, $"{call};");
            sb.AppendIndentedLine(4, "return global::System.Threading.Tasks.Task.CompletedTask;");
            sb.AppendIndentedLine(3, "});");
        }
        else
            sb.AppendIndentedLine(3,
                $"args => global::System.Threading.Tasks.Task.FromResult({call}));");
    }
}
