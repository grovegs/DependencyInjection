using GroveGames.DependencyInjection;

public sealed class Level : IPostInitializable, ITickable, IDisposable
{
    private readonly Game _game;

    public Level(Game game)
    {
        _game = game;
    }

    public void PostInitialize()
    {
        Console.WriteLine("Level started");
    }

    public void Tick(float deltaTime)
    {
        Console.WriteLine("Level ticked");
    }

    public void Dispose()
    {
        Console.WriteLine("Level disposed");
    }
}
