# Code Generation

## Overview

This repo uses a Roslyn incremental source generator (`src/ZurfurGuiGen/GenerateZui.cs`) to turn
ZUI and ZTH files into C#. It also reads C# source to generate worker remote classes for methods
marked with `[WorkerMethod]`. The generator targets `netstandard2.0`, and the code it generates targets
`.NET 11`. For the file syntax, see [ZUI and ZTH file format](zui-format.md). For the `$data`
section and binding categories, see [Property binding](property-binding.md). For how the generated
registration code is used at startup, see [Initialization](initialization.md).

## File discovery

The generator processes `.zui` and `.zth` files included as project `AdditionalFiles`. In Visual
Studio, set the build action to `C# analyzer` / `AdditionalFiles`, or add the files in the project:

```xml
<ItemGroup>
	<AdditionalFiles Include="**\*.zui" />
	<AdditionalFiles Include="**\*.zth" />
</ItemGroup>
```

The project must also reference the generator as an analyzer:

```xml
<ProjectReference Include="..\ZurfurGuiGen\ZurfurGuiGen.csproj"
				  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

If the generator does not pick up a file, check its build action or the project's `AdditionalFiles`
items.

<!-- INTERNAL -->

## Implementation Section

### Generated file location

Generated files are placed under the build-generated source directory (for example,
`obj/Debug/net11.0/generated/ZurfurGuiGen/ZurfurGuiGen.GenerateZui/`) and must not be edited by hand.

### Naming and detection rules

- A view is identified by a `*.zui` filename (for example, `Button.zui` → `<ViewName>` is `Button`).
- The generated controller type name is exactly `<ViewName>` (it is not suffixed).
- Controller code-behind is detected **by filename**: `<ViewName>.Control.cs`.
- Data code-behind is detected **by filename**: `<ViewName>.Data.cs`.
- All generated and user-authored partials for a view are in the same namespace, which comes from
  the JSON `$namespace`. The generator validates that the namespace declared in the code-behind
  `.cs` files matches the JSON `$namespace` and reports an error if it does not.
- If `$data` is present, the generator emits a data class `<ViewName>Data`.
- For generic controls (for example, `ComboBox<Item>`), the same conventions apply with the type
  parameter appended: the controller is `ComboBox<Item>`, and the data class is
  `ComboBoxData<Item>`.
- A theme is identified by a `*.zth` filename, and its top-level `name` must match the filename.

### Generator pipelines

`GenerateZui.Initialize` registers independent pipelines. Each one reports its own diagnostics and
adds its own files:

| Pipeline | Input | Emits | Code |
|---|---|---|---|
| Controllers | `*.zui` `AdditionalFiles` | `<ViewName>.Control.g.cs`, `<ViewName>.Data.g.cs` | `GenerateZui.cs`, `ZuiEmitController.cs`, `ZuiEmitData.cs` |
| Project registry | all `*.zui`, all `*.zth`, the compilation | `ZurfurMain.g.cs` | `ZuiEmitMain.cs` |
| Workers | `[WorkerMethod]` methods in C# source, the compilation | `<Namespace>.<Class>.Worker.g.cs`, and the registration in `ZurfurMain.g.cs` | `ZuiEmitWorker.cs`, `ZuiEmitMain.cs` |

The controller and registry pipelines don't depend on each other. The worker pipeline emits its
proxy files by itself, and its methods also feed the registry pipeline, which writes
`InitializeWorkers` into `ZurfurMain.g.cs`. So a project with `[WorkerMethod]` methods needs a
`ZurfurMain` class, and the registry pipeline reports `ZUI005` itself when it is missing.

### Outputs

#### 1) Per-view controller (`*.zui` → `<ViewName>.Control.g.cs`)

- Each `*.zui` file describes a view/control.
- The generator emits a sealed controller class named after the file (for example,
  `MyView.zui` → `MyView.Control.g.cs`).
- The generated controller implements `ZuiControllable` (see [Generated-code surface](#generated-code-surface)),
  embeds the JSON, calls `ZuiRuntime.Load(...)` to build the view tree, and
  exposes named child controls as fields (based on `$name` in the JSON).
- If you provide a matching hand-written `<ViewName>.Control.cs`, the generated class becomes
  `partial` so you can add code-behind without editing generated code.
- The class is `public` unless `$accessModifier: "internal"` is set, which is for controls that are
  only ever created by another control in the same project and are not meant to be used directly
  (for example `TreeNodeView`, `TreeNodeRow`, `TreeGutter`, and `ListBoxRow`). A hand-written
  `<ViewName>.Control.cs` partial must declare the same access modifier, or the compiler reports a
  conflicting accessibility error.
- When the view has bindings, the controller also contains the strongly typed `DataContext`
  property, the `Properties` accessor, `OnDataContextPropertyChanged`, `SyncAllPropertiesToView`,
  `CreateDefaultDataContext`, and `SetDataProperty`. Their behavior is described in
  [Property binding](property-binding.md).

#### 2) Per-view data class (`*.zui` → `<ViewName>.Data.g.cs`)

- If a view declares a `$data` section, the generator emits the concrete, sealed `<ViewName>Data`
  class implementing `INotifyPropertyChanged`.
- If you provide a matching hand-written `<ViewName>.Data.cs`, the generated data class is emitted
  as `partial` so you can extend it.
- If the view declares `$implements`, the generated data class implements that interface.
- The data class uses the same `$accessModifier` modifier as the controller class.
- There are no generated `I<ViewName>Data` contracts.

#### 3) Per-project registry (`*.zui` + `*.zth` → `ZurfurMain.g.cs`)

The generator collects all views (`*.zui`) and themes (`*.zth`) in the project. It emits a
`static partial class ZurfurMain` with an `InitializeControls()` method that:

- runs static constructors for control property registration, including open generic controls, and
  the non-generic companion class of each generic control;
- registers ordinary controls with `ZuiRuntime.RegisterControl(...)` using their namespace/name string;
- registers each concrete data-bearing control with `ZuiRuntime.RegisterDataController(...)`, mapping its
  generated data type to a factory that assigns the same data instance to the new controller's
  `DataContext`;
- registers closed generic control usages discovered in ZUI files (e.g. `ComboBox<ComboBoxItemText>`)
  with `ZuiRuntime.RegisterControl(...)` under the usage string, after running the closed type's static
  constructor. The generator resolves the bare class names of the base control and item controller to
  their namespaces (from this project's ZUI files, or from the public types of referenced libraries)
  and emits the closed type directly, e.g. `new ComboBox<ComboBoxItemTextData>()`. The closed type
  must be visible to the compiler so AOT compilation and trimming keep its constructor; creating it
  with reflection (`MakeGenericType`/`Activator`) fails in WebAssembly AOT builds. An unresolved or
  ambiguous class name is reported as diagnostic ZUI006; and
- registers themes with `ThemeManager.RegisterTheme(...)`.

Because closed generic resolution works by bare class name, every control's bare class name must be
unique across all libraries loaded by the application, regardless of namespace. `Loader.RegisterControl`
enforces this and throws if two different types are registered under the same bare name.

The project must contain a hand-written `static partial class ZurfurMain` with a `MainApp()` method
that calls `InitializeControls()`. If the project contains generated controls, themes, or
`[WorkerMethod]` methods but no `ZurfurMain` class, the generator reports error `ZUI005`. A project
with none of those isn't a framework project and gets no `ZurfurMain.g.cs`. The library itself
provides this class in `src/ZurfurGui/ZurfurMain.cs`.

The generated `ZurfurMain` also has `InitializeWorkers()`, which `InitializeControls()` calls (see
output #4).

#### 4) Worker methods (`[WorkerMethod]` → `<Class>.Worker.g.cs`)

Unlike the outputs above, these come from C# source, not from `.zui` files. For each class with
`[WorkerMethod]` methods, the generator adds a separate class `<Class>Proxy` with a static
`CreateAsync(worker)` that creates an object of the class in a worker, and an `<Method>Async`
method for each worker method. The registration of the constructor and methods is emitted into
`ZurfurMain.InitializeWorkers()` in `ZurfurMain.g.cs`, which `InitializeControls()` calls, so it is
the same on every platform. A browser `Main` also calls it, because a web worker doesn't run
`MainApp`. `InitializeWorkers()` ends with a call to the optional partial method
`InitializeLibraryWorkers()`, which the user can implement to call a library's
`InitializeWorkers()`.
The user's class is not changed, so it doesn't need to be `partial`.
See [Workers](workers.md) for the rules, the generated shape, and the runtime behavior.

For `[WorkerMethod] public async Task<string> Delay(int seconds)` in `TestApp.WorkerTest`
the generator emits this (shortened). The first part is in `TestApp.WorkerTest.Worker.g.cs` and the
second is in `ZurfurMain.g.cs`:

```csharp
namespace TestApp;

public sealed class WorkerTestProxy : IDisposable, IAsyncDisposable
{
    readonly ZuiRemoteConnection _remote;

    WorkerTestProxy(ZuiRemoteConnection remote) => _remote = remote;

    public Worker Worker => this._remote.Worker;
    public long Id => this._remote.Id;

    public static async Task<WorkerTestProxy> CreateAsync(Worker worker)
        => new(await ZuiRemoteConnection.CreateAsync(
            worker ?? throw new ArgumentNullException(nameof(worker)),
            "TestApp.WorkerTest..ctor"));

    public void Dispose() => this._remote.Dispose();
    public ValueTask DisposeAsync() => this._remote.DisposeAsync();

    public Task<string> DelayAsync(
        int seconds,
        CancellationToken cancellationToken = default)
        => this._remote.Call<ValueTuple<int>, string>(
            "TestApp.WorkerTest.Delay",
            new ValueTuple<int>(seconds),
            cancellationToken);
}

static partial class ZurfurMain
{
    public static void InitializeWorkers()
    {
        ZuiWorkerRuntime.RegisterCreate<global::TestApp.WorkerTest>(
            "TestApp.WorkerTest..ctor", () => new global::TestApp.WorkerTest());
        ZuiWorkerRuntime.RegisterMethod<global::TestApp.WorkerTest, ValueTuple<int>, string>(
            "TestApp.WorkerTest.Delay",
            (obj, args) => obj.Delay(args.Item1));
        InitializeLibraryWorkers();
    }

    static partial void InitializeLibraryWorkers();
}
```

The arguments travel as a tuple with one element per parameter: `(A, B)` for two or more (at most 8,
otherwise `ZUI008`), `ValueTuple<A>` for one, and `ValueTuple` for none. The registration adapts
the method to a `Task` whatever the user wrote: a `Task` result is returned as is, a synchronous
result goes through `Task.FromResult`, and a synchronous `void` method returns
`Task.CompletedTask`.

An object method's request is `ValueTuple<long, TArgs>`: the object's id followed by the arguments
tuple. The generated method name is the user's name plus `Async`, unless it already ends in
`Async`. The generated code has no locals, and refers to its field as `this._remote`, so nothing
conflicts with parameter names. The parameter name `cancellationToken` is reserved (`ZUI008`), as
are the generated names `CreateAsync` and `DisposeAsync`, and the type `<Class>Proxy` (`ZUI007` if
it exists).

Notes for changing `ZuiEmitWorker.cs`:

- `Analyze` runs per method in the incremental pipeline and returns only strings and `Diagnostic`
  objects in `WorkerMethodInfo`. Keep symbols out of it so the pipeline stays cacheable.
- A method with any diagnostic is reported and skipped, and the other methods in the class still
  generate.
- The id sent to the worker is `Namespace.Class.Method`, and `Namespace.Class..ctor` for the
  constructor. They are built in `WorkerMethodInfo.Id` and `ConstructorId` and must match between
  the proxy and the registration. The method id uses the user's method name, not the generated
  `Async` name (`WorkerMethodInfo.ProxyName`). Ids that start with `$` are built-in handlers
  of `WorkerHost`.
- The supported types are checked in `IsSupportedType`: MemoryPack built-in types and custom types
  decorated with `[MemoryPackable]`. MemoryPack's source generator validates annotated declarations.
- `ZuiEmitWorker.Register` returns the collected `WorkerMethodInfo` list so the `ZurfurMain`
  pipeline in `GenerateZui` can pass it to `ZuiEmitMain`, which calls
  `ZuiEmitWorker.EmitRegistrations` inside `InitializeWorkers`. Registration is the same on every
  platform and idempotent (see [Workers](workers.md)).
- The caller-side logic (linking tokens, serializing `(Id, args)`, deleting once) is written once
  in `ZuiRemoteConnection`, so the generator only emits one-line forwarding methods.

### Generic controls

Controls can be made generic by using a type parameter and `where` constraint in the `$controller`
field:

```
{ $controller: "ComboBox<Item> where Item : IComboBoxItem" }
```

The generator accepts exactly one type parameter and one constraint. The constraint is a normal
handwritten C# type, not a generated data contract. It may itself be a generic type that uses the
type parameter, such as `TreeView<Item> where Item : ITreeNode<Item>`. The generated controller
uses it directly, and `$implements` is passed through unchanged:

```csharp
public sealed partial class ComboBox<Item> : Controllable
	where Item : IComboBoxItem { ... }
```

The generated data class mirrors the concrete type parameter:

```csharp
public sealed class ComboBoxData<Item> : INotifyPropertyChanged
	where Item : IComboBoxItem
{
	ObservableCollection<Item> Items { get; set; }
	int? SelectedIndex { get; set; }
}
```

When a collection binding type is the type parameter (`[]Item`), the generator preserves `Item`,
producing a strongly typed collection such as `ObservableCollection<Item>`.

#### MDV with generic controls

Generic controls follow the same MDV pattern as non-generic ones. The container (`ComboBox<Item>`)
owns a `DataContext` of type `ComboBoxData<Item>`, which exposes the item collection as
`ObservableCollection<Item>`. The concrete item type is known in each closed form, such as
`ComboBox<ComboBoxItemTextData>`.

The hand-written code-behind (`ComboBox.Control.cs`) calls `Loader.CreateDataController(itemData)`
to instantiate the right item controller for each element. The generic container remains reusable
because the lookup is keyed by the runtime concrete data type, while the generated item data and
controller remain strongly typed end-to-end.

#### Constraint types

A generic constraint should be a real C# type available to the generated controller. For ComboBox,
the library provides the minimal handwritten marker
`ZurfurGui.Controls.ComboBox.IComboBoxItem`. An item view normally supplies the marker with
`$implements: "IComboBoxItem"` in its ZUI definition, causing the generated data class to implement
it.

The marker does not define generated data properties or create inheritance between item data
classes. Each item view declares its own `$data` properties.

#### Concrete item controls

A concrete item control declares its own `$data` section, and its generated `<ViewName>Data` class
is a concrete type. If it is a ComboBox item, its ZUI definition also declares
`$implements: "IComboBoxItem"`.

The generator emits a concrete data-controller registration for each non-generic data-bearing
control. For example, `ComboBoxItemTextData` is registered with `ComboBoxItemText`. At runtime,
`Loader.CreateDataController(itemData)` looks up the factory by the item's runtime concrete data
type and returns a controller whose `DataContext` is already assigned.

This design avoids generated data interfaces, interface-based factory lookup, inherited `$data`
bindings, and cross-assembly `$implements` synthesis. Shared behavior should be expressed through
handwritten C# types or explicit composition rather than generator metadata.

#### Property keys and generics

In C#, static fields on a generic class are per closed type — `ComboBox<A>` and `ComboBox<B>` each
have their own copy. This would cause duplicate `PropertyKey` registration exceptions at startup.
To avoid this, the generator emits an empty non-generic companion static partial class with the same
base name for every generic control. Any generated `PropertyKey` fields are emitted into that
companion rather than the generic class. Key fields are named after the binding with a `Property`
suffix:

```csharp
// PropertyKeys for ComboBox<> live here rather than on the generic class
// to avoid per-closed-type static field duplication.
public static partial class ComboBox {
	public static readonly PropertyKey<int> ExampleProperty = new(..., typeof(ComboBox<>), ...);
}
```

The companion is generated even when the generic control has no generated property keys.
Hand-written static members can be added through a matching partial companion when a generic control
needs them. The generated `InitializeControls()` runs the static constructor of both the open
generic type and its companion so keys are registered before style sheets are parsed.

### Generated-code surface

Generated code is compiled into the application's assembly, so the library members it uses must be
public. They are isolated in the `ZurfurGui.Generated` namespace and marked
`[EditorBrowsable(Never)]`, so application code does not see them in IntelliSense:

- `ZuiControllable` extends the application-facing `Controllable` with the members only generated
  code implements: `TypeName`, `TypeNamespace`, `TypeUses`, and `ZuiPropertyInfo`. Every generated
  controller implements it.
- `ZuiRuntime` has the only loader calls that generated code makes: `Load`, `RegisterControl`, and
  `RegisterDataController`.
- `ZuiWorkerRuntime` has the registrations made by generated worker code: `RegisterCreate`,
  `RegisterMethod`, and `RegisterVoidMethod`. It handles MemoryPack serialization of arguments and
  results and coordinates with `WorkerHost`.
- `ZuiRemoteConnection` is the caller side of one remote object. The generated proxy holds one and
  calls `CreateAsync`, `Call`, `CallVoid`, `Dispose`, and `DisposeAsync` on it.

These are not an application API. The generator and library ship in the same package, so an
application always gets matching versions. Members may change before 1.0. `Loader` itself keeps only
the JSON serialization members public, and its other members are internal.

#### Compatibility policy

A third-party control library is compiled with the generator, so its generated code is baked into its
DLL and may run against a newer ZurfurGui than it was built with. After 1.0, the types below are
additive-only: never remove members or change signatures, add new overloads or members instead.

| Type | What generated code uses | Compatibility rule |
|---|---|---|
| `ZuiRuntime` | `Load`, `RegisterControl`, `RegisterDataController` | Never remove or change signatures. Add new methods or overloads only. |
| `ZuiWorkerRuntime` | `RegisterCreate`, `RegisterMethod`, `RegisterVoidMethod` | Same rule as `ZuiRuntime`. |
| `ZuiRemoteConnection` | `Worker`, `Id`, `CreateAsync`, `Call`, `CallVoid`, `Dispose`, `DisposeAsync` | Same rule as `ZuiRuntime`. |
| `ZuiControllable` | `TypeName`, `TypeNamespace`, `TypeUses`, `ZuiPropertyInfo` | Never remove members. New members need default interface implementations. |
| `Controllable` | `View`, `ContentHost`, `SetDataProperty`, `OnAttach`, `OnDetach` | Same rule; it is also implemented by handwritten controls. |
| `ZuiPropertyInfo` | Constructed in the generated property dictionary | Keep the constructor and shape stable. |
| `TextLines` | Constructed for `TypeUses` | Keep the constructor stable. |
| `PropertyKey<T>`, `Properties`, `View`, and other `Base`, `Property`, and `Controls` types named by generated code | Property key declarations and `PropertiesAccessor` | Keep the members used by the emitters stable. Check the emitter output when changing them. |
| `ThemeManager.RegisterTheme` | Emitted in `InitializeControls` | Keep the signature stable. |

Everything else is internal and can change freely.

#### Planned version check

Not implemented yet; planned before 1.0. `ZuiRuntime.Version` is a constant that is bumped whenever
generated-code surface is added. The generator emits an assembly attribute with the minimum runtime
version the generated code needs. `ZuiRuntime` checks once per assembly that the minimum is not
greater than `ZuiRuntime.Version`, and otherwise throws an error telling the user to upgrade
ZurfurGui. Older generated code on a newer library is allowed because the surface is additive-only.
This turns a `MissingMethodException` in the middle of loading into one clear message at startup.

### Diagnostics

The generator reports these diagnostics:

| Id | Meaning |
|---|---|
| `ZUI001` | A JSON parsing error, reported with the line and column. |
| `ZUI002` | An error while collecting a file, such as a missing key, a bad `bind` value, or a namespace mismatch. |
| `ZUI003` | An internal error during controller generation. |
| `ZUI004` | An exception while emitting the controller or data class. |
| `ZUI005` | The project has generated controls, themes, or worker methods but no `ZurfurMain` class. |
| `ZUI007` | A class with `[WorkerMethod]` isn't a top-level, non-generic, non-static, non-abstract, `public` or `internal` class, has no `public` or `internal` parameterless constructor, or the generated `<Class>Proxy` type already exists. |
| `ZUI008` | A `[WorkerMethod]` is static, is generic, would generate `CreateAsync` or `DisposeAsync`, isn't `public` or `internal`, is overloaded, is `async void`, has more than 8 parameters, would generate the same name as another worker method (`Foo` and `FooAsync`), or has a parameter named `cancellationToken`. |
| `ZUI009` | A `[WorkerMethod]` parameter or result has an unsupported type, or is `ref`, `out`, or `in`. |

### Source map

- `ZurfurGuiGen/GenerateZui.cs`: source generator entry point; wires up ZUI and ZTH pipelines.
- `ZurfurGuiGen/ZuiInput.cs`: collects data from `.zui` / `.zth` files into `ZuiFileInfo`; parses
  generic `$controller` syntax, `where` constraints, and top-level `#comment` into metadata fields.
  Validates code-behind namespaces.
- `ZurfurGuiGen/ZuiSchema.cs`: parses `$data` bindings, named-control discovery, `#comment`
  injection per binding, and control-name-to-C#-type translation (including generic forms).
- `ZurfurGuiGen/ZuiEmitController.cs`: emits the controller class, `InitializeControl`,
  `DataContext` property, `PropertiesAccessor`, `OnDataContextPropertyChanged`,
  `SyncAllPropertiesToView`, and `SetDataProperty`; handles generic class headers and always emits
  non-generic companion classes for generic controls.
- `ZurfurGuiGen/ZuiEmitData.cs`: emits `<ViewName>Data` concrete data classes; handles generic data
  classes and top-level doc comment propagation.
- `ZurfurGuiGen/ZuiEmitMain.cs`: emits `ZurfurMain.InitializeControls()` — control registration,
  concrete data-controller factory registration, open generic control registration (by bare name),
  closed generic control registration (by bare name, resolved at runtime), theme registration, and
  `RunClassConstructor` calls for open generic types.
- `ZurfurGuiGen/ZuiEmit.cs`: shared code-emission helpers.
- `ZurfurGuiGen/ZuiEmitWorker.cs`: finds `[WorkerMethod]` methods, validates them, and emits the
  worker proxy classes and registrations, `<Class>.Worker.g.cs`.
  See [Workers](workers.md).
- `ZurfurGuiGen/ZuiDiagnostic.cs`: diagnostic creation.
- `ZurfurGuiGen/Json.cs`: generator JSON parser (does not use `System.Text.Json`); captures
  comments and injects them as `#comment` into adjacent dictionaries, and uses explicit
  `RemoveKeys` calls before generator-only metadata is embedded in generated `.cs` files.
