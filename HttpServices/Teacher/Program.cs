using System.Collections.Concurrent;
using System.Net;
using Npgsql;
using Truancy;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["QueueConnection"] is { Length: > 0 } queueConnection)
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(queueConnection));
    builder.Services.AddSingleton<LessonQueue>();
}

if (!Enum.TryParse<Subject>(builder.Configuration["Subject"], ignoreCase: true, out var subject)
    || !Enum.IsDefined(subject))
{
    throw new InvalidOperationException("Укажите предмет через --Subject.");
}

if (builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls(SemesterHttp.TeacherUrl(subject));
}

builder.Services.AddHttpClient("History", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["HistoryUrl"] ?? SemesterHttp.HistoryUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
});

var app = builder.Build();
var queue = app.Services.GetService<LessonQueue>();
var rules = new ConcurrentDictionary<Guid, Teacher>();

app.MapPost(SemesterHttp.LessonRoute, async Task<IResult> (
    Guid sessionId, int day, Attendance attendance, IHttpClientFactory clients, CancellationToken cancellationToken) =>
{
    if (!SemesterHttp.IsSchoolDay(day))
    {
        return TypedResults.BadRequest();
    }

    var random = new RandomSource(Random.Shared.Next());
    var teacher = rules.GetOrAdd(sessionId, _ => TeacherFactory.CreateTeacher(random));
    var dependencies = teacher.Rule switch
    {
        TeacherRule.CopyA => new[] { teacher.A },
        TeacherRule.XorAB => new[] { teacher.A, teacher.B },
        _ => Array.Empty<Subject>()
    };
    using var history = clients.CreateClient("History");

    try
    {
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
});

app.Run();
