using Microsoft.EntityFrameworkCore;

namespace Truancy;

public sealed class SemesterSessionService(SemesterDbContext database, ISkipStrategy strategy) : ISemesterSession
{
    private readonly History _history = new();
    private SemesterSession _session = null!;

    public SemesterSimulator Simulator { get; private set; } = null!;

    public async Task InitializeAsync(bool resume, CancellationToken cancellationToken = default)
    {
        await database.Database.EnsureCreatedAsync(cancellationToken);

        if (resume)
        {
            _session = await database.Sessions
                .Include(session => session.Teachers)
                .Include(session => session.Observations)
                .AsSingleQuery()
                .Where(session => !session.Expelled && session.Day < SemesterSimulator.SemesterDays)
                .OrderByDescending(session => session.Id)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("Нет незавершённых семестров.");
        }
        else
        {
            _session = new SemesterSession { Seed = Random.Shared.Next() };
            _session.Teachers.AddRange(TeacherFactory.CreateTeachers(new RandomSource(Random.Shared.Next()))
                .Select(entry => new SessionTeacher
                {
                    Subject = entry.Key,
                    Rule = entry.Value.Rule,
                    A = entry.Value.A,
                    B = entry.Value.B
                }));
            database.Sessions.Add(_session);
            await database.SaveChangesAsync(cancellationToken);
        }

        var teachers = _session.Teachers.ToDictionary(
            teacher => teacher.Subject,
            teacher => new Teacher(teacher.Rule, teacher.A, teacher.B));

        var random = new RandomSource(_session.Seed);
        var draws = _session.Day * teachers.Values.Count(teacher => teacher.Rule == TeacherRule.Random50);
        for (var draw = 0; draw < draws; draw++)
        {
            random.NextDouble();
        }

        foreach (var observation in _session.Observations)
        {
            if (observation.Asked is bool asked)
            {
                _history.RecordAttended(observation.Day, observation.Subject, asked);
            }
            else
            {
                _history.RecordSkipped(observation.Day, observation.Subject);
            }
        }

        Simulator = new SemesterSimulator(teachers, random, strategy, _history, _history);
        if (_session.Day > 0)
        {
            Simulator.Restore(_session.Day, _session.TotalPleasure, _history.AtDay(_session.Day));
        }
    }

    public async Task AdvanceDayAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Simulator.Finished)
        {
            return;
        }

        Simulator.AdvanceDay();
        _session.Day = Simulator.Day;
        _session.TotalPleasure = Simulator.TotalPleasure;
        _session.Expelled = Simulator.Expelled;
        _session.Observations.AddRange(_history.AtDay(Simulator.Day).Select(entry => new SessionObservation
        {
            Day = Simulator.Day,
            Subject = entry.Key,
            Asked = entry.Value
        }));
        await database.SaveChangesAsync(cancellationToken);
    }
}
