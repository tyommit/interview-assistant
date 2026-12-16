$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$source = Join-Path $PSScriptRoot '../outputs/InterviewAssistant/src'
$framework = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$speech = Get-ChildItem -LiteralPath "$env:windir/Microsoft.NET/assembly/GAC_MSIL/System.Speech" -Filter System.Speech.dll -Recurse -File |
    Select-Object -First 1
if (!$speech) {
    throw 'The .NET Framework System.Speech assembly is required.'
}

$common = @('/nologo', '/platform:x64', '/utf8output', "/r:$($speech.FullName)")
$coreReferences = @('/r:System.Security.dll', '/r:System.Web.Extensions.dll')
$viewReferences = $coreReferences + @(
    '/r:System.Xaml.dll'
    "/r:$framework/WPF/WindowsBase.dll"
    "/r:$framework/WPF/PresentationFramework.dll"
    "/r:$framework/WPF/PresentationCore.dll"
    "/resource:$source/Window.xaml,Window.xaml"
)
$core = @('Audio.cs', 'Realtime.cs', 'Session.cs') | ForEach-Object { Join-Path $source $_ }
$turnChecks = Join-Path $source 'Checks.cs'
$sessionChecks = Join-Path $source 'SessionChecks.cs'
$voiceRepeat = Join-Path $source 'VoiceRepeat.cs'

function Invoke-CheckSuite {
    param(
        [string]$Name,
        [string[]]$CompilerOptions,
        [string[]]$Sources,
        [string[]]$TestArguments = @()
    )

    Write-Host "Running $Name checks"
    $testProgram = Join-Path $scratch.FullName "$Name.exe"
    & $compiler @common @CompilerOptions "/out:$testProgram" @Sources
    if ($LASTEXITCODE -ne 0) {
        throw "$Name check compilation failed (exit $LASTEXITCODE)."
    }

    & $testProgram @TestArguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Name checks failed (exit $LASTEXITCODE)."
    }
}

$tempRoot = Get-Item -LiteralPath ([IO.Path]::GetTempPath())
$scratch = New-Item -ItemType Directory -Path (Join-Path $tempRoot.FullName "interview-assistant-check-$([Guid]::NewGuid().ToString('N'))")
try {
    Invoke-CheckSuite -Name Turns -CompilerOptions $coreReferences -Sources ($core + $turnChecks + $sessionChecks) -TestArguments @('--turns-only')

    # Checks.Main also opens WASAPI without --turns-only, so call SessionChecks independently.
    $sessionEntry = Join-Path $scratch.FullName 'SessionRunner.cs'
    @'
using System;

internal static class SessionRunner
{
    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            SessionChecks.Run();
            return 0;
        }
        catch (Exception exception)
        {
            Console.WriteLine("FAIL " + exception);
            return 1;
        }
    }
}
'@ | Set-Content -LiteralPath $sessionEntry -Encoding utf8BOM
    Invoke-CheckSuite -Name Session -CompilerOptions $coreReferences -Sources ($core + $sessionChecks + $sessionEntry)

    # ViewChecks exercises WPF offscreen. Point the startup existence check at the test folder.
    $main = Join-Path $source 'Main.cs'
    $viewMain = Join-Path $scratch.FullName 'Main.cs'
    $mainCode = Get-Content -Raw -LiteralPath $main
    $keyCheck = 'File.Exists(Keys.FileName)'
    if ([regex]::Matches($mainCode, [regex]::Escape($keyCheck)).Count -ne 1) {
        throw 'Update the offline WPF fixture to match the application key check.'
    }
    $mainCode.Replace($keyCheck, 'File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "offline-test-key.dpapi"))') |
        Set-Content -LiteralPath $viewMain -Encoding utf8BOM
    Invoke-CheckSuite -Name View -CompilerOptions ($viewReferences + '/main:ViewChecks') -Sources (
        $core + $viewMain + $voiceRepeat + (Join-Path $source 'ViewChecks.cs')
    )

    $voiceChecks = @('MicChecks.cs', 'RepeatChecks.cs', 'VoiceChecks.cs') | ForEach-Object { Join-Path $source $_ }
    Invoke-CheckSuite -Name Voice -CompilerOptions ($viewReferences + '/warnaserror+' + '/main:Interview.VoiceChecks') -Sources (
        $core + $main + $voiceRepeat + $voiceChecks
    )

    Invoke-CheckSuite -Name Boundary -Sources @((Join-Path $source 'Session.cs'), (Join-Path $source 'SessionBoundary.cs'))
} finally {
    $temporaryDirectory = Get-Item -LiteralPath $scratch.FullName
    if ($temporaryDirectory.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator($tempRoot.FullName) -or
        ($temporaryDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'The offline check directory cannot be safely cleaned up.'
    }
    Remove-Item -LiteralPath $temporaryDirectory.FullName -Recurse -Force
}
