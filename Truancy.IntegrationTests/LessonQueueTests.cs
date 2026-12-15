using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Truancy.Tests;

public sealed class LessonQueueTests : PostgresTest
{
    [Fact]
    public async Task QueueExposesResultsOnlyAfterAllSixLessonsAreConsumed()
    {
        await using var database = new SemesterDbContext(_options);
        await database.Database.EnsureCreatedAsync();
        await using var dataSource = NpgsqlDataSource.Create(database.Database.GetConnectionString()!);
        var queue = new LessonQueue(dataSource);
        var ct = CancellationToken.None;
        await queue.InitializeAsync(ct);

        var sessionId = Guid.NewGuid();
        var observation = new LessonObservation(Attended: true, Asked: true);
        foreach (var subject in Subjects.All.SkipLast(1))
        {
            await queue.EnqueueAsync(sessionId, 1, subject, observation, ct);
        }

        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.Equal(5, await queue.ConsumeAsync(ct));
        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));

        var lastSubject = Subjects.All[^1];
        await queue.EnqueueAsync(sessionId, 1, lastSubject, observation with { Asked = false }, ct);
        Assert.Null(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.Equal(1, await queue.ConsumeAsync(ct));

        var duplicate = await queue.EnqueueAsync(
            sessionId, 1, Subject.Calculus, new LessonObservation(false, false), ct);
        Assert.Equal(observation, duplicate);
        Assert.Equal(0, await queue.ConsumeAsync(ct));
        Assert.True(await queue.ReadCompletedDayAsync(sessionId, 1, Subject.Calculus, ct));
        Assert.False(await queue.ReadCompletedDayAsync(sessionId, 1, lastSubject, ct));
        Assert.Null(await queue.ReadCompletedDayAsync(Guid.NewGuid(), 1, Subject.Calculus, ct));
    }

    [Fact]
    public async Task TeacherSeedSurvivesReconnection()
    {
        await using var database = new SemesterDbContext(_options);
        await database.Database.EnsureCreatedAsync();
        await using var dataSource = NpgsqlDataSource.Create(database.Database.GetConnectionString()!);
        var queue = new LessonQueue(dataSource);
        var ct = CancellationToken.None;
        await queue.InitializeAsync(ct);

        var sessionId = Guid.NewGuid();
        Assert.Equal(42, await queue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 42, ct));
        Assert.Equal(81, await queue.GetTeacherSeedAsync(sessionId, Subject.Physics, 81, ct));
        await using var restartedDataSource = NpgsqlDataSource.Create(database.Database.GetConnectionString()!);
        var restartedQueue = new LessonQueue(restartedDataSource);
        Assert.Equal(42, await restartedQueue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 99, ct));
    }
}
