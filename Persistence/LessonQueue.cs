using Npgsql;

namespace Truancy;

public sealed class LessonQueue(NpgsqlDataSource database)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT pg_advisory_xact_lock(hashtext('truancy_lesson_queue'));
            CREATE TABLE IF NOT EXISTS truancy_lesson_queue (
                session_id uuid NOT NULL,
                day integer NOT NULL,
                subject text NOT NULL,
                attended boolean NOT NULL,
                asked boolean NOT NULL,
                processed boolean NOT NULL DEFAULT false,
                PRIMARY KEY (session_id, day, subject)
            );
            CREATE INDEX IF NOT EXISTS truancy_lesson_pending
                ON truancy_lesson_queue (session_id, day, subject) WHERE NOT processed;
            CREATE TABLE IF NOT EXISTS truancy_teacher_seed (
                session_id uuid NOT NULL,
                subject text NOT NULL,
                seed integer NOT NULL,
                PRIMARY KEY (session_id, subject)
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await InitializeAsync(cancellationToken);
                return;
            }
            catch (NpgsqlException exception) when (exception.IsTransient)
            {
                Console.Error.WriteLine("Ожидание подключения к очереди PostgreSQL.");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    public async Task<int> GetTeacherSeedAsync(
        Guid sessionId, Subject subject, int candidateSeed, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO truancy_teacher_seed (session_id, subject, seed)
            VALUES ($1, $2, $3)
            ON CONFLICT (session_id, subject)
            DO UPDATE SET seed = truancy_teacher_seed.seed
            RETURNING seed
            """);
        command.Parameters.AddWithValue(sessionId);
        command.Parameters.AddWithValue(subject.ToString());
        command.Parameters.AddWithValue(candidateSeed);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<LessonObservation> EnqueueAsync(
        Guid sessionId, int day, Subject subject, LessonObservation observation, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO truancy_lesson_queue (session_id, day, subject, attended, asked)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (session_id, day, subject)
            DO UPDATE SET attended = truancy_lesson_queue.attended
            RETURNING attended, asked
            """);
        command.Parameters.AddWithValue(sessionId);
        command.Parameters.AddWithValue(day);
        command.Parameters.AddWithValue(subject.ToString());
        command.Parameters.AddWithValue(observation.Attended);
        command.Parameters.AddWithValue(observation.Asked);
        await using var result = await command.ExecuteReaderAsync(cancellationToken);
        await result.ReadAsync(cancellationToken);
        return new LessonObservation(result.GetBoolean(0), result.GetBoolean(1));
    }

    public async Task<int> ConsumeAsync(CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            WITH pending AS (
                SELECT session_id, day, subject
                FROM truancy_lesson_queue
                WHERE NOT processed
                ORDER BY session_id, day, subject
                LIMIT 100
                FOR UPDATE SKIP LOCKED
            )
            UPDATE truancy_lesson_queue AS lesson
            SET processed = true
            FROM pending
            WHERE (lesson.session_id, lesson.day, lesson.subject) = (pending.session_id, pending.day, pending.subject)
            """);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool?> ReadCompletedDayAsync(
        Guid sessionId, int day, Subject subject, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT asked FROM truancy_lesson_queue
            WHERE session_id = $1 AND day = $2 AND subject = $3 AND processed
                AND (SELECT count(*) FROM truancy_lesson_queue WHERE session_id = $1 AND day = $2 AND processed) = $4
            """);
        command.Parameters.AddWithValue(sessionId);
        command.Parameters.AddWithValue(day);
        command.Parameters.AddWithValue(subject.ToString());
        command.Parameters.AddWithValue(Subjects.All.Length);
        return await command.ExecuteScalarAsync(cancellationToken) is bool asked ? asked : null;
    }
}
