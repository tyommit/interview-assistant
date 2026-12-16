param([switch]$Online)
$ErrorActionPreference='Stop'
$c="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$tts=(Get-ChildItem "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter System.Speech.dll -Recurse | Select-Object -First 1).FullName
$testPath=Join-Path ([IO.Path]::GetTempPath()) ("InterviewCheck-"+[guid]::NewGuid().ToString("N")+".exe")
Push-Location $PSScriptRoot
try {
 & "$c\csc.exe" /nologo /platform:x64 /utf8output "/out:$testPath" /r:System.Security.dll /r:System.Web.Extensions.dll "/r:$tts" src\Audio.cs src\Realtime.cs src\Session.cs src\Checks.cs src\SessionChecks.cs
 if($LASTEXITCODE){throw "Build failed"}
 if($Online){& $testPath --online}else{& $testPath}
 if($LASTEXITCODE){throw "Check failed"}
 & "$c\csc.exe" /nologo /platform:x64 /utf8output /main:ViewChecks "/out:$testPath" /resource:src\Window.xaml,Window.xaml /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.Xaml.dll "/r:$tts" "/r:$c\WPF\WindowsBase.dll" "/r:$c\WPF\PresentationFramework.dll" "/r:$c\WPF\PresentationCore.dll" src\Audio.cs src\Realtime.cs src\Session.cs src\Main.cs src\Language.cs src\VoiceRepeat.cs src\ViewChecks.cs
 if($LASTEXITCODE){throw "View check build failed"}
 & $testPath
 if($LASTEXITCODE){throw "View checks failed"}
 & "$c\csc.exe" /nologo /platform:x64 /warnaserror+ /utf8output /main:Interview.VoiceChecks "/out:$testPath" /resource:src\Window.xaml,Window.xaml /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.Xaml.dll "/r:$tts" "/r:$c\WPF\WindowsBase.dll" "/r:$c\WPF\PresentationFramework.dll" "/r:$c\WPF\PresentationCore.dll" src\Audio.cs src\Realtime.cs src\Session.cs src\Main.cs src\Language.cs src\VoiceRepeat.cs src\MicChecks.cs src\RepeatChecks.cs src\VoiceChecks.cs
 if($LASTEXITCODE){throw "Voice repeat build failed"}
 & $testPath
 if($LASTEXITCODE){throw "Voice repeat checks failed"}
 & "$c\csc.exe" /nologo /platform:x64 /utf8output "/out:$testPath" "/r:$tts" src\Session.cs src\SessionBoundary.cs
 if($LASTEXITCODE){throw "Boundary build failed"}
 & $testPath
 if($LASTEXITCODE){throw "Boundary checks failed"}
 if($Online){
  & "$c\csc.exe" /nologo /platform:x64 /utf8output "/out:$testPath" /r:System.Security.dll /r:System.Web.Extensions.dll "/r:$tts" src\Audio.cs src\Realtime.cs src\Session.cs src\ResumeChecks.cs
  if($LASTEXITCODE){throw "Resume check build failed"}
  & $testPath
  if($LASTEXITCODE){throw "Resume check failed"}
 }
} finally {
 Pop-Location
 if([IO.File]::Exists($testPath)){[IO.File]::Delete($testPath)}
}
