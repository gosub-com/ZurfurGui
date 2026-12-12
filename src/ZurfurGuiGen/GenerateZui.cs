using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using ZurfurGuiGen.ZuiTypes;

namespace ZurfurGuiGen;


/// <summary>
/// Generates C# controllers, data implementations, and initialization code from ZUI and ZTH files.
/// </summary>
[Generator]
public class GenerateZui : IIncrementalGenerator
{


    /// <summary>
    /// Registers the source-generation pipelines for ZUI controls and project initialization.
    /// </summary>
    /// <inheritdoc cref="IIncrementalGenerator.Initialize" />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var syntaxTrees = context.CompilationProvider.Select((compilation, _) => compilation.SyntaxTrees.ToArray());


        // Collect zuiData for all ZUI files
        var zuiData = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".zui", StringComparison.OrdinalIgnoreCase))
            .Combine(syntaxTrees)
            .Select((combined, cancellationToken) =>
        {
            var text = combined.Left;
            var syntax = combined.Right;
            return ZuiInput.CollectJsonFiles(text, syntax, cancellationToken);
        });

        // Collect zthData for all ZTH files (theme tokens)
        var zthData = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".zth", StringComparison.OrdinalIgnoreCase))
            .Combine(syntaxTrees)
            .Select((combined, cancellationToken) =>
            {
                var text = combined.Left;
                var syntax = combined.Right;
                return ZuiInput.CollectJsonFiles(text, syntax, cancellationToken);
            });

        // Generate controller classes.
        context.RegisterSourceOutput(zuiData.Collect(),
            (spc, data) => GenerateControllerClasses(spc, data));

        // Generate worker method proxies, and collect the methods for ZurfurMain.InitializeWorkers
        var workerData = ZuiEmitWorker.Register(context);

        // Generate the ZurfurMain partial class in each project
        context.RegisterSourceOutput(zuiData.Collect().Combine(zthData.Collect())
            .Combine(workerData).Combine(context.CompilationProvider),
            (sourceProductionContext, data) =>
        {
            var collectedZuiData = data.Left.Left.Left;
            var collectedZthData = data.Left.Left.Right;
            var collectedWorkerData = data.Left.Right;
            var compilation = data.Right;
            ZuiEmitMain.GenerateZurfurMain(sourceProductionContext, compilation,
                collectedZuiData, collectedZthData, collectedWorkerData);
        });
    }

    /// <summary>
    /// Collect FileInfo from a .json file.
    /// If a corresponding .cs file exists, collect the namespace from it.
    /// </summary>
    static void GenerateControllerClasses(SourceProductionContext spc, ImmutableArray<ZuiFileInfo> zuiData)
    {
        foreach (var data in zuiData)
        {
            // Should have valid data here
            var errorLocation = Location.Create(data?.Path ?? "(unknown path)", new(), new());
            if (data == null)
            {
                var diagnostic = ZuiDiagnostics.GetDiagnostic(errorLocation, "ZUI003", "Internal Error",
                    $"An internal error occurred during code generation for '{data?.Path}'");
                spc.ReportDiagnostic(diagnostic);
                continue;
            }

            // Report any diagnostics collected during data gathering
            if (data.Diagnostic != null)
            {
                spc.ReportDiagnostic(data.Diagnostic);
                continue;
            }

            try
            {
                // Generate errors for forwarded bindings where a nullable source property is
                // bound to a non-nullable data property (see ZuiBindingValidator for details)
                foreach (var nullableDiagnostic in ZuiBindingValidator.GetNullableBindingDiagnostics(data, zuiData))
                    spc.ReportDiagnostic(nullableDiagnostic);

                var source = ZuiEmitController.GenerateControllerClassSource(data);
                if (source != "")
                    spc.AddSource($"{data.FileName}.Control.g.cs", SourceText.From(source, Encoding.UTF8));

            var dataImplSource = ZuiEmitData.GenerateDataImplementationSource(data);
                if (dataImplSource != "")
                    spc.AddSource($"{data.FileName}.Data.g.cs", SourceText.From(dataImplSource, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                // Report a diagnostic error if there is an exception during code generation
                var diagnostic = ZuiDiagnostics.GetDiagnostic(errorLocation, "ZUI004", "ZUI Code Generation Error",
                    $"Error while generating code from '{Path.GetFileName(data.Path)}': {ex.Message}");
                spc.ReportDiagnostic(diagnostic);
            }
        }

    }

}
