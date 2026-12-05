using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Truancy;

var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build();
var interval = configuration.GetValue("DayIntervalMilliseconds", 5000);
if (interval < 0)
{
    Console.Error.WriteLine("DayIntervalMilliseconds должен быть не меньше нуля.");
    return 1;
}

var teachers = Subjects.All.ToDictionary(
    subject => subject,
    subject => new Uri(configuration[$"Teachers:{subject}"] ?? SemesterHttp.TeacherUrl(subject)));
var sessionId = Guid.NewGuid();
var strategy = new ReconStrategy();
var history = new History();
var pleasure = 0;
using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
using var stopping = new CancellationTokenSource();

void Stop(object? sender, ConsoleCancelEventArgs eventArgs)
{
    eventArgs.Cancel = true;
    stopping.Cancel();
}

Console.CancelKeyPress += Stop;
try
{
    Console.WriteLine($"Семестр {sessionId}");
    for (var day = 1; day <= SemesterSimulator.SemesterDays; day++)
    {
        var plan = strategy.DecideDay(day, history);
        var skipped = 0;
        var path = SemesterHttp.LessonPath(sessionId, day);
        foreach (var (subject, attended) in Subjects.All.Zip(plan))
        {
            using var response = await client.PostAsJsonAsync(
                new Uri(teachers[subject], path), new Attendance(attended), stopping.Token);
            response.EnsureSuccessStatusCode();
            var asked = await response.Content.ReadFromJsonAsync<bool>(stopping.Token);

            if (attended)
            {
                history.RecordAttended(day, subject, asked);
            }
            else
            {
                history.RecordSkipped(day, subject);
                if (asked)
                {
                    Console.WriteLine($"День {day}: всего 0, в среднем 0{Environment.NewLine}Студент вылетел.");
                    return 0;
                }

                skipped++;
            }
        }

        pleasure += 1 + skipped;
        Console.WriteLine($"День {day}: всего {pleasure}, в среднем {(double)pleasure / day:F2}");
        if (day < SemesterSimulator.SemesterDays && interval > 0)
        {
            await Task.Delay(interval, stopping.Token);
        }
    }

    Console.WriteLine("Семестр завершён.");
    return 0;
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Преподаватель не ответил вовремя.");
    return 1;
}
catch (HttpRequestException exception)
{
    Console.Error.WriteLine($"Не удалось получить ответ преподавателя. {exception.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= Stop;
}
