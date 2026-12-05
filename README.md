# Мастер прогулов 80-го уровня

Лабораторные 1–4. Консольная симуляция использует Generic Host, EF Core и PostgreSQL.

Создайте отдельную пустую базу PostgreSQL и задайте строку подключения. При первом запуске EF Core создаст таблицы из модели.

```powershell
$env:ConnectionStrings__Truancy = 'Host=localhost;Database=truancy;Username=postgres;Password=your_password'
dotnet run
```

| Команда | Что делает |
| --- | --- |
| `dotnet run` | Начать новый семестр со случайно выбранными правилами преподавателей |
| `dotnet run -- --continue` | Продолжить последний незавершённый семестр со следующего дня |
| `Ctrl+C` или любая клавиша | Остановить симуляцию |
| `dotnet test Truancy.Tests` | Запустить unit-тесты |
| `dotnet test Truancy.IntegrationTests` | Проверить сохранение и продолжение на PostgreSQL |

Прогресс и наблюдения записываются вместе после каждого дня. Семестр заканчивается при вылете или после 100 дней. Если незавершённых семестров нет, режим продолжения выводит сообщение об ошибке.

Интеграционные тесты по умолчанию поднимают PostgreSQL 16 через Docker. Для запуска на имеющемся PostgreSQL задайте `TRUANCY_TEST_POSTGRES` со строкой подключения. Тесты создадут отдельную временную базу, поэтому пользователю PostgreSQL нужно право создавать базы.

## Лаба 5. HTTP-сервисы

Из папки проекта соберите сервисы и запустите Историю и шесть экземпляров Преподавателя. Эти команды PowerShell используют порты 5100–5106.

```powershell
dotnet build HttpServices/History
dotnet build HttpServices/Teacher
dotnet build HttpServices/Student

Start-Process dotnet -ArgumentList 'HttpServices/History/bin/Debug/net8.0/Truancy.HttpHistory.dll'
$subjects = 'Calculus', 'LinearAlgebra', 'DiscreteMath', 'Programming', 'Physics', 'English'
foreach ($subject in $subjects) {
    Start-Process dotnet -ArgumentList 'HttpServices/Teacher/bin/Debug/net8.0/Truancy.HttpTeacher.dll', '--Subject', $subject
}
```

Когда сервисы запустятся, запустите Студента.

```powershell
dotnet run --project HttpServices/Student --no-build
```

Каждый Преподаватель выбирает своё правило при первом запросе семестра. Он читает вчерашние результаты из Истории и записывает сегодняшний результат по HTTP перед тем, как ответить Студенту. История разделяет результаты по идентификатору семестра. В HTTP-режиме они хранятся в памяти процесса Истории, а каждый запуск Студента начинает новый семестр. Режим с PostgreSQL и продолжением запускается из корневого проекта.

Студент обрабатывает один день раз в пять секунд. Для быстрого прогона передайте `-- --DayIntervalMilliseconds 0`. Студента можно остановить через `Ctrl+C`, сервисы — закрыв их окна.
