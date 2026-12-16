param([ValidateSet('ru','en')][string]$Language='ru')

$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Security
[System.Windows.Forms.Application]::EnableVisualStyles()
$dir=Join-Path $env:LOCALAPPDATA 'InterviewAssistant'
$file=Join-Path $dir 'openai.dpapi'
$report=Join-Path (Split-Path $PSScriptRoot) 'work\check-status.txt'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($report))
function Write-CheckStatus([string]$value){[IO.File]::WriteAllText($report,$value)}
Write-CheckStatus 'waiting'

$messages=@{
 ru=@{
  Title='Interview Assistant • OpenAI v2'
  SwitchLanguage='English'
  Instructions='Вставь секретный ключ проекта OpenAI. Для проверки запросим список моделей без отправки аудио.'
  Initial='Ключ будет зашифрован средствами Windows для твоего профиля.'
  Check='Проверить и сохранить'
  Close='Закрыть'
  Format='Вставь полный секретный ключ, начинающийся с sk-.'
  Checking='Проверяю доступ к OpenAI…'
  NoRealtime='Модели Realtime не найдены. Ключ не сохранён. Проверь права проекта.'
  Saved='Сохранено. В списке есть {0}. Аудиосеанс не запускался.'
  Done='Готово'
  SaveFailed='Ошибка сохранения. Если файл уже есть, он не перезаписан.'
  ApiFailed='Не удалось получить модели (HTTP {0}). Проверь сеть, ключ и право Models Read. Ключ не сохранён.'
 }
 en=@{
  Title='Interview Assistant • OpenAI setup'
  SwitchLanguage='Русский'
  Instructions='Paste your OpenAI project secret key. Setup checks the model list without sending audio.'
  Initial='Windows encrypts the key for your user profile.'
  Check='Verify and save'
  Close='Close'
  Format='Enter the full secret key that starts with sk-.'
  Checking='Checking access to OpenAI…'
  NoRealtime='No Realtime models found. Check your project permissions. The key was not saved.'
  Saved='Key saved. The model list includes {0}. No audio session was started.'
  Done='Done'
  SaveFailed='Could not save the key. Any existing key file was left in place.'
  ApiFailed='Could not fetch the model list (HTTP {0}). Check your connection, key and Models Read permission. The key was not saved.'
 }
}
$ui=@{Language=$Language; Status='Initial'; StatusArguments=@()}

$f=New-Object Windows.Forms.Form
$f.ClientSize=New-Object Drawing.Size(540,238)
$f.StartPosition='CenterScreen'
$f.Font=New-Object Drawing.Font('Segoe UI',10)
$f.FormBorderStyle='FixedDialog'
$f.MaximizeBox=$false
$f.TopMost=$true
function Add-Field($type,$x,$y,$w,$h){
 $c=New-Object "Windows.Forms.$type"
 $c.SetBounds($x,$y,$w,$h)
 $f.Controls.Add($c)
 return $c
}
$label=Add-Field Label 18 48 505 46
$box=Add-Field TextBox 18 96 502 30
$box.UseSystemPasswordChar=$true
$status=Add-Field Label 18 131 505 52
$ok=Add-Field Button 18 187 275 36
$cancel=Add-Field Button 380 187 140 36
$languageSwitch=Add-Field Button 402 12 118 30
function Update-SetupText {
 $text=$messages[$ui.Language]
 $f.Text=$text.Title
 $languageSwitch.Text=$text.SwitchLanguage
 $label.Text=$text.Instructions
 $status.Text=$text[$ui.Status] -f $ui.StatusArguments
 $ok.Text=if($ui.Status -eq 'Saved'){$text.Done}else{$text.Check}
 $cancel.Text=$text.Close
}
function Set-SetupStatus([string]$Name,[object[]]$Arguments=@()){
 $ui.Status=$Name
 $ui.StatusArguments=$Arguments
 Update-SetupText
}
Update-SetupText
$languageSwitch.Add_Click({
 $ui.Language=if($ui.Language -eq 'ru'){'en'}else{'ru'}
 Update-SetupText
})
$cancel.Add_Click({$f.Close()})
$f.AcceptButton=$ok
$f.CancelButton=$cancel
$ok.Add_Click({
 if($ui.Status -eq 'Saved'){
  $f.Close()
  return
 }
 $key=$box.Text.Trim()
 Write-CheckStatus 'checking'
 if($key -notmatch '^sk-[A-Za-z0-9_-]{15,}$'){
  Set-SetupStatus 'Format'
  Write-CheckStatus 'format'
  return
 }
 $ok.Enabled=$false
 Set-SetupStatus 'Checking'
 $f.Refresh()
 $stage='api'
 try {
  [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
  $response=Invoke-RestMethod -Uri 'https://api.openai.com/v1/models' -Headers @{Authorization="Bearer $key"} -Method Get -TimeoutSec 18 -MaximumRedirection 0
  $models=@($response.data.id | Where-Object {$_ -match '^gpt-realtime([-.0-9]+)?(-mini)?$'})
  if(!$models.Count){
   Write-CheckStatus 'no-realtime'
   Set-SetupStatus 'NoRealtime'
   return
  }
  $stage='save'
  [void][IO.Directory]::CreateDirectory($dir)
  $bytes=[Text.Encoding]::UTF8.GetBytes($key)
  try {
   $encrypted=[Security.Cryptography.ProtectedData]::Protect($bytes,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  } finally {
   [Array]::Clear($bytes,0,$bytes.Length)
  }
  $stream=[IO.File]::Open($file,'CreateNew','Write','None')
  try {$stream.Write($encrypted,0,$encrypted.Length)} finally {$stream.Dispose()}
  $stage='verify'
  $plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($file),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  try {if([Text.Encoding]::UTF8.GetString($plain) -cne $key){throw 'verification'}} finally {[Array]::Clear($plain,0,$plain.Length)}
  Write-CheckStatus ('verified '+($models -join ','))
  $box.Clear()
  $box.Enabled=$false
  Set-SetupStatus 'Saved' @($models[0])
 } catch {
  $code=[int]$_.Exception.Response.StatusCode
  Write-CheckStatus ("$stage "+$_.Exception.GetType().Name+" "+$code)
  if($stage -eq 'api'){Set-SetupStatus 'ApiFailed' @($code)}
  else {Set-SetupStatus 'SaveFailed'}
 } finally {
  $key=$null
  $ok.Enabled=$box.Enabled -or ($ui.Status -eq 'Saved')
 }
})
$f.Add_Shown({$f.WindowState='Normal';$f.Activate();$box.Focus()})
[void]$f.ShowDialog()
$f.Dispose()
