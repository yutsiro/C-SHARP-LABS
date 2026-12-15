using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Truancy.Tests;

public sealed class SemesterSessionTests : PostgresTest
{
    [Fact]
    public async Task NewSemesterHasSixTeachersAndNoProgress()
    {
        var saved = await StartAsync(0);
        Assert.Equal(0, saved.Day);
        Assert.Equal(Subjects.All.Order(), saved.Teachers.Select(item => item.Subject).Order());
        Assert.Empty(saved.Observations);
    }

    [Fact]
    public async Task ResumeRestoresProgressAtCheckpoint()
    {
        var saved = await StartAsync(15);
        await using var database = new SemesterDbContext(_options);
        var resumed = await ResumeAsync(database);
        Assert.Equal(15, resumed.Simulator.Day);
        Assert.Equal(saved.TotalPleasure, resumed.Simulator.TotalPleasure);
        Assert.False(resumed.Simulator.Expelled);
    }

    [Fact]
    public async Task ResumedHistoryMatchesUninterruptedSemester()
    {
        var initial = await StartAsync(15);
        var history = new History();
        var teachers = initial.Teachers.ToDictionary(
            item => item.Subject, item => new Teacher(item.Rule, item.A, item.B));
        var reference = new SemesterSimulator(
            teachers, new RandomSource(initial.Seed), new AttendAllStrategy(), history, history);

        await using var database = new SemesterDbContext(_options);
        var resumed = await ResumeAsync(database);
        for (var day = 1; day <= 30; day++)
        {
            reference.AdvanceDay();
            if (day > initial.Day)
            {
                await resumed.AdvanceDayAsync();
            }
        }

        var saved = await ReadSessionAsync(database);
        Assert.Equal(
            from day in Enumerable.Range(1, 30)
            from subject in Subjects.All.Order()
            select (day, subject, history.WasAsked(day, subject)),
            saved.Observations.OrderBy(item => item.Day).ThenBy(item => item.Subject)
                .Select(item => (item.Day, item.Subject, item.Asked)));
    }

    [Fact]
    public async Task ResumeKeepsOriginalRulesAndSeed()
    {
        var before = await StartAsync(2);
        await using var database = new SemesterDbContext(_options);
        var resumed = await ResumeAsync(database);
        await resumed.AdvanceDayAsync();
        var after = await ReadSessionAsync(database);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Seed, after.Seed);
        Assert.Equal(
            before.Teachers.OrderBy(t => t.Subject).Select(t => (t.Subject, t.Rule, t.A, t.B)),
            after.Teachers.OrderBy(t => t.Subject).Select(t => (t.Subject, t.Rule, t.A, t.B)));
    }

    [Fact]
    public async Task CompletedSemesterCannotResume()
    {
        await StartAsync(SemesterSimulator.SemesterDays);
        await using var database = new SemesterDbContext(_options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ResumeAsync(database));
    }

    [Fact]
    public async Task ExpulsionAfterResumeResetsSavedPleasure()
    {
        await PrepareSkippedLessonAsync();
        await using var database = new SemesterDbContext(_options);
        var resumed = await ResumeAsync(database, new SkipSubjectStrategy(Subject.Calculus));
        Assert.Equal(2, resumed.Simulator.TotalPleasure);
        await resumed.AdvanceDayAsync();
        var saved = await ReadSessionAsync(database);
        Assert.True(saved.Expelled);
        Assert.Equal(2, saved.Day);
        Assert.Equal(0, saved.TotalPleasure);
    }

    [Fact]
    public async Task ExpelledStudentCannotResume()
    {
        await PrepareSkippedLessonAsync();
        await using var database = new SemesterDbContext(_options);
        var resumed = await ResumeAsync(database, new SkipSubjectStrategy(Subject.Calculus));
        await resumed.AdvanceDayAsync();
        await using var restarted = new SemesterDbContext(_options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ResumeAsync(restarted));
    }

    private async Task<SemesterSession> StartAsync(int days)
    {
        await using var database = new SemesterDbContext(_options);
        var session = new SemesterSessionService(database, new AttendAllStrategy());
        await session.InitializeAsync(resume: false);
        for (var day = 0; day < days; day++)
        {
            await session.AdvanceDayAsync();
        }

        return await ReadSessionAsync(database);
    }

    private static async Task<SemesterSessionService> ResumeAsync(
        SemesterDbContext database, ISkipStrategy? strategy = null)
    {
        var session = new SemesterSessionService(database, strategy ?? new AttendAllStrategy());
        await session.InitializeAsync(resume: true);
        return session;
    }

    private static Task<SemesterSession> ReadSessionAsync(SemesterDbContext database) =>
        database.Sessions.AsNoTracking().Include(item => item.Teachers)
            .Include(item => item.Observations).AsSingleQuery().SingleAsync();

    private async Task PrepareSkippedLessonAsync()
    {
        var seed = Enumerable.Range(1, 100).First(candidate =>
        {
            var random = new RandomSource(candidate);
            return random.NextDouble() >= 0.5 && random.NextDouble() < 0.5;
        });

        await using var database = new SemesterDbContext(_options);
        await database.Database.EnsureCreatedAsync();
        var initial = new SemesterSession { Seed = seed };
        initial.Teachers.AddRange(Subjects.All.Select(subject => new SessionTeacher
        {
            Subject = subject,
            Rule = subject == Subject.Calculus ? TeacherRule.Random50 : TeacherRule.CopyA,
            A = subject
        }));
        database.Sessions.Add(initial);
        await database.SaveChangesAsync();
        var session = await ResumeAsync(database, new SkipSubjectStrategy(Subject.Calculus));
        await session.AdvanceDayAsync();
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
