using GroveGames.DependencyInjection;

var builder = new ContainerBuilder();
builder.AddSingleton<IClock, SystemClock>();
builder.AddSingleton<Game>();
using var root = builder.Build();
await root.InitializeAsync();

using var scene = root.CreateChild(sceneBuilder => sceneBuilder.AddSingleton<Level>());
await scene.InitializeAsync();

var tickables = new List<ITickable>();
tickables.AddRange(root.ResolveAll<ITickable>());
tickables.AddRange(scene.ResolveAll<ITickable>());

for (var frame = 0; frame < 3; frame++)
{
    for (var i = 0; i < tickables.Count; i++)
    {
        tickables[i].Tick(1f / 60f);
    }
}
