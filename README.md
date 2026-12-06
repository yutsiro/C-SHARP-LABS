# Мастер прогулов 80-го уровня

Симулятор семестра из 100 дней. Студент решает, какие пары пропустить, чтобы набрать максимум удовольствия и не вылететь. Для запуска нужен .NET 8 SDK. Команды ниже выполняются в PowerShell из папки `Truancy`.

## Лабы 1–4. Консоль и PostgreSQL

| Команда | Режим |
| --- | --- |
| `dotnet run -- --console` | Один семестр без БД, итог в конце |
| `dotnet run -- --host` | Generic Host без БД, новый день каждые 5 секунд до вылета или остановки |
| `dotnet run` | Новый семестр с сохранением в PostgreSQL |
| `dotnet run -- --continue` | Продолжить последний незавершённый семестр |

Для лабы 4 создайте пустую БД `truancy`. EF Core создаст таблицы при первом запуске.

```powershell
$env:ConnectionStrings__Truancy = 'Host=localhost;Port=5432;Database=truancy;Username=postgres;Password=your_password'
```

## Лабы 5–6. HTTP-сервисы и очередь

В лабе 5 История хранит результаты в памяти. Перед запуском снимите настройку очереди командой `Remove-Item Env:QueueConnection -ErrorAction SilentlyContinue`. Для лабы 6 создайте отдельную БД `truancy_queue` и задайте строку подключения **до запуска сервисов**. Если PostgreSQL работает в контейнере, укажите опубликованный порт.

```powershell
$env:QueueConnection = 'Host=localhost;Port=5432;Database=truancy_queue;Username=postgres;Password=your_password'
```

Соберите Историю и Преподавателя, затем запустите их на портах 5100–5106.

```powershell
dotnet build HttpServices/History
dotnet build HttpServices/Teacher
Start-Process dotnet -ArgumentList 'HttpServices/History/bin/Debug/net8.0/Truancy.HttpHistory.dll'
foreach ($subject in 'Calculus','LinearAlgebra','DiscreteMath','Programming','Physics','English') {
    Start-Process dotnet -ArgumentList 'HttpServices/Teacher/bin/Debug/net8.0/Truancy.HttpTeacher.dll','--Subject',$subject
}
```

Когда сервисы запустятся, выполните `dotnet run --project HttpServices/Student`. Для быстрого прогона добавьте `-- --DayIntervalMilliseconds 0`. Остановка — `Ctrl+C`, в Generic Host также работает любая клавиша.

В лабе 6 Преподаватель отвечает после постановки результата в очередь PostgreSQL. Его правило сохраняется при перезапуске. История читает очередь в фоне и отдаёт вчерашний результат после обработки всех шести пар. Если день не готов за четыре секунды, История возвращает HTTP 503.

## Тесты

```powershell
dotnet test Truancy.Tests
dotnet test Truancy.IntegrationTests
```

Интеграционные тесты проверяют восстановление семестра и очередь. По умолчанию они поднимают PostgreSQL 16 через Docker. Для готового сервера задайте `TRUANCY_TEST_POSTGRES` со строкой подключения пользователя с правом создавать базы.

Сквозная проверка HTTP и очереди запускается через `pwsh -File Scripts/Test-Http.ps1`. Для неё нужна строка `QueueConnection`.
