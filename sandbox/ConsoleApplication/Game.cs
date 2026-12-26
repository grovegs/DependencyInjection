using GroveGames.DependencyInjection;

public sealed class Game : IAsyncInitializable, IInitializable, ITickable, IDisposable
{
    private readonly IClock _clock;

    public Game(IClock clock)
    {
        _clock = clock;
    }

    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(10, cancellationToken);
        Console.WriteLine($"Game loaded at {_clock.Now:T}");
    }

    public void Initialize()
    {
        Console.WriteLine("Game initialized");
    }

    public void Tick(float deltaTime)
    {
        Console.WriteLine($"Game ticked {deltaTime:F4}");
    }

    public void Dispose()
    {
        Console.WriteLine("Game disposed");
    }
}
