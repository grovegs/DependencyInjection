# GroveGames.DependencyInjection

A lightweight dependency injection framework for .NET, Unity, and Godot with build-time validation and lifecycle phases. Built for games, where startup order and per-frame cost matter.

[![Build Status](https://github.com/grovegs/DependencyInjection/actions/workflows/release.yml/badge.svg)](https://github.com/grovegs/DependencyInjection/actions/workflows/release.yml)
[![Checks](https://github.com/grovegs/DependencyInjection/actions/workflows/checks.yml/badge.svg)](https://github.com/grovegs/DependencyInjection/actions/workflows/checks.yml)
[![Latest Release](https://img.shields.io/github/v/release/grovegs/DependencyInjection)](https://github.com/grovegs/DependencyInjection/releases/latest)
[![NuGet](https://img.shields.io/nuget/v/GroveGames.DependencyInjection)](https://www.nuget.org/packages/GroveGames.DependencyInjection)

---

## Features

- **Build-Time Validation**: Missing registrations, duplicate service types and circular dependencies fail when the container is built, not during gameplay
- **Lifecycle Phases**: Sync and async pre-initialize, initialize and post-initialize phases; Unity and Godot add per-frame updates
- **Automatic Detection**: Lifecycle interfaces and `IDisposable` are picked up from the implementation; there is nothing extra to register
- **Scoped Containers**: Child containers per scene that resolve from their parent and are disposed with the scene
- **Low Overhead**: Constructors are discovered once at build time and singleton resolves do not allocate
- **Source Generated**: Registered constructors and `[Inject]` methods are called through generated code instead of reflection, so IL2CPP code stripping and Native AOT trimming keep them
- **Native AOT Compatible**: Trimming and AOT analyzers enabled on .NET 8 and later
- **Unity Integration**: Available as a Unity package
- **Godot Integration**: Available as a Godot addon

## .NET

Install via NuGet:

```bash
dotnet add package GroveGames.DependencyInjection
```

### Registering Services

```csharp
using GroveGames.DependencyInjection;

var builder = new ContainerBuilder();
builder.AddSingleton<IAudioPlayer, AudioPlayer>();
builder.AddSingleton<GameLoop>();
builder.AddTransient<Enemy>();
builder.AddSingleton(settings);
builder.AddSingleton<IGateway>(resolver => new Gateway(resolver.Resolve<IClock>(), settings.Url));

using var root = builder.Build();
await root.InitializeAsync(cancellationToken);
```

Each registration binds exactly one service type: `AddSingleton<T>()` binds `T` and `AddSingleton<TService, TImplementation>()` binds `TService`. A singleton is one instance per container, so a child container can register its own. Value types work like any other service, for example `builder.AddSingleton(new GameModeConfig(...))` and `resolver.Resolve<GameModeConfig>()`. To expose one instance under another type, register an alias factory:

```csharp
builder.AddSingleton<ElephantAds>();
builder.AddSingleton<IAds>(resolver => resolver.Resolve<ElephantAds>());
```

A container never disposes or initializes an instance that it or a parent container already owns, so aliases are safe.

### Lifecycle

| Order | Interface                 | Method                                             |
| ----- | ------------------------- | -------------------------------------------------- |
| 1     | `IPreInitializable`       | `void PreInitialize()`                             |
| 2     | `IAsyncPreInitializable`  | `ValueTask PreInitializeAsync(CancellationToken)`  |
| 3     | `IInitializable`          | `void Initialize()`                                |
| 4     | `IAsyncInitializable`     | `ValueTask InitializeAsync(CancellationToken)`     |
| 5     | `IPostInitializable`      | `void PostInitialize()`                            |
| 6     | `IAsyncPostInitializable` | `ValueTask PostInitializeAsync(CancellationToken)` |

Each phase finishes before the next one starts: its sync methods run first, then its async methods are awaited one at a time. Entries run in registration order within a step. Every entry point is constructed, with its dependencies injected, before any phase runs, so a constructor only receives dependencies and must not use them. To use another service's initialized state, initialize in a later step than it: an `InitializeAsync` can rely on any `Initialize`, but an `Initialize` that needs an `InitializeAsync` result belongs in `PostInitialize`. Lifecycle interfaces are detected on singletons only, on the registered type: a factory singleton is initialized only when its registered type has an initialization interface, and updated only through the update interfaces its registered type has. `AddSingleton<IGateway>(r => new Gateway(...))` is never initialized or updated even when `Gateway` implements them, so register it as `Gateway` (the analyzer warns, GGDI008). If any initializer throws, the container never finishes initializing, so neither it nor its children are ever updated; build a new container.

### Updates

| Interface             | Method                                      |
| --------------------- | ------------------------------------------- |
| `IPreFrameUpdatable`  | `void PreFrameUpdate(DeltaTime deltaTime)`  |
| `IFrameUpdatable`     | `void FrameUpdate(DeltaTime deltaTime)`     |
| `IPostFrameUpdatable` | `void PostFrameUpdate(DeltaTime deltaTime)` |
| `IPhysicsUpdatable`   | `void PhysicsUpdate(DeltaTime deltaTime)`   |

`DeltaTime` carries both times, and each use says which one it means: `Scaled` follows the engine's time scale, for gameplay, and `Unscaled` is real time, for UI, pause menus and anything that must keep moving while the game is slowed or paused. In `PhysicsUpdate` they are the fixed physics step with and without the time scale. A paused Godot `SceneTree` stops these updates entirely; `Unscaled` keeps moving when the time scale is 0. In Unity, `Unscaled` is capped at `Time.maximumDeltaTime`, as Unity caps the scaled delta, so a long frame does not make real-time animations jump to their end.

```csharp
public void FrameUpdate(DeltaTime deltaTime)
{
    _position += _velocity * deltaTime.Scaled;
    _pauseMenu.Animate(deltaTime.Unscaled);
}
```

Containers are not thread-safe: resolve, inject and update a container from one thread.

A container implements these interfaces too: its `PreFrameUpdate`, `FrameUpdate`, `PostFrameUpdate` and `PhysicsUpdate` run that method on its own singletons, then on each initialized child container, until it is disposed. A container that has not finished `InitializeAsync` is skipped. The Unity and Godot packages call them on the root container every frame, so scene containers and child containers you create with `CreateChild` are updated once initialized; a plain .NET host calls them itself. If an updatable throws, the rest still run, and the errors are thrown together as an `AggregateException` after the phase. A container that finishes initializing during a frame starts updating from the next phase. Don't forward updates to child containers yourself, since their parent already updates them, and don't update a container from inside its own update: that throws `InvalidOperationException`. Each frame every container runs `PreFrameUpdate` before any container runs `FrameUpdate`, `PostFrameUpdate` runs after the engine's own per-frame scripts, and `PhysicsUpdate` runs on the physics step.

### Child Containers

```csharp
using var scene = root.CreateChild(builder => builder.AddSingleton<Level>());
await scene.InitializeAsync(cancellationToken);
```

Disposing a container cancels a pending initialization, disposes its children and then disposes every instance it created in reverse creation order. Instances passed to `AddSingleton(instance)` are owned by the caller and are not disposed.

A transient belongs to the container it is resolved from, so a parent's transient resolved from a scene container is disposed with the scene, and a transient's factory receives that container, so what it resolves belongs to it too. A transient created for a singleton belongs to the singleton's container. A container keeps every `IDisposable` transient it creates until it is disposed, so resolve many short-lived disposables from a child container you dispose, rather than from the root.

`InitializeAsync` runs once. If it fails or is cancelled, it can't be run again on the same container, because some instances may already have run their phases; build a new container instead.

### Resolving All Implementations

`ResolveAll<T>()` returns every singleton of a container whose implementation is a `T`, in registration order, without instances owned by a parent container. The engine integrations use it to collect per-frame objects, and it works the same for your own interfaces:

```csharp
var tickables = container.ResolveAll<ITickable>();
```

### Method Injection

Objects the container does not construct, such as engine components, receive dependencies through `[Inject]` methods. A type the container constructs gets its dependencies through the constructor only; its `[Inject]` methods are never called (the analyzer warns, GGDI007). Methods declared on a base class run before the derived class's:

```csharp
public sealed class HealthBar
{
    [Inject]
    public void Construct(IPlayer player)
    {
    }
}

container.Inject(healthBar);
```

Instances passed to `AddSingleton(instance)` are injected once when the container is built. `Inject` does nothing for an instance that the container or a parent already manages, so injecting a whole scene never injects a registered instance twice.

### Source Generation

The package includes a source generator that runs in every project referencing it, with nothing to configure. For each type registered with `AddSingleton<T>()`, `AddTransient<T>()`, their two type argument forms or `typeof(...)`, and for each class with `[Inject]` methods, it generates code that calls the constructor and the methods directly. The container picks the generated code up when it is built.

Anything the generator cannot call directly still works through reflection: private types and types nested in them, types registered only from an assembly other than the one that defines them, and registrations inside generic methods such as `AddSingleton<T>()` with a type parameter. On IL2CPP with a high managed stripping level, preserve those types with `[Preserve]` or a `link.xml`. `[Inject]` constructors and methods never need it, because the Unity package writes them to a `link.xml` before every build.

### Analyzers

The package also reports mistakes the compiler can already see, instead of leaving them to fail when the container is built or to be skipped silently:

| ID      | Severity | Reported for                                                                                               |
| ------- | -------- | ---------------------------------------------------------------------------------------------------------- |
| GGDI001 | Error    | An abstract class or interface registered as an implementation                                             |
| GGDI002 | Error    | A registered implementation without a public constructor                                                   |
| GGDI003 | Warning  | An `[Inject]` constructor or method that is never called because it is not public, is static or is generic |
| GGDI004 | Error    | A constructor or `[Inject]` method with a `ref`, `in` or `out` parameter                                   |
| GGDI005 | Warning  | More than one `[Inject]` constructor on a type                                                             |
| GGDI006 | Disabled | A registered type that is constructed through reflection instead of generated code                         |
| GGDI007 | Warning  | A registered type has `[Inject]` methods, which are never called on types the container constructs         |
| GGDI008 | Warning  | A factory registered as an interface creates a type whose lifecycle interfaces the registered type lacks   |
| GGDI009 | Error    | An open generic type is registered                                                                         |

GGDI006 lists the types that the [source generator](#source-generation) cannot cover, which are the ones to preserve for IL2CPP code stripping. Turn it on in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.GGDI006.severity = suggestion
```

Missing registrations and circular dependencies are only known once installers are combined at runtime, so they are still reported when the container is built.

### Core Components

- **`ContainerBuilder`**: Collects registrations and builds a validated root container
- **`IContainer`**: Resolves services, runs lifecycle phases, runs per-frame updates for itself and its children, and owns created instances; `AddDisposable` hands any other cleanup to the container
- **`IObjectResolver`**: `Resolve`, `ResolveAll`, `Inject` and `AddDisposable`; it is what factories and services receive
- **`IInstaller`**: Groups registrations for a container or child container

## Unity

There are two installation steps required to use it in Unity.

1. Install `GroveGames.DependencyInjection` from NuGet using [NuGetForUnity](https://github.com/GlitchEnzo/NuGetForUnity). Open Window from NuGet → Manage NuGet Packages, search "GroveGames.DependencyInjection" and press Install.

2. Install the `GroveGames.DependencyInjection.Unity` package by referencing the git URL:

    ```text
    https://github.com/grovegs/DependencyInjection.git?path=src/GroveGames.DependencyInjection.Unity/Packages/com.grovegames.dependencyinjection
    ```

3. Create a `csc.rsp` file in your `Assets/` directory with the following content to enable C# 10 features:

    ```text
    -langversion:10
    -nullable:enable
    ```

The NuGet package also contains the [source generator](#source-generation). Unity runs it only when `GroveGames.DependencyInjection.Generator.dll` under `Assets/Packages` has the `RoslynAnalyzer` asset label; add the label in the Inspector if NuGetForUnity did not. Without it everything still works through reflection.

### Root Installer

Derive from `RootInstaller`, create an asset for it and assign it in Edit → Project Settings → GroveGames → Dependency Injection. A project has one root installer; register everything that lives for the whole application in it. Settings are stored as a ScriptableObject in `Assets/Settings/GroveGames/DependencyInjectionSettings.asset` and registered as a preloaded asset in Player Settings, so every build profile ships them. An asset left in the old `Assets/Settings/Resources/GroveGames/` folder is moved there automatically.

```csharp
using GroveGames.DependencyInjection;
using GroveGames.DependencyInjection.Unity;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Root Installer")]
public sealed class GameRootInstaller : RootInstaller
{
    [SerializeField] private AudioOutput _audioOutputPrefab;

    public override void Install(IContainerBuilder builder)
    {
        builder.AddSingleton(resolver => resolver.Instantiate(_audioOutputPrefab));
        builder.AddSingleton<IAudioPlayer, AudioPlayer>();
    }
}
```

The root container is built before the first scene loads and initialized asynchronously.

### Scene Installers

Add components derived from `SceneInstaller` to an active root GameObject of a scene. In the first installer's `Awake`, which runs at execution order `int.MinValue` before other scripts, every active root GameObject of the scene is deactivated so no other `Awake`, `OnEnable` or `Start` runs yet. Once the root has finished initializing and the scene has started, a child container of the root is built from every installer in the scene, `[Inject]` methods are called on every `MonoBehaviour` of the scene, and the container is fully initialized. Only then are the root GameObjects reactivated, so scene scripts start with their dependencies injected and every initializer complete. If initialization fails, the error is logged and the scene is started anyway. The container is disposed as soon as the scene's installers are destroyed, so nothing updates against destroyed objects while the scene unloads. Subclasses that override `Awake` or `OnDestroy` must call the base method. Scripts that another package or Project Settings → Script Execution Order places at `int.MinValue` too may run first; they are not injected and do not wait for initialization.

```csharp
public sealed class BattleInstaller : SceneInstaller
{
    [SerializeField] private BattleView _view;

    public override void Install(IContainerBuilder builder)
    {
        builder.AddSingleton(_view);
        builder.AddSingleton<BattleController>();
    }
}
```

The [update interfaces](#updates) are called from the player loop, so no `MonoBehaviour` lifecycle methods are needed: `PreFrameUpdate` and `FrameUpdate` after every `MonoBehaviour.Update`, `PostFrameUpdate` after every `LateUpdate`, and `PhysicsUpdate` on the fixed timestep after the physics simulation step, so forces set there take effect on the next step. The names order the container's own phases, not Unity's: `PreFrameUpdate` runs after `MonoBehaviour.Update`, not before it.

#### Loading Scenes

A scene that is already the active scene when its installer wakes up starts right away. Any other scene starts as soon as it becomes the active scene, or at the beginning of the next frame, whichever comes first. Calling `ContainerBootstrapper.WhenSceneReadyAsync` does not start it, so a loader may start waiting before making the scene active. A loader that loads a scene additively and then makes it active therefore initializes its container with that scene active, so objects created during initialization, even with `new GameObject`, land in the new scene and not in the loading scene.

Scene loaders do not need to know about containers, but a loader that should keep its loading screen up until the new scene is ready can wait for it, after making the scene active. `ContainerBootstrapper.WhenSceneReadyAsync` completes with `true` once the scene's container is initialized and its objects are reactivated, with `true` immediately for a loaded scene without installers, and with `false` if initialization failed or the scene was unloaded first.

```csharp
public async Task ChangeSceneAsync(string sceneName)
{
    var previous = SceneManager.GetActiveScene();
    await SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
    var scene = SceneManager.GetSceneByName(sceneName);

    SceneManager.SetActiveScene(scene);
    await ContainerBootstrapper.WhenSceneReadyAsync(scene);
    await SceneManager.UnloadSceneAsync(previous);
}
```

Objects created through `Instantiate` by a scene container, or by a container created from it, are placed in that container's scene, whichever scene is active.

#### Code Outside Containers

Scene objects and objects created through `Instantiate` are injected automatically. For objects created elsewhere, such as by another package's `Object.Instantiate`, look up the container of their scene and inject them, or resolve from it directly. `ContainerRegistry.TryGet` returns the scene's container, or the root container for a scene without installers, and only once that container is initialized.

```csharp
if (ContainerRegistry.TryGet(instance.scene, out var resolver))
{
    resolver.InjectGameObject(instance);
}
```

Services do not need the registry: every container registers itself as `IObjectResolver`, so a service that creates objects takes it as a constructor parameter. Code without a scene, such as a `ScriptableObject`, can use `ContainerRegistry.Root`, which is `null` until the root container is initialized.

### Unity Components

Unity types live in the `GroveGames.DependencyInjection.Unity` namespace.

- **`RootInstaller`**: ScriptableObject installer for the root container
- **`SceneInstaller`**: MonoBehaviour installer for a scene container
- **`ContainerBootstrapper`**: Builds and initializes the root and scene containers. `WhenSceneReadyAsync(Scene)` waits for a scene's container
- **`ContainerRegistry`**: Finds initialized containers: `Root` and `TryGet(Scene)`. Containers are returned as `IObjectResolver`, so they cannot be disposed from outside
- **`UnityDependencyInjectionSettings`**: ScriptableObject holding the root installer; implements the core `IDependencyInjectionSettings`
- **`Instantiate`**: Creates a component from a prefab or on a new GameObject and injects `[Inject]` methods on every `MonoBehaviour` of it before `Awake` runs. The container that created it owns the GameObject and destroys it when disposed, after the component itself; GameObjects the game destroys first are dropped from the container, so spawning and destroying objects does not grow it. Without a parent, it is placed in the scene of a scene container, or kept across scene loads for the root container
- **`InjectGameObject`**: Injects `[Inject]` methods on every `MonoBehaviour` of an existing hierarchy

### Code Stripping

`[Inject]` methods that the source generator can't call directly are called through reflection, so the editor adds every `[Inject]` method to the linker's preserve list when a player is built. They survive managed code stripping at every level without a `link.xml` or `[Preserve]` in game code.

## Godot

Install via NuGet:

```bash
dotnet add package GroveGames.DependencyInjection
```

Download the Godot addon from the [latest release](https://github.com/grovegs/DependencyInjection/releases/latest) and extract it to your project's `addons` folder. Enable the addon in Project Settings → Plugins, which registers the `ContainerBootstrapper` autoload.

```text
res://
├── addons/
│   └── GroveGames.DependencyInjection/
│       ├── plugin.cfg
│       └── ...
└── ...
```

### Root Installer

Derive from `RootInstaller`, create a resource for it and assign it as the `RootInstaller` of a `DependencyInjectionSettingsResource`. A project has one root installer. The settings resource path is stored in project settings under `grove_games/dependency_injection/settings_resource`.

```csharp
using Godot;
using GroveGames.DependencyInjection;
using GroveGames.DependencyInjection.Godot;

[GlobalClass]
public partial class GameRootInstaller : RootInstaller
{
    public override void Install(IContainerBuilder builder)
    {
        builder.AddSingleton<IAudioPlayer, AudioPlayer>();
    }
}
```

### Scene Installers

Add a node derived from `SceneInstaller` to a scene. The installer belongs to the scene of its owner, or to itself when it has no owner. When it enters the tree, before any node of the scene runs `_Ready`:

- a child container of the root is built from every installer of that scene,
- `[Inject]` methods are called on every node of the scene, except nodes of nested scenes with their own installers, which their own container injects,
- the scene root's `ProcessMode` is set to `Disabled`.

Once the root and the scene container finish initializing, the previous `ProcessMode` is restored, so `_Process`, `_PhysicsProcess` and input only start after every initializer is complete. `_Ready` still runs immediately, as Godot calls it when nodes enter the tree: dependencies are injected by then, but their initializers may still be running. If initialization fails, the error is pushed and processing starts anyway. The container is disposed when the scene root exits the tree.

```csharp
public sealed partial class MainInstaller : SceneInstaller
{
    [Export] private PlayerNode _player;

    public override void Install(IContainerBuilder builder)
    {
        builder.AddSingleton(_player);
    }
}
```

### Godot Components

Godot types live in the `GroveGames.DependencyInjection.Godot` namespace.

- **`RootInstaller`**: Resource installer for the root container
- **`SceneInstaller`**: Node installer for a scene container
- **`ContainerBootstrapper`**: Autoload that builds containers and calls the [update interfaces](#updates) on their singletons: `PreFrameUpdate` and `FrameUpdate` before any other node's `_Process`, `PostFrameUpdate` after every node's `_Process`, and `PhysicsUpdate` from `_PhysicsProcess`. `WhenSceneReadyAsync(Node)` completes with `true` once the scene containing the node is initialized
- **`ContainerRegistry`**: Finds initialized containers: `Root`, which is `null` until the root container is initialized, and `TryGet(Node)`, which returns the container of the node's scene, or the root for nodes outside scenes with installers, once it is initialized
- **`DependencyInjectionSettingsResource`**: Resource holding the root installer; implements the core `IDependencyInjectionSettings`
- **`InjectTree`** and **`Instantiate`**: Inject `[Inject]` methods on a node tree

## Performance

Measured with BenchmarkDotNet on .NET 10 against Microsoft.Extensions.DependencyInjection (`sandbox/DotnetBenchmark`):

| Benchmark                 | GroveGames | Microsoft | Allocated (GroveGames / Microsoft) |
| ------------------------- | ---------- | --------- | ---------------------------------- |
| Singleton resolve         | 5.0 ns     | 3.2 ns    | 0 B / 0 B                          |
| Transient resolve, 3 deps | 32.8 ns    | 6.4 ns    | 24 B / 24 B                        |
| Factory resolve           | 9.6 ns     | 8.3 ns    | 24 B / 24 B                        |
| Build, 4 registrations    | 906 ns     | 783 ns    | 2736 B / 5664 B                    |

These numbers were measured before constructors were source generated; run `sandbox/DotnetBenchmark` for current results. Generated code is plain C#, so the same code runs on IL2CPP and Native AOT, where runtime code generation is not available.

---

## Agent Skills

The package ships an agent skill, `grovegames-dependencyinjection`, with the rules for game code that uses it.

- **Unity:** the package's `Skills~` folder.
- **Godot:** the addon's `skills` folder.
- **.NET:** `skills/grovegames-dependencyinjection/SKILL.md` in the NuGet package.

## Development

```bash
dotnet test
```

---

## Contributing

Contributions are welcome. Please read the [contribution guide](https://github.com/grovegs/.github/blob/main/CONTRIBUTING.md) first.

---

## License

Copyright © Grove Games. GroveGames.DependencyInjection is open source under the [MIT license](LICENSE).

[![Grove Games](https://raw.githubusercontent.com/grovegs/.github/main/images/grove-games.svg)](https://grove.gs)
