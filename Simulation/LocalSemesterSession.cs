namespace Truancy;

public interface ISemesterSession
{
    SemesterSimulator Simulator { get; }
    Task InitializeAsync(bool resume, CancellationToken cancellationToken = default);
    Task AdvanceDayAsync(CancellationToken cancellationToken = default);
}

public sealed class LocalSemesterSession(ISkipStrategy strategy) : ISemesterSession
{
    public SemesterSimulator Simulator { get; } = CreateSimulator(strategy, dayLimit: null);

    public Task InitializeAsync(bool resume, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task AdvanceDayAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Simulator.AdvanceDay();
        return Task.CompletedTask;
    }

    public static SemesterSimulator CreateSimulator(ISkipStrategy strategy, int? dayLimit)
    {
        var random = new RandomSource(Random.Shared.Next());
        var history = new History();
        return new(TeacherFactory.CreateTeachers(random), random, strategy, history, history, dayLimit);
    }
}
