using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Truancy.Tests;

public sealed class SemesterSessionTests : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private DbContextOptions<SemesterDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("TRUANCY_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _container = new PostgreSqlBuilder("postgres:16").Build();
            await _container.StartAsync();
            connectionString = _container.GetConnectionString();
        }
        else
        {
            connectionString = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = $"truancy_test_{Guid.NewGuid():N}"
            }.ConnectionString;
        }

        _options = new DbContextOptionsBuilder<SemesterDbContext>().UseNpgsql(connectionString).Options;
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        else if (_options is not null)
        {
            await using var database = new SemesterDbContext(_options);
            await database.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task ResumeRestoresProgressAndMatchesUninterruptedSimulation()
    {
        const int checkpoint = 15;
        SemesterSession initial;
        await using (var database = new SemesterDbContext(_options))
        {
            var session = new SemesterSessionService(database, new AttendAllStrategy());
            await session.InitializeAsync(resume: false);
            initial = await ReadSessionAsync(database);
            Assert.Equal(0, initial.Day);
            Assert.Equal(Subjects.All.Length, initial.Teachers.Count);
            Assert.Empty(initial.Observations);

            for (var day = 1; day <= checkpoint; day++)
            {
                await session.AdvanceDayAsync();
            }
        }

        var history = new History();
        var teachers = initial.Teachers.ToDictionary(
            item => item.Subject,
            item => new Teacher(item.Rule, item.A, item.B));
        var uninterrupted = new SemesterSimulator(
            teachers, new RandomSource(initial.Seed), new AttendAllStrategy(), history, history);

        for (var day = 1; day <= checkpoint; day++)
        {
            uninterrupted.AdvanceDay();
        }

        await using var resumedDatabase = new SemesterDbContext(_options);
        var resumed = new SemesterSessionService(resumedDatabase, new AttendAllStrategy());
        await resumed.InitializeAsync(resume: true);
        Assert.Equal(checkpoint, resumed.Simulator.Day);
        Assert.Equal(uninterrupted.TotalPleasure, resumed.Simulator.TotalPleasure);
        Assert.False(resumed.Simulator.Expelled);
        AssertState(await ReadSessionAsync(resumedDatabase));

        while (!uninterrupted.Finished)
        {
            uninterrupted.AdvanceDay();
            await resumed.AdvanceDayAsync();
        }

        AssertState(await ReadSessionAsync(resumedDatabase));
        Assert.True(resumed.Simulator.Finished);
        Assert.Equal(100, resumed.Simulator.Day);
        await using var finishedDatabase = new SemesterDbContext(_options);
        var finished = new SemesterSessionService(finishedDatabase, new AttendAllStrategy());
        await Assert.ThrowsAsync<InvalidOperationException>(() => finished.InitializeAsync(resume: true));

        void AssertState(SemesterSession saved)
        {
            Assert.Equal(initial.Id, saved.Id);
            Assert.Equal(initial.Seed, saved.Seed);
            Assert.Equal(uninterrupted.Day, saved.Day);
            Assert.Equal(uninterrupted.TotalPleasure, saved.TotalPleasure);
            Assert.Equal(uninterrupted.Expelled, saved.Expelled);
            Assert.Equal(
                initial.Teachers.OrderBy(item => item.Subject).Select(item => (item.Subject, item.Rule, item.A, item.B)),
                saved.Teachers.OrderBy(item => item.Subject).Select(item => (item.Subject, item.Rule, item.A, item.B)));
            Assert.Equal(
                from day in Enumerable.Range(1, uninterrupted.Day)
                from subject in Subjects.All.Order()
                select (day, subject, history.WasAsked(day, subject)),
                saved.Observations.OrderBy(item => item.Day).ThenBy(item => item.Subject)
                    .Select(item => (item.Day, item.Subject, item.Asked)));
        }
    }

    private static Task<SemesterSession> ReadSessionAsync(SemesterDbContext database) =>
        database.Sessions.AsNoTracking().Include(item => item.Teachers)
            .Include(item => item.Observations).AsSingleQuery().SingleAsync();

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
        Assert.Equal(42, await queue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 42, ct));
        Assert.Equal(81, await queue.GetTeacherSeedAsync(sessionId, Subject.Physics, 81, ct));
        await using var restartedDataSource = NpgsqlDataSource.Create(database.Database.GetConnectionString()!);
        var restartedQueue = new LessonQueue(restartedDataSource);
        Assert.Equal(42, await restartedQueue.GetTeacherSeedAsync(sessionId, Subject.Calculus, 99, ct));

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
    public async Task ExpulsionAfterResumePersistsResetAndEndsSession()
    {
        const Subject skipped = Subject.Calculus;
        var seed = Enumerable.Range(1, 100).First(candidate =>
        {
            var random = new RandomSource(candidate);
            return random.NextDouble() >= 0.5 && random.NextDouble() < 0.5;
        });

        await using (var database = new SemesterDbContext(_options))
        {
            await database.Database.EnsureCreatedAsync();
            var initial = new SemesterSession { Seed = seed };
            initial.Teachers.AddRange(Subjects.All.Select(subject => new SessionTeacher
            {
                Subject = subject,
                Rule = subject == skipped ? TeacherRule.Random50 : TeacherRule.CopyA,
                A = subject
            }));
            database.Sessions.Add(initial);
            await database.SaveChangesAsync();

            var session = new SemesterSessionService(database, new SkipSubjectStrategy(skipped));
            await session.InitializeAsync(resume: true);
            await session.AdvanceDayAsync();
            Assert.Equal(2, session.Simulator.TotalPleasure);
            Assert.False(session.Simulator.Expelled);
        }

        await using (var database = new SemesterDbContext(_options))
        {
            var resumed = new SemesterSessionService(database, new SkipSubjectStrategy(skipped));
            await resumed.InitializeAsync(resume: true);
            Assert.Equal(1, resumed.Simulator.Day);
            Assert.Equal(2, resumed.Simulator.TotalPleasure);
            await resumed.AdvanceDayAsync();
            Assert.Equal(2, resumed.Simulator.ExpulsionDay);
        }

        await using var finishedDatabase = new SemesterDbContext(_options);
        var saved = await ReadSessionAsync(finishedDatabase);
        Assert.True(saved.Expelled);
        Assert.Equal(2, saved.Day);
        Assert.Equal(0, saved.TotalPleasure);
        var finished = new SemesterSessionService(finishedDatabase, new AttendAllStrategy());
        await Assert.ThrowsAsync<InvalidOperationException>(() => finished.InitializeAsync(resume: true));
    }

    private sealed class AttendAllStrategy : ISkipStrategy
    {
        public bool[] DecideDay(int day, IReadOnlyStudentHistory history) =>
            Subjects.All.Select(_ => true).ToArray();
    }

    private sealed class SkipSubjectStrategy(Subject skipped) : ISkipStrategy
    {
        public bool[] DecideDay(int day, IReadOnlyStudentHistory history) =>
            Subjects.All.Select(subject => subject != skipped).ToArray();
    }
}
