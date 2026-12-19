using System.Net.Http.Json;

namespace Truancy;

internal sealed class StudentSemester(HttpClient client, IReadOnlyDictionary<Subject, Uri> teachers, int interval)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var sessionId = Guid.NewGuid();
        var strategy = new ReconStrategy();
        var history = new History();
        var pleasure = 0;

        Console.WriteLine($"Семестр {sessionId}");
        for (var day = 1; day <= SemesterSimulator.SemesterDays; day++)
        {
            var plan = strategy.DecideDay(day, history);
            var dayPleasure = new DayPleasure();
            var path = SemesterHttp.LessonPath(sessionId, day);
            foreach (var (subject, attended) in Subjects.All.Zip(plan))
            {
                var asked = await AskAsync(subject, path, attended, cancellationToken);

                dayPleasure.RecordLesson(attended, asked);
                if (attended)
                {
                    history.RecordAttended(day, subject, asked);
                }
                else
                {
                    history.RecordSkipped(day, subject);
                    if (dayPleasure.Expelled)
                    {
                        Console.WriteLine($"День {day}: всего 0, в среднем 0{Environment.NewLine}Студент вылетел.");
                        return;
                    }
                }
            }

            pleasure += dayPleasure.Total;
            Console.WriteLine($"День {day}: всего {pleasure}, в среднем {(double)pleasure / day:F2}");
            if (day < SemesterSimulator.SemesterDays && interval > 0)
            {
                await Task.Delay(interval, cancellationToken);
            }
        }

        Console.WriteLine("Семестр завершён.");
    }

    private async Task<bool> AskAsync(Subject subject, string path, bool attended, CancellationToken cancellationToken)
    {
        var address = new Uri(teachers[subject], path);
        var attendance = new Attendance(attended);
        var delay = 250;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var response = await client.PostAsJsonAsync(address, attendance, cancellationToken);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<bool>(cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Console.Error.WriteLine($"Превышено время ожидания ответа по {subject}.");
            }
            catch (HttpRequestException exception) when (exception.StatusCode is null
                or System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.TooManyRequests
                or System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable
                or System.Net.HttpStatusCode.GatewayTimeout)
            {
                Console.Error.WriteLine($"Временный сбой по {subject}: {exception.Message}");
            }

            await Task.Delay(delay, cancellationToken);
            delay = Math.Min(delay * 2, 5000);
        }
    }
}
