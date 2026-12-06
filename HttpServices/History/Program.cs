using System.Collections.Concurrent;
using Npgsql;
using Truancy;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls(SemesterHttp.HistoryUrl);
}

if (builder.Configuration["QueueConnection"] is { Length: > 0 } queueConnection)
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(queueConnection));
    builder.Services.AddSingleton<LessonQueue>();
    builder.Services.AddHostedService<LessonQueueConsumer>();
}

var app = builder.Build();
var queue = app.Services.GetService<LessonQueue>();
if (queue is not null)
{
    await queue.InitializeAsync(CancellationToken.None);
}

var observations = new ConcurrentDictionary<(Guid SessionId, int Day, Subject Subject), LessonObservation>();
var lessons = app.MapGroup(SemesterHttp.LessonRoute + "/{subject}");

lessons.MapGet("/previous", async Task<IResult> (
    Guid sessionId, int day, Subject subject, CancellationToken cancellationToken) =>
{
    if (day < 1 || day > SemesterSimulator.SemesterDays + 1 || !Enum.IsDefined(subject))
    {
        return TypedResults.BadRequest();
    }

    if (day == 1)
    {
        return TypedResults.Ok(false);
    }

    if (queue is not null)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            while (!wait.IsCancellationRequested)
            {
                if (await queue.ReadCompletedDayAsync(sessionId, day - 1, subject, wait.Token) is bool asked)
                {
                    return TypedResults.Ok(asked);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(25), wait.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        catch (NpgsqlException)
        {
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    return observations.TryGetValue((sessionId, day - 1, subject), out var observation)
        ? TypedResults.Ok(observation.Asked)
        : TypedResults.NotFound();
});

if (queue is null)
{
    lessons.MapPut("", IResult (Guid sessionId, int day, Subject subject, LessonObservation observation) =>
    {
        if (!SemesterHttp.IsSchoolDay(day) || !Enum.IsDefined(subject))
        {
            return TypedResults.BadRequest();
        }

        var saved = observations.GetOrAdd((sessionId, day, subject), observation);
        return saved.Attended == observation.Attended
            ? TypedResults.Ok(saved)
            : TypedResults.Conflict();
    });
}

app.Run();
