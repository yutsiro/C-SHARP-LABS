using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Truancy.Tests;

public sealed class LessonQueueTests : PostgresTest
{
    [Fact]
    public async Task QueueExposesResultsOnlyAfterAllSixLessonsAreConsumed()
    {
        await using var dataSource = await CreateDataSourceAsync();
        var queue = new LessonQueue(dataSource);
        var sessionId = Guid.NewGuid();
        var ct = CancellationToken.None;

        foreach (var subject in Subjects.All.SkipLast(1))
        {
            await queue.EnqueueAsync(sessionId, 1, subject, new LessonObservation(true, true), ct);
        }

        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.Equal(5, await queue.ConsumeAsync(ct));
        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));

        var lastSubject = Subjects.All[^1];
        await queue.EnqueueAsync(sessionId, 1, lastSubject, new LessonObservation(true, false), ct);
        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.Equal(1, await queue.ConsumeAsync(ct));
        Assert.True(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.False(await queue.ReadCompletedDayAsync(sessionId, 1, lastSubject, ct));
    }

    [Fact]
    public async Task DuplicateLessonReturnsOriginalObservationWithoutReprocessing()
    {
        await using var dataSource = await CreateDataSourceAsync();
        var queue = new LessonQueue(dataSource);
        var sessionId = Guid.NewGuid();
        var ct = CancellationToken.None;

        await EnqueueCompletedDayAsync(queue, sessionId);
        var duplicate = await queue.EnqueueAsync(
            sessionId, 1, Subject.Calculus, new LessonObservation(false, false), ct);

        Assert.Equal(new LessonObservation(true, true), duplicate);
        Assert.Equal(0, await queue.ConsumeAsync(ct));
        Assert.True(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
    }

    [Fact]
    public async Task CompletedDayIsIsolatedBySession()
    {
        await using var dataSource = await CreateDataSourceAsync();
        var queue = new LessonQueue(dataSource);
        var sessionId = Guid.NewGuid();

        await EnqueueCompletedDayAsync(queue, sessionId);

        Assert.True(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, CancellationToken.None));
        Assert.Null(await queue.ReadCompletedDayAsync(Guid.NewGuid(), 1, Subject.Calculus, CancellationToken.None));
    }

    [Fact]
    public async Task TeacherSeedSurvivesReconnection()
    {
        await using var dataSource = await CreateDataSourceAsync();
        var queue = new LessonQueue(dataSource);
        var ct = CancellationToken.None;
        var sessionId = Guid.NewGuid();

        Assert.Equal(42, await queue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 42, ct));
        Assert.Equal(81, await queue.GetTeacherSeedAsync(sessionId, Subject.Physics, 81, ct));
        await using var restartedDataSource = NpgsqlDataSource.Create(dataSource.ConnectionString);
        var restartedQueue = new LessonQueue(restartedDataSource);
        Assert.Equal(42, await restartedQueue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 99, ct));
    }

    private async Task<NpgsqlDataSource> CreateDataSourceAsync()
    {
        await using var database = new SemesterDbContext(_options);
        await database.Database.EnsureCreatedAsync();
        var dataSource = NpgsqlDataSource.Create(database.Database.GetConnectionString()!);
        try
        {
            await new LessonQueue(dataSource).InitializeAsync(CancellationToken.None);
            return dataSource;
        }
        catch
        {
            await dataSource.DisposeAsync();
            throw;
        }
    }

    private static async Task EnqueueCompletedDayAsync(LessonQueue queue, Guid sessionId)
    {
        foreach (var subject in Subjects.All)
        {
            await queue.EnqueueAsync(sessionId, 1, subject, new LessonObservation(true, true), CancellationToken.None);
        }

        await queue.ConsumeAsync(CancellationToken.None);
    }
}
