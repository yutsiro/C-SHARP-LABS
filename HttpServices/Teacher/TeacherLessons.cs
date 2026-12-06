using System.Collections.Concurrent;
using System.Net;
using Npgsql;

namespace Truancy;

internal sealed class TeacherLessons(Subject subject, IHttpClientFactory clients, LessonQueue? queue)
{
    private readonly ConcurrentDictionary<Guid, Teacher> _rules = new();

    public async Task<IResult> RecordAsync(
        Guid sessionId, int day, Attendance attendance, CancellationToken cancellationToken)
    {
        if (!SemesterHttp.IsSchoolDay(day))
        {
            return TypedResults.BadRequest();
        }

        try
        {
            var random = new RandomSource(Random.Shared.Next());
            var teacher = queue is null
                ? _rules.GetOrAdd(sessionId, _ => TeacherFactory.CreateTeacher(random))
                : TeacherFactory.CreateTeacher(new RandomSource(
                    await queue.GetTeacherSeedAsync(sessionId, subject, Random.Shared.Next(), cancellationToken)));
            var dependencies = teacher.Rule switch
            {
                TeacherRule.CopyA => new[] { teacher.A },
                TeacherRule.XorAB => new[] { teacher.A, teacher.B },
                _ => Array.Empty<Subject>()
            };
            using var history = clients.CreateClient("History");
            var yesterday = new Dictionary<Subject, bool>();
            foreach (var dependency in dependencies)
            {
                var path = SemesterHttp.ObservationPath(sessionId, day, dependency);
                yesterday[dependency] = await history.GetFromJsonAsync<bool>($"{path}/previous", cancellationToken);
            }

            var asked = teacher.WillAsk(yesterday, random);
            if (queue is not null)
            {
                var queued = await queue.EnqueueAsync(
                    sessionId, day, subject, new LessonObservation(attendance.Attended, asked), cancellationToken);
                return queued.Attended == attendance.Attended
                    ? TypedResults.Ok(queued.Asked)
                    : TypedResults.Conflict();
            }

            using var response = await history.PutAsJsonAsync(
                SemesterHttp.ObservationPath(sessionId, day, subject),
                new LessonObservation(attendance.Attended, asked),
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                return TypedResults.Conflict();
            }

            response.EnsureSuccessStatusCode();
            var saved = await response.Content.ReadFromJsonAsync<LessonObservation>(cancellationToken);
            return saved is null ? TypedResults.StatusCode(502) : TypedResults.Ok(saved.Asked);
        }
        catch (HttpRequestException)
        {
            return TypedResults.StatusCode(502);
        }
        catch (NpgsqlException)
        {
            return TypedResults.StatusCode(503);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TypedResults.StatusCode(504);
        }
    }
}
