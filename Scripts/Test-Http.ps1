param([string]$Dotnet = 'dotnet')

$ErrorActionPreference = 'Stop'
$queueConnection = $env:QueueConnection
if (!$queueConnection) { throw 'Задайте QueueConnection.' }
Set-Location (Join-Path $PSScriptRoot '..')
foreach ($project in 'History', 'Teacher', 'Student') {
    & $Dotnet build "HttpServices/$project"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$runDir = Join-Path ([IO.Path]::GetTempPath()) "truancy-http-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $runDir | Out-Null
$subjects = 'Calculus', 'LinearAlgebra', 'DiscreteMath', 'Programming', 'Physics', 'English'
$stdin = Join-Path $runDir 'stdin.txt'
Set-Content -LiteralPath $stdin -Value ''
function Start-CheckProcess($name, $arguments) {
    Start-Process -FilePath $dotnet -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardInput $stdin -RedirectStandardOutput (Join-Path $runDir "$name.out") -RedirectStandardError (Join-Path $runDir "$name.err")
}
function Stop-CheckProcess($proc) {
    $proc.Refresh()
    if (!$proc.HasExited) { Stop-Process -Id $proc.Id }
    $proc.WaitForExit()
}
function Wait-Http($port) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        try {
            $response = Invoke-WebRequest "http://127.0.0.1:$port/" -SkipHttpErrorCheck -TimeoutSec 2
            if ($response.StatusCode -eq 404) { return }
        } catch { Start-Sleep -Milliseconds 250 }
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Service on port $port did not start"
}
function Test-HttpMode([bool]$queue) {
    $servers = @()
    $ports = if ($queue) { 5100..5106 } else { 5110..5116 }
    $historyPort = $ports[0]
    $historyBase = "http://127.0.0.1:$historyPort"
    if ($queue) { $env:QueueConnection = $queueConnection }
    else { Remove-Item Env:QueueConnection -ErrorAction SilentlyContinue }
    $env:HistoryUrl = $historyBase
    try {
        $servers += Start-CheckProcess "history-$queue" @('HttpServices/History/bin/Debug/net8.0/Truancy.HttpHistory.dll', '--urls', $historyBase)
        Wait-Http $historyPort
        for ($i = 0; $i -lt $subjects.Count; $i++) {
            $subject = $subjects[$i]
            $teacherBase = "http://127.0.0.1:$($ports[$i+1])"
            Set-Item -Path "Env:Teachers__$subject" -Value $teacherBase
            $servers += Start-CheckProcess "$subject-$queue" @('HttpServices/Teacher/bin/Debug/net8.0/Truancy.HttpTeacher.dll', '--Subject', $subject, '--urls', $teacherBase)
        }
        foreach ($port in $ports | Select-Object -Skip 1) { Wait-Http $port }
        $sessionId = [guid]::NewGuid()
        $history = "$historyBase/sessions/$sessionId/days"
        $previous = "$history/2/lessons/Calculus/previous"
        $observed = @{}
        for ($i = 0; $i -lt $subjects.Count; $i++) {
            $teacher = "http://127.0.0.1:$($ports[$i+1])/sessions/$sessionId/days/1/lessons"
            $observed[$subjects[$i]] = Invoke-RestMethod $teacher -Method Post -ContentType 'application/json' -Body '{"attended":true}'
            if ($queue -and $i -eq 0) {
                $partial = Invoke-WebRequest $previous -SkipHttpErrorCheck
                if ($partial.StatusCode -ne 503) { throw "Partial day leaked: $($partial.StatusCode)" }
            }
        }
        foreach ($subject in $subjects) {
            $yesterday = Invoke-RestMethod "$history/2/lessons/$subject/previous"
            if ($yesterday -isnot [bool] -or $yesterday -ne $observed[$subject]) { throw "Wrong previous observation for $subject" }
        }
        if ($queue) {
            $directPut = Invoke-WebRequest "$history/1/lessons/Calculus" -Method Put -ContentType 'application/json' -Body '{"attended":true,"asked":false}' -SkipHttpErrorCheck
            if ($directPut.StatusCode -notin 404,405) { throw 'Direct writes were enabled in queue mode' }
        }
        $student = @(& $dotnet run --project HttpServices/Student --no-build -- --DayIntervalMilliseconds 0)
        if ($LASTEXITCODE -ne 0 -or $student[-1] -notmatch '^(Семестр завершён|Студент вылетел)\.$') { throw 'Student did not finish correctly' }
        if ($student[0] -notmatch '^Семестр ([0-9a-f-]{36})$') { throw 'No student session' }
        $studentId = $Matches[1]
        foreach ($subject in $subjects) {
            $observedOnDay10 = Invoke-RestMethod "$historyBase/sessions/$studentId/days/11/lessons/$subject/previous"
            if ($observedOnDay10 -isnot [bool]) { throw 'Missing day 10' }
        }
        Write-Output "Queue=$queue, current HTTP services verified:"
        $student | Select-Object -Last 2
    } catch {
        Get-ChildItem -LiteralPath $runDir -Filter '*.err' | ForEach-Object { Get-Content -LiteralPath $_.FullName }
        throw
    } finally {
        foreach ($server in $servers) { Stop-CheckProcess $server }
    }
}

Test-HttpMode $false
Test-HttpMode $true
