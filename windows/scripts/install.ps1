# TF Deck(Windows)을 빌드해 %LOCALAPPDATA%\Programs\TFDeck 에 넣고 시작 메뉴에 등록한다.
#
#   powershell -ExecutionPolicy Bypass -File windows\scripts\install.ps1
#
# .NET 9 SDK 가 필요하다 (winget install Microsoft.DotNet.SDK.9).
# 백그라운드 프로그램이 떠 있었으면 바꾼 뒤 다시 띄운다. 처음 설치면 설정 앱을 처음 열 때 켠다.
# 이 파일은 Windows PowerShell 5.1 이 한글을 읽도록 BOM 있는 UTF-8 로 둔다.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

# 모두 이 사용자 폴더에 넣으므로 관리자 권한이 필요 없다. 관리자 권한으로 띄운 백그라운드 프로그램에는 설정 앱이 붙지 못한다.
if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw '관리자 권한이 아닌 PowerShell 창에서 실행해 주세요.'
}

$InstallDir = if ($env:INSTALL_DIR) { $env:INSTALL_DIR } else { Join-Path $env:LOCALAPPDATA 'Programs\TFDeck' }
$Publish = '.build\publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (@(dotnet --list-sdks) -match '^9\.')) {
    throw '.NET 9 SDK 가 없습니다. winget install Microsoft.DotNet.SDK.9 로 설치한 뒤 새 PowerShell 창에서 다시 실행해 주세요.'
}

Write-Host '빌드합니다'
if (Test-Path $Publish) { Remove-Item -Recurse -Force $Publish }
foreach ($project in 'src\TFDeckAgent\TFDeckAgent.csproj', 'src\TFDeck\TFDeck.csproj') {
    dotnet publish $project -c Release -o $Publish --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "빌드하지 못했습니다: $project" }
}

# 떠 있는 것은 끄고 바꾼다. 백그라운드 프로그램은 끄라는 신호를 받으면 스스로 끝난다.
$wasRunning = [bool](Get-Process -Name TFDeckAgent -ErrorAction SilentlyContinue)
$user = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$stop = $null
if ([System.Threading.EventWaitHandle]::TryOpenExisting("dev.tfdeck.win.agent.stop.$user", [ref]$stop)) {
    [void]$stop.Set()
    $stop.Dispose()
}
Get-Process -Name TFDeck -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process -Name TFDeckAgent -ErrorAction SilentlyContinue | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
Get-Process -Name TFDeckAgent -ErrorAction SilentlyContinue | Stop-Process -Force

New-Item -ItemType Directory -Force $InstallDir | Out-Null
Copy-Item "$Publish\*" $InstallDir -Recurse -Force

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'TF Deck.lnk'))
$shortcut.TargetPath = Join-Path $InstallDir 'TFDeck.exe'
$shortcut.WorkingDirectory = $InstallDir
$shortcut.Save()

# 시작 프로그램에 등록돼 있으면 새 위치를 가리키게 한다
$agent = Join-Path $InstallDir 'TFDeckAgent.exe'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Get-ItemProperty $run -ErrorAction SilentlyContinue).'TF Deck') {
    Set-ItemProperty $run 'TF Deck' "`"$agent`""
}
if ($wasRunning) { Start-Process $agent }

Write-Host "설치했습니다: $InstallDir"
Write-Host '시작 메뉴에서 TF Deck 을 여세요.'
