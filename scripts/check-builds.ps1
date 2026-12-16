$ErrorActionPreference = 'Stop'

$product = Join-Path $PSScriptRoot '../outputs/InterviewAssistant'
function Confirm-BuildLanguage([string]$Name, [bool]$ExpectedEnglish) {
    $path = (Get-Item -LiteralPath (Join-Path $product $Name)).FullName
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path))
    $entry = $assembly.GetType('Interview.EntryPoint', $true)
    $defaultLanguage = $entry.GetProperty('DefaultEnglish', [Reflection.BindingFlags]'Static, NonPublic, Public')
    if ($null -eq $defaultLanguage -or $defaultLanguage.PropertyType -ne [bool]) {
        throw "$Name is missing the default language marker."
    }
    if ($defaultLanguage.GetValue($null) -ne $ExpectedEnglish) {
        throw "$Name was built with the wrong default language."
    }
    $language = if ($ExpectedEnglish) { 'en' } else { 'ru' }
    Write-Output "OK $Name defaults to $language"
}

Confirm-BuildLanguage 'InterviewAssistant.exe' $false
Confirm-BuildLanguage 'InterviewAssistant.en.exe' $true
