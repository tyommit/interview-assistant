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
$f=New-Object Windows.Forms.Form
$f.Text='Interview Assistant • OpenAI v2'
$f.ClientSize=New-Object Drawing.Size(540,204)
$f.StartPosition='CenterScreen'
$f.Font=New-Object Drawing.Font('Segoe UI',10)
$f.FormBorderStyle='FixedDialog'
$f.MaximizeBox=$false
$f.TopMost=$true
function Add-Field($type,$x,$y,$w,$h,$title){
 $c=New-Object "Windows.Forms.$type"
 $c.SetBounds($x,$y,$w,$h)
 $c.Text=$title
 $f.Controls.Add($c)
 return $c
}
$label=Add-Field Label 18 14 505 46 'Вставь секретный ключ проекта OpenAI. Для проверки запросим список моделей без отправки аудио.'
$box=Add-Field TextBox 18 62 502 30 ''
$box.UseSystemPasswordChar=$true
$status=Add-Field Label 18 97 505 52 'Ключ будет зашифрован средствами Windows для твоего профиля.'
$ok=Add-Field Button 18 153 275 36 'Проверить и сохранить'
$cancel=Add-Field Button 380 153 140 36 'Закрыть'
$cancel.Add_Click({$f.Close()})
$f.AcceptButton=$ok
$f.CancelButton=$cancel
$ok.Add_Click({
 $key=$box.Text.Trim();Write-CheckStatus "checking"
 if($key -notmatch '^sk-[A-Za-z0-9_-]{15,}$'){$status.Text='Вставь полный секретный ключ, начинающийся с sk-.';Write-CheckStatus 'format';return}
 $ok.Enabled=$false
 $status.Text='Проверяю доступ к OpenAI…'
 $f.Refresh()
 $stage='api'
 try {
  [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
  $response=Invoke-RestMethod -Uri 'https://api.openai.com/v1/models' -Headers @{Authorization="Bearer $key"} -Method Get -TimeoutSec 18 -MaximumRedirection 0
  $models=@($response.data.id | Where-Object {$_ -match '^gpt-realtime([-.0-9]+)?(-mini)?$'})
  if(!$models.Count){Write-CheckStatus "no-realtime";$status.Text='Модели Realtime не найдены. Ключ не сохранён. Проверь права проекта.';return}
  $stage='save'
  [void][IO.Directory]::CreateDirectory($dir)
  $bytes=[Text.Encoding]::UTF8.GetBytes($key)
  $encrypted=[Security.Cryptography.ProtectedData]::Protect($bytes,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  [Array]::Clear($bytes,0,$bytes.Length)
  $stream=[IO.File]::Open($file,'CreateNew','Write','None')
  try {$stream.Write($encrypted,0,$encrypted.Length)} finally {$stream.Dispose()}
  $stage='verify'
  $plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($file),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  try {if([Text.Encoding]::UTF8.GetString($plain) -cne $key){throw 'verification'}} finally {[Array]::Clear($plain,0,$plain.Length)}
  Write-CheckStatus ('verified '+($models -join ','))
  $box.Clear()
  $box.Enabled=$false
  $status.Text='Сохранено. В списке есть '+$models[0]+'. Аудиосеанс не запускался.'
  $ok.Text='Готово'
  $f.AcceptButton=$cancel
 } catch {
  Write-CheckStatus ("$stage "+$_.Exception.GetType().Name+" "+[int]$_.Exception.Response.StatusCode);if($stage -ne 'api'){$status.Text='Ошибка сохранения. Если файл уже есть, он не перезаписан.'}
  else {$code=[int]$_.Exception.Response.StatusCode;$status.Text="Не удалось получить модели (HTTP $code). Проверь сеть, ключ и право Models Read. Ключ не сохранён."}
 } finally {$key=$null;;$ok.Enabled=$box.Enabled}
})
$f.Add_Shown({$f.WindowState="Normal";$f.Activate();$box.Focus()})
[void]$f.ShowDialog()
$f.Dispose()


