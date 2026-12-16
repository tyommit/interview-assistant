param([ValidateSet('ru','en')][string]$Language='ru')

$ErrorActionPreference='Stop'
$c="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$tts=(Get-ChildItem "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter System.Speech.dll -Recurse | Select-Object -First 1).FullName
if(!$tts){throw 'System.Speech is not installed.'}
$options=@('/out:InterviewAssistant.exe')
if($Language -eq 'en'){$options=@('/out:InterviewAssistant.en.exe','/define:ENGLISH')}
Push-Location $PSScriptRoot
try {
 & "$c\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /utf8output @options /resource:src\Window.xaml,Window.xaml /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.Xaml.dll "/r:$tts" "/r:$c\WPF\WindowsBase.dll" "/r:$c\WPF\PresentationFramework.dll" "/r:$c\WPF\PresentationCore.dll" src\Audio.cs src\Realtime.cs src\Session.cs src\Main.cs src\VoiceRepeat.cs src\Language.cs
 if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
